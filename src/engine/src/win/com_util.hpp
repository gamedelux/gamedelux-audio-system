#pragma once
// Schlanker COM-Smartpointer, unabhängig von WRL/ATL (baut mit MSVC und MinGW-w64).

#include <windows.h>
#include <unknwn.h>

#include <string>
#include <utility>

namespace gdl::engine::win {

template <typename T>
class ComPtr {
public:
    ComPtr() = default;
    ~ComPtr() { reset(); }
    ComPtr(const ComPtr& o) : p_(o.p_) {
        if (p_) p_->AddRef();
    }
    ComPtr(ComPtr&& o) noexcept : p_(std::exchange(o.p_, nullptr)) {}
    ComPtr& operator=(ComPtr o) noexcept {
        std::swap(p_, o.p_);
        return *this;
    }
    void reset() {
        if (p_) {
            p_->Release();
            p_ = nullptr;
        }
    }
    T* get() const noexcept { return p_; }
    T* operator->() const noexcept { return p_; }
    T** put() {
        reset();
        return &p_;
    }
    void** putVoid() { return reinterpret_cast<void**>(put()); }
    explicit operator bool() const noexcept { return p_ != nullptr; }

private:
    T* p_ = nullptr;
};

// RAII für CoTaskMem-Speicher (z. B. Geräte-IDs, WAVEFORMATEX).
template <typename T>
class CoMem {
public:
    CoMem() = default;
    ~CoMem() { CoTaskMemFree(p_); }
    CoMem(const CoMem&) = delete;
    CoMem& operator=(const CoMem&) = delete;
    T** put() {
        CoTaskMemFree(p_);
        p_ = nullptr;
        return &p_;
    }
    T* get() const noexcept { return p_; }
    T* operator->() const noexcept { return p_; }

private:
    T* p_ = nullptr;
};

class HandleGuard {
public:
    explicit HandleGuard(HANDLE h = nullptr) : h_(h) {}
    ~HandleGuard() {
        if (h_) CloseHandle(h_);
    }
    HandleGuard(const HandleGuard&) = delete;
    HandleGuard& operator=(const HandleGuard&) = delete;
    HANDLE get() const noexcept { return h_; }
    void reset(HANDLE h) {
        if (h_) CloseHandle(h_);
        h_ = h;
    }

private:
    HANDLE h_;
};

}  // namespace gdl::engine::win
