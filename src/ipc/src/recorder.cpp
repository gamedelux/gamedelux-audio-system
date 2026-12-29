#include "gdl/ipc/recorder.hpp"

#include "gdl/ipc/media_encode.hpp"

#include <chrono>
#include <cstdio>
#include <fstream>
#include <sstream>
#include <system_error>

namespace gdl::ipc {

namespace {

std::filesystem::path u8path(const std::string& s) { return std::filesystem::path(reinterpret_cast<const char8_t*>(s.c_str())); }
std::string utf8(const std::filesystem::path& p) {
    auto u = p.u8string();
    return std::string(u.begin(), u.end());
}

bool isLossy(RecordFormat f) { return f == RecordFormat::Mp3 || f == RecordFormat::Aac; }

engine::WavSampleFormat wavFormatFor(RecordFormat f) {
    switch (f) {
        case RecordFormat::Wav24:
        case RecordFormat::Mp3:
        case RecordFormat::Aac: return engine::WavSampleFormat::Pcm24;  // Zwischen-WAV für MP3/AAC
        case RecordFormat::Wav16: return engine::WavSampleFormat::Pcm16;
        default: return engine::WavSampleFormat::Float32;
    }
}

bool writeFileAtomic(const std::filesystem::path& p, const std::string& text) {
    auto tmp = p;
    tmp += ".tmp";
    {
        std::ofstream o(tmp, std::ios::binary | std::ios::trunc);
        if (!o) return false;
        o << text;
        if (!o) return false;
    }
    std::error_code ec;
    std::filesystem::rename(tmp, p, ec);
    return !ec;
}

std::string clockText(double sec) {
    if (sec < 0) sec = 0;
    const auto ms = static_cast<long long>(sec * 1000.0 + 0.5);
    char b[32];
    std::snprintf(b, sizeof b, "%02lld:%02lld:%02lld.%03lld", ms / 3600000, ms / 60000 % 60, ms / 1000 % 60, ms % 1000);
    return b;
}

// Tabs/Zeilenumbrüche/Semikolons würden die Markerlisten zerlegen
std::string cleanLabel(std::string l) {
    for (auto& c : l)
        if (c == '\t' || c == '\n' || c == '\r' || c == ';') c = ' ';
    if (l.size() > 120) l.resize(120);
    return l;
}

std::string readFile(const std::filesystem::path& p) {
    std::ifstream i(p, std::ios::binary);
    std::stringstream ss;
    ss << i.rdbuf();
    return ss.str();
}

}  // namespace

std::optional<RecordFormat> parseRecordFormat(std::string_view s) {
    if (s == "wav32f" || s == "wav") return RecordFormat::Wav32f;
    if (s == "wav24") return RecordFormat::Wav24;
    if (s == "wav16") return RecordFormat::Wav16;
    if (s == "flac") return RecordFormat::Flac;
    if (s == "mp3") return RecordFormat::Mp3;
    if (s == "aac" || s == "m4a") return RecordFormat::Aac;
    return std::nullopt;
}

std::string_view recordFormatName(RecordFormat f) {
    switch (f) {
        case RecordFormat::Wav24: return "wav24";
        case RecordFormat::Wav16: return "wav16";
        case RecordFormat::Flac: return "flac";
        case RecordFormat::Mp3: return "mp3";
        case RecordFormat::Aac: return "aac";
        default: return "wav32f";
    }
}

std::string_view recordFormatExtension(RecordFormat f) {
    switch (f) {
        case RecordFormat::Flac: return ".flac";
        case RecordFormat::Mp3: return ".mp3";
        case RecordFormat::Aac: return ".m4a";
        default: return ".wav";
    }
}

Recorder::~Recorder() {
    if (running_) stop();
    if (convertThread_.joinable()) convertThread_.join();
}

std::string Recorder::sanitize(const std::string& name) {
    std::string out;
    for (unsigned char c : name) {
        if (c < 32 || std::string_view("<>:\"/\\|?*").find(static_cast<char>(c)) != std::string_view::npos) out += '_';
        else out += static_cast<char>(c);
    }
    while (!out.empty() && (out.back() == ' ' || out.back() == '.')) out.pop_back();
    while (!out.empty() && out.front() == ' ') out.erase(out.begin());
    return out.empty() ? std::string("Spur") : out;
}

bool Recorder::openPart(Track& t) {
    const auto n = t.parts.size() + 1;
    const bool flac = format_ == RecordFormat::Flac;
    const std::string ext = flac ? ".flac" : ".wav";
    auto file = n == 1 ? t.baseName + ext : t.baseName + " (" + std::to_string(n) + ")" + ext;
    auto path = dir_ / u8path(file);
    if (flac ? !t.flac.open(path, sampleRate_, 2, 24) : !t.wav.open(path, sampleRate_, 2, wavFormatFor(format_))) return false;
    t.parts.push_back({path, flac});
    t.partBytes = 0;
    return true;
}

bool Recorder::start(const std::filesystem::path& folder, const std::string& sessionName, const std::vector<RecordTrackSpec>& specs,
                     engine::TapPoint tap, std::uint32_t sampleRate, std::string& error, RecordFormat format) {
    if (running_) { error = "Aufnahme läuft bereits"; return false; }
    if (specs.empty()) { error = "Keine Spur scharf geschaltet"; return false; }
    if (isLossy(format) && !lossyAvailable(format == RecordFormat::Mp3 ? LossyCodec::Mp3 : LossyCodec::Aac)) {
        error = format == RecordFormat::Mp3 ? "Kein MP3-Encoder in Windows gefunden" : "Kein AAC-Encoder in Windows gefunden";
        return false;
    }
    std::error_code ec;
    dir_ = folder / u8path(sanitize(sessionName));
    std::filesystem::create_directories(dir_, ec);
    if (ec || !std::filesystem::is_directory(dir_)) { error = "Ordner kann nicht angelegt werden: " + ec.message(); return false; }
    sampleRate_ = sampleRate;
    format_ = format;
    tracks_.clear();
    {
        // Platz für mindestens minStartSeconds plus Reserve – sonst gar nicht erst anfangen.
        const double rate = static_cast<double>(specs.size()) * 2.0 * sampleRate * (format == RecordFormat::Wav16 ? 2 : format == RecordFormat::Wav32f ? 4 : 3) *
                            (format == RecordFormat::Flac ? 0.7 : 1.0);
        const auto avail = fakeFreeBytes ? *fakeFreeBytes : std::filesystem::space(dir_, ec).available;
        if (!ec && static_cast<double>(avail) < static_cast<double>(reserveBytes) + rate * minStartSeconds) {
            char b[160];
            std::snprintf(b, sizeof b, "Zu wenig Speicherplatz auf dem Ziellaufwerk: %.1f GB frei, nötig sind mindestens %.1f GB",
                          static_cast<double>(avail) / 1073741824.0, (static_cast<double>(reserveBytes) + rate * minStartSeconds) / 1073741824.0);
            error = b;
            return false;
        }
        ec.clear();
    }
    std::vector<engine::CaptureTrack> capture;
    int index = 1;
    for (const auto& s : specs) {
        auto t = std::make_unique<Track>();
        const std::string num = (index < 10 ? "0" : "") + std::to_string(index);
        ++index;
        t->baseName = num + " " + sanitize(s.name);
        if (!openPart(*t)) { error = "Datei kann nicht geschrieben werden: " + t->baseName; tracks_.clear(); return false; }
        tracks_.push_back(std::move(t));
        capture.push_back({s.node, tap});
    }
    buffers_ = engine_.startCapture(capture, static_cast<std::size_t>(sampleRate) * 4);  // 4 s Reserve je Spur
    if (!buffers_) {
        error = "Mindestens ein Kanal ist nicht im aktuellen Graphen";
        for (auto& t : tracks_) {
            t->wav.close();
            t->flac.close();
            for (auto& p : t->parts) std::filesystem::remove(p.path, ec);
        }
        tracks_.clear();
        return false;
    }
    scratch_.assign(static_cast<std::size_t>(sampleRate) * 2, 0.0f);
    writeError_ = false;
    markers_.clear();
    diskFull_ = false;
    remainingSeconds_ = -1;
    // Merker zuerst: ab jetzt ist die Aufnahme nach einem Absturz auffindbar.
    {
        std::lock_guard lock(mutex_);
        writeMarker();
    }
    if (!stateFile.empty()) {
        std::filesystem::create_directories(stateFile.parent_path(), ec);
        writeFileAtomic(stateFile, utf8(dir_));
    }
    running_ = true;
    thread_ = std::thread([this] { loop(); });
    return true;
}

void Recorder::loop() {
    auto lastCheck = std::chrono::steady_clock::now();
    int sinceDurable = 0;
    while (running_) {
        drain(false);
        std::this_thread::sleep_for(std::chrono::milliseconds(25));
        const auto now = std::chrono::steady_clock::now();
        if (now - lastCheck >= checkpointEvery) {
            lastCheck = now;
            // alle 5 Sicherungspunkte (≈10 s) auch physisch auf die Platte – übersteht dann sogar Stromausfall
            const bool durable = ++sinceDurable >= 5;
            if (durable) sinceDurable = 0;
            std::lock_guard lock(mutex_);
            checkSpace();
            checkpoint(durable || diskFull_);
            if (diskFull_) break;  // gesichert; der Host beendet die Aufnahme jetzt
        }
    }
}

double Recorder::bytesPerSecond() const noexcept {
    const double bps = format_ == RecordFormat::Wav16 ? 2 : format_ == RecordFormat::Wav32f ? 4 : 3;
    return static_cast<double>(tracks_.size()) * 2.0 * sampleRate_ * bps * (format_ == RecordFormat::Flac ? 0.7 : 1.0);
}

std::uint64_t Recorder::freeBytes() const {
    if (fakeFreeBytes) return *fakeFreeBytes;
    std::error_code ec;
    const auto sp = std::filesystem::space(dir_, ec);
    return ec ? ~0ull : sp.available;
}

void Recorder::checkSpace() {
    const auto avail = freeBytes();
    if (avail == ~0ull) { remainingSeconds_ = -1; return; }
    const double rate = bytesPerSecond();
    const double left = avail > reserveBytes ? static_cast<double>(avail - reserveBytes) : 0.0;
    remainingSeconds_ = rate > 0 ? left / rate : -1;
    if (avail <= reserveBytes) diskFull_ = true;
}

std::optional<RecordMarker> Recorder::addMarker(const std::string& label) {
    if (!running_) return std::nullopt;
    std::lock_guard lock(mutex_);
    if (tracks_.empty() || !buffers_) return std::nullopt;
    // Position = schon geschriebene Frames + was noch im Ring wartet
    const std::uint64_t pending = buffers_->rings.empty() ? 0 : buffers_->rings[0]->sizeApprox() / 2;
    const std::uint64_t frame = tracks_[0]->frames + pending;
    RecordMarker m;
    m.index = static_cast<int>(markers_.size()) + 1;
    m.seconds = sampleRate_ > 0 ? static_cast<double>(frame) / sampleRate_ : 0;
    m.label = cleanLabel(label.empty() ? "Marker " + std::to_string(m.index) : label);
    markers_.push_back(m);
    if (format_ != RecordFormat::Flac) {
        const std::uint64_t frameBytes = 2ull * (format_ == RecordFormat::Wav16 ? 2 : format_ == RecordFormat::Wav32f ? 4 : 3);
        for (auto& t : tracks_) {
            // Position relativ zum Anfang des aktuellen Dateiteils
            const std::uint64_t partFrames = t->partBytes / frameBytes;
            const std::uint64_t partStart = t->frames - std::min(partFrames, t->frames);
            if (frame >= partStart) t->wav.addCue(frame - partStart, m.label);
        }
    }
    writeMarkerFiles();
    return m;
}

std::vector<RecordMarker> Recorder::markers() const {
    std::lock_guard lock(mutex_);
    return markers_;
}

void Recorder::writeMarkerFiles() {
    std::string txt, csv = "Nr;Zeit;Sekunden;Name\n";
    for (const auto& m : markers_) {
        char b[64];
        std::snprintf(b, sizeof b, "%.6f\t%.6f\t", m.seconds, m.seconds);
        txt += b + m.label + "\n";
        std::snprintf(b, sizeof b, "%.3f", m.seconds);
        csv += std::to_string(m.index) + ";" + clockText(m.seconds) + ";" + b + ";" + m.label + "\n";
    }
    if (!writeFileAtomic(dir_ / "Marker.txt", txt) || !writeFileAtomic(dir_ / "Marker.csv", csv)) writeError_ = true;
}

void Recorder::checkpoint(bool durable) {
    for (auto& t : tracks_) {
        const bool ok = format_ == RecordFormat::Flac ? t->flac.checkpoint(durable) : t->wav.checkpoint(durable);
        if (!ok) writeError_ = true;
    }
    writeMarker();
}

void Recorder::writeMarker() {
    std::string m = "GAS-Aufnahme\nformat=" + std::string(recordFormatName(format_)) + "\nrate=" + std::to_string(sampleRate_) + "\n";
    for (auto& t : tracks_) {
        for (std::size_t i = 0; i < t->parts.size(); ++i) {
            const auto& p = t->parts[i];
            const bool current = i + 1 == t->parts.size();
            const std::uint64_t bytes = p.flac ? (current ? t->flac.safeBytes() : 0) : 0;
            const std::uint64_t frames = p.flac ? (current ? t->flac.safeFrames() : 0) : 0;
            m += std::string("part=") + (p.flac ? "flac" : "wav") + "|" + std::to_string(bytes) + "|" + std::to_string(frames) + "|" +
                 utf8(p.path.filename()) + "\n";
        }
    }
    writeFileAtomic(dir_ / kMarkerName, m);
}

void Recorder::drain(bool all) {
    std::lock_guard lock(mutex_);
    if (!buffers_) return;
    const std::uint64_t frameBytes = format_ == RecordFormat::Flac ? 0 : 2ull * (format_ == RecordFormat::Wav16 ? 2 : format_ == RecordFormat::Wav32f ? 4 : 3);
    for (std::size_t i = 0; i < tracks_.size(); ++i) {
        auto& ring = *buffers_->rings[i];
        auto& t = *tracks_[i];
        for (;;) {
            // nur ganze Frames lesen
            std::size_t avail = ring.sizeApprox() & ~std::size_t{1};
            if (avail == 0) break;
            const std::size_t n = ring.popBulk(std::span<float>(scratch_.data(), std::min(avail, scratch_.size())));
            if (n == 0) break;
            if (frameBytes && t.partBytes + n / 2 * frameBytes > splitBytes) {
                if (!t.wav.close()) writeError_ = true;
                if (!openPart(t)) { writeError_ = true; break; }
                writeMarker();
            }
            const bool ok = format_ == RecordFormat::Flac ? t.flac.write(std::span<const float>(scratch_.data(), n))
                                                          : t.wav.write(std::span<const float>(scratch_.data(), n));
            if (!ok) writeError_ = true;
            t.partBytes += n / 2 * frameBytes;
            t.frames += n / 2;
            if (!all) break;  // gleichmäßig über die Spuren verteilen
        }
    }
}

double Recorder::seconds() const noexcept {
    std::lock_guard lock(mutex_);
    std::uint64_t f = 0;
    for (const auto& t : tracks_) f = std::max(f, t->frames);
    return sampleRate_ > 0 ? static_cast<double>(f) / sampleRate_ : 0;
}

std::vector<std::filesystem::path> Recorder::files() const {
    std::lock_guard lock(mutex_);
    std::vector<std::filesystem::path> out;
    for (const auto& t : tracks_)
        for (const auto& p : t->parts) out.push_back(p.path);
    return out;
}

RecordResult Recorder::stop() {
    RecordResult r;
    if (!running_) return r;
    engine_.stopCapture();  // ab hier schreibt der Audio-Thread nicht mehr
    running_ = false;
    if (thread_.joinable()) thread_.join();
    drain(true);
    std::lock_guard lock(mutex_);
    std::uint64_t f = 0;
    std::vector<std::filesystem::path> wavs;
    for (auto& t : tracks_) {
        const bool ok = format_ == RecordFormat::Flac ? t->flac.close() : t->wav.close();
        if (!ok) writeError_ = true;
        f = std::max(f, t->frames);
        for (auto& p : t->parts) {
            if (isLossy(format_)) {
                wavs.push_back(p.path);
                auto out = p.path;
                out.replace_extension(recordFormatExtension(format_));
                r.files.push_back(out);
            } else {
                r.files.push_back(p.path);
            }
        }
    }
    r.directory = dir_;
    r.seconds = sampleRate_ > 0 ? static_cast<double>(f) / sampleRate_ : 0;
    r.droppedSamples = buffers_ ? buffers_->droppedSamples.load() : 0;
    r.writeError = writeError_;
    r.markers = markers_.size();
    buffers_.reset();
    tracks_.clear();
    std::error_code ec;
    if (isLossy(format_) && !wavs.empty()) {
        r.converting = true;
        startConversion(std::move(wavs));  // Merker bleibt, bis die Umwandlung fertig ist
    } else {
        std::filesystem::remove(dir_ / kMarkerName, ec);
        if (!stateFile.empty() && readFile(stateFile) == utf8(dir_)) std::filesystem::remove(stateFile, ec);
    }
    return r;
}

void Recorder::startConversion(std::vector<std::filesystem::path> wavs) {
    if (convertThread_.joinable()) convertThread_.join();  // vorherige Umwandlung abwarten
    converting_ = static_cast<int>(wavs.size());
    const auto codec = format_ == RecordFormat::Mp3 ? LossyCodec::Mp3 : LossyCodec::Aac;
    const auto ext = std::string(recordFormatExtension(format_));
    const auto dir = dir_;
    const auto state = stateFile;
    convertThread_ = std::thread([this, wavs = std::move(wavs), codec, ext, dir, state] {
        bool allOk = true;
        for (const auto& w : wavs) {
            auto out = w;
            out.replace_extension(ext);
            std::string err;
            std::error_code ec;
            if (encodeLossy(w, out, codec, err)) std::filesystem::remove(w, ec);  // WAV erst nach Erfolg weg
            else allOk = false;                                                   // sonst bleibt die WAV
            --converting_;
        }
        std::error_code ec;
        if (allOk) std::filesystem::remove(dir / kMarkerName, ec);
        if (!state.empty() && readFile(state) == utf8(dir)) std::filesystem::remove(state, ec);
    });
}

std::optional<RecoveryReport> Recorder::recover(const std::filesystem::path& stateFile) {
    std::error_code ec;
    if (stateFile.empty() || !std::filesystem::exists(stateFile, ec)) return std::nullopt;
    RecoveryReport rep;
    rep.directory = u8path(readFile(stateFile));
    const auto marker = rep.directory / kMarkerName;
    if (!std::filesystem::exists(marker, ec)) {
        std::filesystem::remove(stateFile, ec);
        return std::nullopt;
    }
    std::istringstream in(readFile(marker));
    std::string line;
    RecordFormat format = RecordFormat::Wav32f;
    std::uint32_t rate = 48000;
    std::uint64_t maxFrames = 0;
    std::vector<std::filesystem::path> wavs;
    while (std::getline(in, line)) {
        if (line.rfind("format=", 0) == 0) format = parseRecordFormat(line.substr(7)).value_or(RecordFormat::Wav32f);
        else if (line.rfind("rate=", 0) == 0) rate = static_cast<std::uint32_t>(std::stoul(line.substr(5)));
        else if (line.rfind("part=", 0) == 0) {
            std::istringstream ps(line.substr(5));
            std::string kind, bytes, frames, name;
            std::getline(ps, kind, '|');
            std::getline(ps, bytes, '|');
            std::getline(ps, frames, '|');
            std::getline(ps, name);
            const auto path = rep.directory / u8path(name);
            if (!std::filesystem::exists(path, ec)) continue;  // z. B. schon umgewandelt
            if (kind == "flac") {
                const std::uint64_t b = std::stoull(bytes), f = std::stoull(frames);
                if (b > 0 && FlacWriter::repair(path, b, f)) { rep.files.push_back(path); maxFrames = std::max(maxFrames, f); }
                else rep.error = "FLAC-Datei nicht zu retten: " + name;
            } else {
                const auto f = engine::WavWriter::repair(path);
                if (f < 0) { rep.error = "WAV-Datei nicht zu retten: " + name; continue; }
                maxFrames = std::max<std::uint64_t>(maxFrames, static_cast<std::uint64_t>(f));
                if (isLossy(format)) wavs.push_back(path);
                else rep.files.push_back(path);
            }
        }
    }
    // MP3/AAC: jetzt umwandeln; klappt das nicht, bleibt die gerettete WAV
    for (const auto& w : wavs) {
        auto out = w;
        out.replace_extension(recordFormatExtension(format));
        std::string err;
        if (encodeLossy(w, out, format == RecordFormat::Mp3 ? LossyCodec::Mp3 : LossyCodec::Aac, err)) {
            std::filesystem::remove(w, ec);
            rep.files.push_back(out);
        } else {
            rep.files.push_back(w);
            if (rep.error.empty()) rep.error = "Umwandlung fehlgeschlagen (" + err + "), WAV bleibt erhalten";
        }
    }
    rep.seconds = rate > 0 ? static_cast<double>(maxFrames) / rate : 0;
    std::filesystem::remove(marker, ec);
    std::filesystem::remove(stateFile, ec);
    return rep;
}

}  // namespace gdl::ipc
