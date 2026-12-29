#include "alloc_guard.hpp"
#include "test_harness.hpp"

#include <cstdlib>
#include <new>

// Globale Allokationszählung, um "keine Heap-Allokation im Audio-Callback" zu beweisen.
namespace gdltest {
std::atomic<bool> g_countAllocations{false};
std::atomic<long> g_allocationCount{0};
}  // namespace gdltest

void* operator new(std::size_t size) {
    if (gdltest::g_countAllocations.load(std::memory_order_relaxed)) gdltest::g_allocationCount.fetch_add(1);
    if (void* p = std::malloc(size ? size : 1)) return p;
    throw std::bad_alloc();
}
void* operator new[](std::size_t size) { return operator new(size); }
void operator delete(void* p) noexcept { std::free(p); }
void operator delete[](void* p) noexcept { std::free(p); }
void operator delete(void* p, std::size_t) noexcept { std::free(p); }
void operator delete[](void* p, std::size_t) noexcept { std::free(p); }

int main() {
    int run = 0;
    for (const auto& c : gdltest::registry()) {
        const int before = gdltest::failures();
        c.fn();
        ++run;
        std::printf("[%s] %s\n", gdltest::failures() == before ? " OK " : "FAIL", c.name);
    }
    std::printf("\n%d Tests ausgeführt, %d Fehlschläge\n", run, gdltest::failures());
    return gdltest::failures() == 0 ? 0 : 1;
}
