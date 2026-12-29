#pragma once
#include <atomic>

namespace gdltest {
extern std::atomic<bool> g_countAllocations;
extern std::atomic<long> g_allocationCount;

struct AllocationScope {
    AllocationScope() {
        g_allocationCount = 0;
        g_countAllocations = true;
    }
    ~AllocationScope() { g_countAllocations = false; }
    long count() const { return g_allocationCount.load(); }
};
}  // namespace gdltest
