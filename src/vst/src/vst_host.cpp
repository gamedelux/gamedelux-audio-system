#include "gdl/vst/vst_host.hpp"

#include "gdl/engine/spsc_ring.hpp"

#include "pluginterfaces/base/funknownimpl.h"
#include "pluginterfaces/base/ibstream.h"
#include "pluginterfaces/gui/iplugview.h"
#include "pluginterfaces/vst/ivstaudioprocessor.h"
#include "pluginterfaces/vst/ivstcomponent.h"
#include "pluginterfaces/vst/ivsteditcontroller.h"
#include "pluginterfaces/vst/ivstmessage.h"
#include "pluginterfaces/vst/ivstprocesscontext.h"
#include "pluginterfaces/vst/vstspeaker.h"
#include "public.sdk/source/common/memorystream.h"
#include "public.sdk/source/vst/hosting/hostclasses.h"
#include "public.sdk/source/vst/hosting/module.h"
#include "public.sdk/source/vst/hosting/parameterchanges.h"

#include <algorithm>
#include <chrono>
#include <condition_variable>
#include <cstring>
#include <deque>
#include <future>
#include <thread>

#ifdef _WIN32
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#endif

using namespace Steinberg;
using namespace Steinberg::Vst;

namespace gdl::vst {

namespace {

std::string toUtf8(const std::filesystem::path& p) {
    auto u = p.u8string();
    return std::string(u.begin(), u.end());
}


// Module bleiben geladen, solange der Host läuft: DLLs wieder zu entladen bringt manche Plugins zum Absturz.
std::map<std::string, VST3::Hosting::Module::Ptr>& moduleCache() {
    static std::map<std::string, VST3::Hosting::Module::Ptr> cache;
    return cache;
}

VST3::Hosting::Module::Ptr loadModule(const std::string& path, std::string& error) {
    auto& cache = moduleCache();
    if (auto it = cache.find(path); it != cache.end()) return it->second;
    auto m = VST3::Hosting::Module::create(path, error);
    if (m) cache[path] = m;
    return m;
}

FUnknown* hostContext() {
    static IPtr<HostApplication> host = owned(new HostApplication());
    return host.get();
}

std::atomic<std::uint32_t> g_faults{0};  // zählt Abstürze im Audio-Thread (für faultPending)
std::atomic<std::uint32_t> g_faultsSeen{0};

struct ParamChange {
    ParamID id;
    ParamValue value;
};

}  // namespace

std::vector<std::filesystem::path> defaultPluginDirs() {
    std::vector<std::filesystem::path> dirs;
#ifdef _WIN32
    auto env = [](const wchar_t* name) {
        wchar_t buf[MAX_PATH]{};
        const DWORD n = GetEnvironmentVariableW(name, buf, MAX_PATH);
        return n > 0 && n < MAX_PATH ? std::filesystem::path(buf) : std::filesystem::path();
    };
    if (auto c = env(L"CommonProgramFiles"); !c.empty()) dirs.push_back(c / L"VST3");
    if (auto l = env(L"LOCALAPPDATA"); !l.empty()) dirs.push_back(l / L"Programs" / L"Common" / L"VST3");
#else
    if (const char* h = std::getenv("HOME")) dirs.push_back(std::filesystem::path(h) / ".vst3");
    dirs.emplace_back("/usr/lib/vst3");
    dirs.emplace_back("/usr/local/lib/vst3");
#endif
    return dirs;
}

// ---------------------------------------------------------------------------------------------------------
// Ein geladenes Plugin
// ---------------------------------------------------------------------------------------------------------

class Plugin {
public:
    // Controller meldet Reglerbewegungen aus dem Plugin-Fenster → an den Audio-Thread weiterreichen
    class Handler : public U::Implements<U::Directly<IComponentHandler>> {
    public:
        explicit Handler(Plugin& p) : plugin_(p) {}
        tresult PLUGIN_API beginEdit(ParamID) override { return kResultOk; }
        tresult PLUGIN_API performEdit(ParamID id, ParamValue value) override {
            ParamChange c{id, value};
            plugin_.params_.pushBulk(std::span<const ParamChange>(&c, 1));
            return kResultOk;
        }
        tresult PLUGIN_API endEdit(ParamID) override { return kResultOk; }
        tresult PLUGIN_API restartComponent(int32 flags) override {
            if (flags & kLatencyChanged) plugin_.latencyDirty_ = true;
            return kResultOk;
        }

    private:
        Plugin& plugin_;
    };

#ifdef _WIN32
    class Frame : public U::Implements<U::Directly<IPlugFrame>> {
    public:
        HWND hwnd = nullptr;
        tresult PLUGIN_API resizeView(IPlugView* view, ViewRect* r) override {
            if (!hwnd || !r) return kInvalidArgument;
            RECT wr{0, 0, r->getWidth(), r->getHeight()};
            AdjustWindowRectEx(&wr, static_cast<DWORD>(GetWindowLongPtrW(hwnd, GWL_STYLE)), FALSE, 0);
            SetWindowPos(hwnd, nullptr, 0, 0, wr.right - wr.left, wr.bottom - wr.top, SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
            view->onSize(r);
            return kResultOk;
        }
    };
#endif

    std::string name, path, uid;
    int latency = 0;
    bool hasEditor = false;
    std::atomic<bool> faulted{false};

    Plugin(double sampleRate, int maxBlock) : sampleRate_(sampleRate), maxBlock_(maxBlock), params_(1024) {}
    ~Plugin() { shutdown(); }

    bool load(const std::string& modulePath, const std::string& classUid, std::string& error) {
        path = modulePath;
        uid = classUid;
        module_ = loadModule(modulePath, error);
        if (!module_) { if (error.empty()) error = "Plugin-Datei lässt sich nicht laden"; return false; }
        auto id = VST3::UID::fromString(classUid);
        if (!id) { error = "Ungültige Plugin-ID"; return false; }
        const auto& factory = module_->getFactory();
        for (const auto& ci : factory.classInfos())
            if (ci.ID() == *id) name = ci.name();
        component_ = factory.createInstance<IComponent>(*id);
        if (!component_) { error = "Plugin ließ sich nicht erzeugen"; return false; }
        if (component_->initialize(hostContext()) != kResultOk) { component_ = nullptr; error = "Plugin ließ sich nicht starten"; return false; }
        initialized_ = true;
        TUID ctrl{};
        if (component_->getControllerClassId(ctrl) == kResultOk && VST3::UID::fromTUID(ctrl) != *id) {
            controller_ = factory.createInstance<IEditController>(VST3::UID::fromTUID(ctrl));
            if (controller_ && controller_->initialize(hostContext()) != kResultOk) controller_ = nullptr;
            separateController_ = controller_ != nullptr;
        }
        if (!controller_) controller_ = FUnknownPtr<IEditController>(component_);  // Plugin ohne getrennten Controller
        if (controller_) {
            handler_ = owned(new Handler(*this));
            controller_->setComponentHandler(handler_);
            if (separateController_) {
                compCp_ = FUnknownPtr<IConnectionPoint>(component_);
                ctrlCp_ = FUnknownPtr<IConnectionPoint>(controller_);
                if (compCp_ && ctrlCp_) { compCp_->connect(ctrlCp_); ctrlCp_->connect(compCp_); }
            }
        }
        processor_ = FUnknownPtr<IAudioProcessor>(component_);
        if (!processor_) { error = "Kein Audio-Effekt"; return false; }
        if (processor_->canProcessSampleSize(kSample32) != kResultOk) { error = "Plugin kann kein 32-Bit-Float"; return false; }
        if (!setupBuses(error)) return false;
        ProcessSetup setup{kRealtime, kSample32, maxBlock_, sampleRate_};
        if (processor_->setupProcessing(setup) != kResultOk) { error = "Plugin lehnt 48 kHz / Blockgröße ab"; return false; }
        if (component_->setActive(true) != kResultOk) { error = "Plugin ließ sich nicht aktivieren"; return false; }
        active_ = true;
        prepareProcessData();
        latency = static_cast<int>(processor_->getLatencySamples());
        if (controller_) {
            IPtr<IPlugView> v = owned(controller_->createView(ViewType::kEditor));
            hasEditor = v != nullptr;
        }
        return true;
    }

    // Nach dem (optionalen) Zustand: Verarbeitung starten
    void start() {
        if (processor_ && !processing_) processing_ = processor_->setProcessing(true) == kResultOk || true;
    }

    // --- Audio-Thread -------------------------------------------------------------------------------------
    void process(float* left, float* right, std::size_t frames) noexcept {
        if (faulted.load(std::memory_order_relaxed) || !processor_ || frames == 0) return;
        const auto n = static_cast<int32>(std::min<std::size_t>(frames, static_cast<std::size_t>(maxBlock_)));
        std::memcpy(inBuf_[0].data(), left, static_cast<std::size_t>(n) * sizeof(float));
        std::memcpy(inBuf_[1].data(), right, static_cast<std::size_t>(n) * sizeof(float));
        // Reglerbewegungen aus dem Plugin-Fenster
        inChanges_.clearQueue();
        ParamChange buf[64];
        const std::size_t got = params_.popBulk(std::span<ParamChange>(buf, 64));
        for (std::size_t i = 0; i < got; ++i) {
            int32 idx = 0;
            if (auto* q = inChanges_.addParameterData(buf[i].id, idx)) q->addPoint(0, buf[i].value, idx);
        }
        outChanges_.clearQueue();
        data_.numSamples = n;
        context_.continousTimeSamples += n;
        context_.projectTimeSamples += n;
        if (!callProcess()) {
            faulted.store(true, std::memory_order_relaxed);
            g_faults.fetch_add(1, std::memory_order_relaxed);
            return;
        }
        float* o0 = outBuf_[0].data();
        float* o1 = mainOutChannels_ > 1 ? outBuf_[1].data() : o0;
        std::memcpy(left, o0, static_cast<std::size_t>(n) * sizeof(float));
        std::memcpy(right, o1, static_cast<std::size_t>(n) * sizeof(float));
    }

    // --- Zustand ----------------------------------------------------------------------------------------
    bool getState(std::string& raw) {
        if (!component_) return false;
        IPtr<MemoryStream> comp = owned(new MemoryStream());
        if (component_->getState(comp) != kResultOk) comp->setSize(0);
        IPtr<MemoryStream> ctrl = owned(new MemoryStream());
        if (!controller_ || !separateController_ || controller_->getState(ctrl) != kResultOk) ctrl->setSize(0);
        raw = "GAS-VST3";
        auto put = [&](MemoryStream& s) {
            const auto len = static_cast<std::uint32_t>(s.getSize());
            for (int i = 0; i < 4; ++i) raw.push_back(static_cast<char>((len >> (8 * i)) & 0xFF));
            raw.append(s.getData(), len);
        };
        put(*comp);
        put(*ctrl);
        return true;
    }

    bool setState(const std::string& raw) {
        if (!component_ || raw.size() < 16 || raw.compare(0, 8, "GAS-VST3") != 0) return false;
        std::size_t pos = 8;
        auto take = [&](std::string& out) {
            if (pos + 4 > raw.size()) return false;
            std::uint32_t len = 0;
            for (int i = 0; i < 4; ++i) len |= static_cast<std::uint32_t>(static_cast<unsigned char>(raw[pos + static_cast<std::size_t>(i)])) << (8 * i);
            pos += 4;
            if (pos + len > raw.size()) return false;
            out = raw.substr(pos, len);
            pos += len;
            return true;
        };
        std::string comp, ctrl;
        if (!take(comp) || !take(ctrl)) return false;
        if (!comp.empty()) {
            IPtr<MemoryStream> s = owned(new MemoryStream());
            int32 w = 0;
            s->write(comp.data(), static_cast<int32>(comp.size()), &w);
            s->seek(0, IBStream::kIBSeekSet, nullptr);
            component_->setState(s);
            if (controller_) {
                s->seek(0, IBStream::kIBSeekSet, nullptr);
                controller_->setComponentState(s);
            }
        }
        if (!ctrl.empty() && controller_ && separateController_) {
            IPtr<MemoryStream> s = owned(new MemoryStream());
            int32 w = 0;
            s->write(ctrl.data(), static_cast<int32>(ctrl.size()), &w);
            s->seek(0, IBStream::kIBSeekSet, nullptr);
            controller_->setState(s);
        }
        latency = static_cast<int>(processor_->getLatencySamples());
        return true;
    }

    // --- Editor (Windows) -------------------------------------------------------------------------------
    bool openEditor(const std::string& title, std::string& error) {
#ifdef _WIN32
        if (editorWnd_) { ShowWindow(editorWnd_, SW_SHOWNORMAL); SetForegroundWindow(editorWnd_); return true; }
        if (!controller_) { error = "Plugin hat keine Bedienoberfläche"; return false; }
        view_ = owned(controller_->createView(ViewType::kEditor));
        if (!view_ || view_->isPlatformTypeSupported(kPlatformTypeHWND) != kResultTrue) { view_ = nullptr; error = "Plugin hat keine Bedienoberfläche"; return false; }
        static bool registered = false;
        if (!registered) {
            WNDCLASSEXW wc{};
            wc.cbSize = sizeof wc;
            wc.lpfnWndProc = &Plugin::wndProc;
            wc.hInstance = GetModuleHandleW(nullptr);
            wc.lpszClassName = L"GASPluginWindow";
            wc.hCursor = LoadCursor(nullptr, IDC_ARROW);
            wc.hbrBackground = reinterpret_cast<HBRUSH>(COLOR_WINDOW + 1);
            RegisterClassExW(&wc);
            registered = true;
        }
        ViewRect r{0, 0, 600, 400};
        view_->getSize(&r);
        const DWORD style = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX | (view_->canResize() == kResultTrue ? WS_THICKFRAME | WS_MAXIMIZEBOX : 0);
        RECT wr{0, 0, r.getWidth(), r.getHeight()};
        AdjustWindowRectEx(&wr, style, FALSE, 0);
        std::wstring wtitle(static_cast<std::size_t>(MultiByteToWideChar(CP_UTF8, 0, title.c_str(), -1, nullptr, 0)), L'\0');
        MultiByteToWideChar(CP_UTF8, 0, title.c_str(), -1, wtitle.data(), static_cast<int>(wtitle.size()));
        editorWnd_ = CreateWindowExW(WS_EX_APPWINDOW, L"GASPluginWindow", wtitle.c_str(), style, CW_USEDEFAULT, CW_USEDEFAULT,
                                     wr.right - wr.left, wr.bottom - wr.top, nullptr, nullptr, GetModuleHandleW(nullptr), nullptr);
        if (!editorWnd_) { view_ = nullptr; error = "Fenster ließ sich nicht öffnen"; return false; }
        SetWindowLongPtrW(editorWnd_, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(this));
        frame_ = owned(new Frame());
        frame_->hwnd = editorWnd_;
        view_->setFrame(frame_);
        if (view_->attached(editorWnd_, kPlatformTypeHWND) != kResultOk) {
            DestroyWindow(editorWnd_);
            editorWnd_ = nullptr;
            view_ = nullptr;
            error = "Plugin-Oberfläche ließ sich nicht anzeigen";
            return false;
        }
        ShowWindow(editorWnd_, SW_SHOWNORMAL);
        SetForegroundWindow(editorWnd_);
        return true;
#else
        (void)title;
        error = "Plugin-Fenster gibt es nur unter Windows";
        return false;
#endif
    }

    void closeEditor() {
#ifdef _WIN32
        if (view_) {
            view_->removed();
            view_->setFrame(nullptr);
            view_ = nullptr;
        }
        if (editorWnd_) {
            SetWindowLongPtrW(editorWnd_, GWLP_USERDATA, 0);
            DestroyWindow(editorWnd_);
            editorWnd_ = nullptr;
        }
#endif
    }

private:
    friend class Handler;

#ifdef _WIN32
    static LRESULT CALLBACK wndProc(HWND h, UINT msg, WPARAM w, LPARAM l) {
        auto* self = reinterpret_cast<Plugin*>(GetWindowLongPtrW(h, GWLP_USERDATA));
        if (msg == WM_CLOSE && self) { self->closeEditor(); return 0; }
        if (msg == WM_SIZE && self && self->view_) {
            RECT rc;
            GetClientRect(h, &rc);
            ViewRect vr{0, 0, rc.right, rc.bottom};
            self->view_->onSize(&vr);
        }
        return DefWindowProcW(h, msg, w, l);
    }
#endif

    bool setupBuses(std::string& error) {
        const int32 nIn = component_->getBusCount(kAudio, kInput);
        const int32 nOut = component_->getBusCount(kAudio, kOutput);
        if (nOut < 1) { error = "Plugin hat keinen Audio-Ausgang (Instrument?)"; return false; }
        std::vector<SpeakerArrangement> ins(static_cast<std::size_t>(nIn)), outs(static_cast<std::size_t>(nOut));
        for (int32 i = 0; i < nIn; ++i) processor_->getBusArrangement(kInput, i, ins[static_cast<std::size_t>(i)]);
        for (int32 i = 0; i < nOut; ++i) processor_->getBusArrangement(kOutput, i, outs[static_cast<std::size_t>(i)]);
        if (nIn > 0) ins[0] = SpeakerArr::kStereo;
        outs[0] = SpeakerArr::kStereo;
        if (processor_->setBusArrangements(ins.data(), nIn, outs.data(), nOut) != kResultTrue) {
            // Stereo abgelehnt: nimm, was das Plugin vorgibt (z. B. Mono)
            for (int32 i = 0; i < nIn; ++i) processor_->getBusArrangement(kInput, i, ins[static_cast<std::size_t>(i)]);
            for (int32 i = 0; i < nOut; ++i) processor_->getBusArrangement(kOutput, i, outs[static_cast<std::size_t>(i)]);
        }
        inArr_ = ins;
        outArr_ = outs;
        mainOutChannels_ = SpeakerArr::getChannelCount(outs[0]);
        if (mainOutChannels_ < 1 || mainOutChannels_ > 8) { error = "Unpassende Kanalzahl"; return false; }
        for (int32 i = 0; i < nIn; ++i) component_->activateBus(kAudio, kInput, i, i == 0);
        for (int32 i = 0; i < nOut; ++i) component_->activateBus(kAudio, kOutput, i, i == 0);
        return true;
    }

    void prepareProcessData() {
        const auto mb = static_cast<std::size_t>(maxBlock_);
        for (auto& b : inBuf_) b.assign(mb, 0.0f);
        for (auto& b : outBuf_) b.assign(mb, 0.0f);
        zero_.assign(mb, 0.0f);
        scratch_.assign(mb * 16, 0.0f);
        inBuses_.assign(inArr_.size(), AudioBusBuffers{});
        outBuses_.assign(outArr_.size(), AudioBusBuffers{});
        inPtrs_.clear();
        outPtrs_.clear();
        inPtrs_.resize(inArr_.size());
        outPtrs_.resize(outArr_.size());
        std::size_t scratchUsed = 0;
        for (std::size_t b = 0; b < inArr_.size(); ++b) {
            const int32 ch = SpeakerArr::getChannelCount(inArr_[b]);
            inPtrs_[b].resize(static_cast<std::size_t>(std::max(ch, 1)));
            for (int32 c = 0; c < ch; ++c)
                inPtrs_[b][static_cast<std::size_t>(c)] = b == 0 ? inBuf_[std::min<std::size_t>(static_cast<std::size_t>(c), 1)].data() : zero_.data();
            inBuses_[b].numChannels = ch;
            inBuses_[b].channelBuffers32 = inPtrs_[b].data();
            inBuses_[b].silenceFlags = b == 0 ? 0 : ~0ull;
        }
        for (std::size_t b = 0; b < outArr_.size(); ++b) {
            const int32 ch = SpeakerArr::getChannelCount(outArr_[b]);
            outPtrs_[b].resize(static_cast<std::size_t>(std::max(ch, 1)));
            for (int32 c = 0; c < ch; ++c) {
                float* p;
                if (b == 0 && c < 2) p = outBuf_[static_cast<std::size_t>(c)].data();
                else if (scratchUsed + mb <= scratch_.size()) { p = scratch_.data() + scratchUsed; scratchUsed += mb; }
                else p = scratch_.data();
                outPtrs_[b][static_cast<std::size_t>(c)] = p;
            }
            outBuses_[b].numChannels = ch;
            outBuses_[b].channelBuffers32 = outPtrs_[b].data();
        }
        inChanges_.setMaxParameters(64);
        outChanges_.setMaxParameters(64);
        context_ = ProcessContext{};
        context_.sampleRate = sampleRate_;
        context_.tempo = 120.0;
        context_.timeSigNumerator = 4;
        context_.timeSigDenominator = 4;
        context_.state = ProcessContext::kPlaying | ProcessContext::kTempoValid | ProcessContext::kTimeSigValid | ProcessContext::kContTimeValid;
        data_ = ProcessData{};
        data_.processMode = kRealtime;
        data_.symbolicSampleSize = kSample32;
        data_.numInputs = static_cast<int32>(inBuses_.size());
        data_.numOutputs = static_cast<int32>(outBuses_.size());
        data_.inputs = inBuses_.empty() ? nullptr : inBuses_.data();
        data_.outputs = outBuses_.data();
        data_.inputParameterChanges = &inChanges_;
        data_.outputParameterChanges = &outChanges_;
        data_.processContext = &context_;
    }

#if defined(_MSC_VER)
    // Abgestürztes Plugin (Zugriffsverletzung o. Ä.) legt nicht den ganzen Audio-Host lahm.
    static int sehProcess(IAudioProcessor* p, ProcessData* d) {
        __try {
            return p->process(*d) == kResultOk ? 1 : 0;
        } __except (EXCEPTION_EXECUTE_HANDLER) {
            return -1;
        }
    }
    bool callProcess() noexcept { return sehProcess(processor_.get(), &data_) >= 0; }
#else
    bool callProcess() noexcept { processor_->process(data_); return true; }
#endif

    void shutdown() {
        closeEditor();
        if (processor_ && processing_) processor_->setProcessing(false);
        processing_ = false;
        if (component_ && active_) component_->setActive(false);
        active_ = false;
        if (compCp_ && ctrlCp_) { compCp_->disconnect(ctrlCp_); ctrlCp_->disconnect(compCp_); }
        compCp_ = nullptr;
        ctrlCp_ = nullptr;
        if (controller_) controller_->setComponentHandler(nullptr);
        if (controller_ && separateController_) controller_->terminate();
        controller_ = nullptr;
        processor_ = nullptr;
        if (component_ && initialized_) component_->terminate();
        component_ = nullptr;
        initialized_ = false;
    }

    double sampleRate_;
    int32 maxBlock_;
    VST3::Hosting::Module::Ptr module_;
    IPtr<IComponent> component_;
    IPtr<IEditController> controller_;
    IPtr<IAudioProcessor> processor_;
    IPtr<IConnectionPoint> compCp_, ctrlCp_;
    IPtr<Handler> handler_;
    bool separateController_ = false, initialized_ = false, active_ = false, processing_ = false;
    std::atomic<bool> latencyDirty_{false};
    engine::SpscRing<ParamChange> params_;
    std::vector<SpeakerArrangement> inArr_, outArr_;
    int32 mainOutChannels_ = 2;
    std::vector<float> inBuf_[2], outBuf_[2], zero_, scratch_;
    std::vector<AudioBusBuffers> inBuses_, outBuses_;
    std::vector<std::vector<float*>> inPtrs_, outPtrs_;
    ParameterChanges inChanges_, outChanges_;
    ProcessContext context_{};
    ProcessData data_{};
#ifdef _WIN32
    IPtr<IPlugView> view_;
    IPtr<Frame> frame_;
    HWND editorWnd_ = nullptr;
#endif
};

// ---------------------------------------------------------------------------------------------------------
// Insert-Kette eines Kanals (Audio-Thread)
// ---------------------------------------------------------------------------------------------------------

class Manager::Chain : public engine::InsertProcessor {
public:
    std::vector<std::shared_ptr<Plugin>> plugins;  // nur aktive (nicht überbrückte) in Reihenfolge
    void process(float* left, float* right, std::size_t frames) noexcept override {
        for (auto& p : plugins) p->process(left, right, frames);
    }
};

// ---------------------------------------------------------------------------------------------------------
// Plugin-Thread: führt alle Steueraufgaben nacheinander aus (unter Windows mit Nachrichtenschleife für Editoren)
// ---------------------------------------------------------------------------------------------------------

struct Manager::Worker {
    std::thread thread;
    std::mutex mutex;
    std::condition_variable cv;
    std::deque<std::function<void()>> tasks;
    bool stop = false;
    std::thread::id id;
#ifdef _WIN32
    HANDLE wake = CreateEventW(nullptr, FALSE, FALSE, nullptr);
#endif

    Worker() {
        std::promise<void> ready;
        auto f = ready.get_future();
        thread = std::thread([this, &ready] {
            id = std::this_thread::get_id();
            ready.set_value();
            loop();
        });
        f.wait();
    }
    ~Worker() {
        {
            std::lock_guard lock(mutex);
            stop = true;
        }
        cv.notify_all();
#ifdef _WIN32
        SetEvent(wake);
#endif
        if (thread.joinable()) thread.join();
#ifdef _WIN32
        CloseHandle(wake);
#endif
    }
    void post(std::function<void()> fn) {
        {
            std::lock_guard lock(mutex);
            tasks.push_back(std::move(fn));
        }
        cv.notify_all();
#ifdef _WIN32
        SetEvent(wake);
#endif
    }
    void loop() {
#ifdef _WIN32
        OleInitialize(nullptr);  // manche Plugin-Oberflächen brauchen OLE (Drag & Drop)
#endif
        for (;;) {
            std::function<void()> fn;
            {
                std::unique_lock lock(mutex);
#ifdef _WIN32
                if (tasks.empty() && !stop) {
                    lock.unlock();
                    MsgWaitForMultipleObjects(1, &wake, FALSE, 50, QS_ALLINPUT);
                    MSG msg;
                    while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) {
                        TranslateMessage(&msg);
                        DispatchMessageW(&msg);
                    }
                    continue;
                }
#else
                cv.wait(lock, [&] { return stop || !tasks.empty(); });
#endif
                if (tasks.empty() && stop) break;
                fn = std::move(tasks.front());
                tasks.pop_front();
            }
            fn();
        }
#ifdef _WIN32
        OleUninitialize();
#endif
    }
};

Manager::Manager(engine::Engine& engine, double sampleRate, int maxBlock)
    : engine_(engine), sampleRate_(sampleRate), maxBlock_(maxBlock), worker_(std::make_unique<Worker>()) {}

Manager::~Manager() {
    runOnPluginThread([this] {
        for (auto& [node, chain] : chains_) engine_.setInsert(node, nullptr);
        collectRetired(true);
        chains_.clear();
        // Kurz warten, damit der Audio-Thread keine alte Kette mehr rechnet
        std::this_thread::sleep_for(std::chrono::milliseconds(30));
        nodes_.clear();
        retired_.clear();
    });
    worker_.reset();
}

void Manager::runOnPluginThread(const std::function<void()>& fn) {
    if (std::this_thread::get_id() == worker_->id) { fn(); return; }
    std::promise<void> done;
    auto f = done.get_future();
    worker_->post([&] {
        try { fn(); } catch (...) {}
        done.set_value();
    });
    f.wait();
}

void Manager::collectRetired(bool wait) {
    // Alte Ketten erst freigeben, wenn der Audio-Thread sicher einen neuen Block begonnen hat
    // (oder gar nicht läuft: dann bewegt sich der Zähler nicht – nach kurzer Wartezeit ebenfalls frei).
    const auto start = std::chrono::steady_clock::now();
    for (;;) {
        const auto blocks = engine_.stats().blocksProcessed;
        std::erase_if(retired_, [&](const Retired& r) { return blocks >= r.block + 2; });
        if (retired_.empty() || !wait) return;
        if (std::chrono::steady_clock::now() - start > std::chrono::milliseconds(200)) { retired_.clear(); return; }
        std::this_thread::sleep_for(std::chrono::milliseconds(2));
    }
}

void Manager::rebuild(const engine::Uuid& node) {
    auto chain = std::make_unique<Chain>();
    if (auto it = nodes_.find(node); it != nodes_.end())
        for (auto& s : it->second)
            if (!s.bypass && !s.plugin->faulted.load()) chain->plugins.push_back(s.plugin);
    Chain* fresh = chain->plugins.empty() ? nullptr : chain.get();
    engine_.setInsert(node, fresh);
    if (auto old = chains_.find(node); old != chains_.end() && old->second) {
        retired_.push_back({std::move(old->second), engine_.stats().blocksProcessed});
        chains_.erase(old);
    }
    if (fresh) chains_[node] = std::move(chain);
    collectRetired(true);
}

Manager::Slot* Manager::find(const engine::Uuid& node, const std::string& slot) {
    auto it = nodes_.find(node);
    if (it == nodes_.end()) return nullptr;
    for (auto& s : it->second)
        if (s.id == slot) return &s;
    return nullptr;
}

std::vector<PluginInfo> Manager::scan(const std::vector<std::filesystem::path>& dirs, std::vector<std::string>& errors) {
    std::vector<PluginInfo> found;
    runOnPluginThread([&] {
        std::vector<std::filesystem::path> modules;
        for (const auto& d : dirs) {
            std::error_code ec;
            if (!std::filesystem::is_directory(d, ec)) continue;
            auto it = std::filesystem::recursive_directory_iterator(d, std::filesystem::directory_options::skip_permission_denied, ec);
            for (; !ec && it != std::filesystem::recursive_directory_iterator(); it.increment(ec)) {
                const auto& p = it->path();
                std::string ext = p.extension().string();
                std::transform(ext.begin(), ext.end(), ext.begin(), [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
                if (ext != ".vst3") continue;
                modules.push_back(p);
                if (it->is_directory(ec)) it.disable_recursion_pending();  // Bundle nicht weiter durchsuchen
            }
        }
        std::sort(modules.begin(), modules.end());
        for (const auto& m : modules) {
            std::string err;
            auto mod = loadModule(toUtf8(m), err);
            if (!mod) { errors.push_back(toUtf8(m.filename()) + ": " + (err.empty() ? "lässt sich nicht laden" : err)); continue; }
            for (const auto& ci : mod->getFactory().classInfos()) {
                if (ci.category() != kVstAudioEffectClass) continue;
                const auto sub = ci.subCategoriesString();
                if (sub.find("Instrument") != std::string::npos && sub.find("Fx") == std::string::npos) continue;  // nur Effekte
                found.push_back({toUtf8(m), ci.ID().toString(), ci.name(), ci.vendor(), ci.version(), sub});
            }
        }
        std::sort(found.begin(), found.end(), [](const PluginInfo& a, const PluginInfo& b) { return a.name < b.name; });
    });
    std::lock_guard lock(scanMutex_);
    scanned_ = found;
    return found;
}

std::vector<PluginInfo> Manager::lastScan() const {
    std::lock_guard lock(scanMutex_);
    return scanned_;
}

bool Manager::add(const engine::Uuid& node, const std::string& slot, const std::string& path, const std::string& uid,
                  const std::string& state, bool bypass, int index, std::string& error) {
    bool ok = false;
    runOnPluginThread([&] {
        if (find(node, slot)) { error = "Slot schon belegt"; return; }
        auto p = std::make_shared<Plugin>(sampleRate_, maxBlock_);
        if (!p->load(path, uid, error)) return;
        if (!state.empty()) {
            std::string raw;
            if (unbase64(state, raw)) p->setState(raw);
        }
        p->start();
        auto& list = nodes_[node];
        Slot s{slot, std::move(p), bypass, false};
        if (index < 0 || index >= static_cast<int>(list.size())) list.push_back(std::move(s));
        else list.insert(list.begin() + index, std::move(s));
        rebuild(node);
        ok = true;
    });
    return ok;
}

bool Manager::remove(const engine::Uuid& node, const std::string& slot) {
    bool ok = false;
    runOnPluginThread([&] {
        auto it = nodes_.find(node);
        if (it == nodes_.end()) return;
        const auto before = it->second.size();
        std::shared_ptr<Plugin> gone;
        std::erase_if(it->second, [&](Slot& s) {
            if (s.id != slot) return false;
            gone = s.plugin;
            return true;
        });
        ok = it->second.size() != before;
        if (it->second.empty()) nodes_.erase(it);
        rebuild(node);  // wartet, bis der Audio-Thread die alte Kette los ist
        if (gone) gone->closeEditor();
        gone.reset();   // Plugin hier (Plugin-Thread) beenden
    });
    return ok;
}

bool Manager::setBypass(const engine::Uuid& node, const std::string& slot, bool bypass) {
    bool ok = false;
    runOnPluginThread([&] {
        if (auto* s = find(node, slot)) {
            s->bypass = bypass;
            rebuild(node);
            ok = true;
        }
    });
    return ok;
}

bool Manager::move(const engine::Uuid& node, const std::string& slot, int index) {
    bool ok = false;
    runOnPluginThread([&] {
        auto it = nodes_.find(node);
        if (it == nodes_.end()) return;
        auto& list = it->second;
        auto pos = std::find_if(list.begin(), list.end(), [&](const Slot& s) { return s.id == slot; });
        if (pos == list.end()) return;
        Slot s = std::move(*pos);
        list.erase(pos);
        index = std::clamp(index, 0, static_cast<int>(list.size()));
        list.insert(list.begin() + index, std::move(s));
        rebuild(node);
        ok = true;
    });
    return ok;
}

void Manager::clear() {
    runOnPluginThread([&] {
        std::vector<engine::Uuid> ids;
        for (auto& [n, _] : nodes_) ids.push_back(n);
        std::vector<std::shared_ptr<Plugin>> gone;
        for (auto& [n, list] : nodes_)
            for (auto& s : list) gone.push_back(s.plugin);
        nodes_.clear();
        for (const auto& n : ids) rebuild(n);
        for (auto& g : gone) g->closeEditor();
        gone.clear();
    });
}

std::vector<Manager::SavedState> Manager::states() {
    std::vector<SavedState> out;
    runOnPluginThread([&] {
        for (auto& [node, list] : nodes_)
            for (auto& s : list) {
                std::string raw;
                if (s.plugin->getState(raw)) out.push_back({node, s.id, base64(raw)});
            }
    });
    return out;
}

std::vector<InsertState> Manager::list(const engine::Uuid& node) {
    std::vector<InsertState> out;
    runOnPluginThread([&] {
        if (auto it = nodes_.find(node); it != nodes_.end())
            for (auto& s : it->second)
                out.push_back({s.id, s.plugin->name, s.plugin->path, s.plugin->uid, s.bypass, s.plugin->faulted.load(), s.plugin->hasEditor, s.plugin->latency});
    });
    return out;
}

std::map<engine::Uuid, std::vector<InsertState>> Manager::listAll() {
    std::map<engine::Uuid, std::vector<InsertState>> out;
    runOnPluginThread([&] {
        for (auto& [node, list] : nodes_)
            for (auto& s : list)
                out[node].push_back({s.id, s.plugin->name, s.plugin->path, s.plugin->uid, s.bypass, s.plugin->faulted.load(), s.plugin->hasEditor, s.plugin->latency});
    });
    return out;
}

bool Manager::openEditor(const engine::Uuid& node, const std::string& slot, const std::string& title, std::string& error) {
    bool ok = false;
    runOnPluginThread([&] {
        auto* s = find(node, slot);
        if (!s) { error = "Plugin nicht gefunden"; return; }
        ok = s->plugin->openEditor(title, error);
    });
    return ok;
}

void Manager::syncNodes(const std::vector<engine::Uuid>& nodes) {
    runOnPluginThread([&] {
        std::vector<engine::Uuid> drop;
        for (auto& [n, _] : nodes_)
            if (std::find(nodes.begin(), nodes.end(), n) == nodes.end()) drop.push_back(n);
        std::vector<std::shared_ptr<Plugin>> gone;
        for (const auto& n : drop) {
            for (auto& s : nodes_[n]) gone.push_back(s.plugin);
            nodes_.erase(n);
            rebuild(n);
        }
        // Übrige neu einhängen: ein neu vergebener Engine-Platz startet ohne Kette
        for (auto& [n, chain] : chains_) engine_.setInsert(n, chain.get());
        for (auto& g : gone) g->closeEditor();
        gone.clear();
    });
}

bool Manager::faultPending() const noexcept { return g_faults.load(std::memory_order_relaxed) != g_faultsSeen.load(std::memory_order_relaxed); }

std::vector<std::pair<engine::Uuid, std::string>> Manager::takeFaults() {
    std::vector<std::pair<engine::Uuid, std::string>> out;
    g_faultsSeen.store(g_faults.load());
    runOnPluginThread([&] {
        bool changed = false;
        for (auto& [node, list] : nodes_)
            for (auto& s : list)
                if (s.plugin->faulted.load() && !s.faultReported) {
                    s.faultReported = true;
                    out.emplace_back(node, s.id);
                    changed = true;
                }
        if (changed)
            for (const auto& [n, _] : out) rebuild(n);  // abgestürzte Plugins aus der Kette nehmen
    });
    return out;
}

std::string Manager::base64(const std::string& raw) {
    static const char* t = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    std::string out;
    out.reserve((raw.size() + 2) / 3 * 4);
    std::size_t i = 0;
    for (; i + 2 < raw.size(); i += 3) {
        const auto v = (static_cast<unsigned char>(raw[i]) << 16) | (static_cast<unsigned char>(raw[i + 1]) << 8) | static_cast<unsigned char>(raw[i + 2]);
        out += t[(v >> 18) & 63];
        out += t[(v >> 12) & 63];
        out += t[(v >> 6) & 63];
        out += t[v & 63];
    }
    if (i < raw.size()) {
        auto v = static_cast<unsigned char>(raw[i]) << 16;
        if (i + 1 < raw.size()) v |= static_cast<unsigned char>(raw[i + 1]) << 8;
        out += t[(v >> 18) & 63];
        out += t[(v >> 12) & 63];
        out += i + 1 < raw.size() ? t[(v >> 6) & 63] : '=';
        out += '=';
    }
    return out;
}

bool Manager::unbase64(const std::string& text, std::string& raw) {
    raw.clear();
    int val = 0, bits = -8;
    for (char c : text) {
        int d;
        if (c >= 'A' && c <= 'Z') d = c - 'A';
        else if (c >= 'a' && c <= 'z') d = c - 'a' + 26;
        else if (c >= '0' && c <= '9') d = c - '0' + 52;
        else if (c == '+') d = 62;
        else if (c == '/') d = 63;
        else if (c == '=') break;
        else if (c == '\n' || c == '\r' || c == ' ') continue;
        else return false;
        val = (val << 6) | d;
        bits += 6;
        if (bits >= 0) {
            raw.push_back(static_cast<char>((val >> bits) & 0xFF));
            bits -= 8;
        }
    }
    return true;
}

}  // namespace gdl::vst
