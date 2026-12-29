#pragma once
// Minimaler, abhängigkeitsfreier Test-Runner (offline baubar, keine FetchContent-Downloads).

#include <cmath>
#include <cstdio>
#include <functional>
#include <string>
#include <vector>

namespace gdltest {

struct Case {
    const char* name;
    std::function<void()> fn;
};

inline std::vector<Case>& registry() {
    static std::vector<Case> r;
    return r;
}

inline int& failures() {
    static int f = 0;
    return f;
}

struct Registrar {
    Registrar(const char* name, std::function<void()> fn) { registry().push_back({name, std::move(fn)}); }
};

inline void fail(const char* file, int line, const std::string& what) {
    std::printf("    FEHLER %s:%d: %s\n", file, line, what.c_str());
    ++failures();
}

}  // namespace gdltest

#define GDL_CAT2(a, b) a##b
#define GDL_CAT(a, b) GDL_CAT2(a, b)
#define TEST_CASE(name)                                                                   \
    static void GDL_CAT(test_fn_, __LINE__)();                                            \
    static ::gdltest::Registrar GDL_CAT(test_reg_, __LINE__)(name, GDL_CAT(test_fn_, __LINE__)); \
    static void GDL_CAT(test_fn_, __LINE__)()

#define CHECK(cond)                                                       \
    do {                                                                  \
        if (!(cond)) ::gdltest::fail(__FILE__, __LINE__, "CHECK(" #cond ")"); \
    } while (0)

#define CHECK_NEAR(a, b, eps)                                                                        \
    do {                                                                                             \
        const double gdl_a = static_cast<double>(a), gdl_b = static_cast<double>(b);                 \
        if (!(std::fabs(gdl_a - gdl_b) <= (eps)))                                                    \
            ::gdltest::fail(__FILE__, __LINE__,                                                      \
                            std::string(#a " = ") + std::to_string(gdl_a) + ", erwartet " + std::to_string(gdl_b)); \
    } while (0)
