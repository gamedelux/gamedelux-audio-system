#include "test_harness.hpp"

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
