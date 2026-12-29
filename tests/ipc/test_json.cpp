#include "gdl/ipc/json.hpp"
#include "test_harness.hpp"

#include <random>
#include <string>

using namespace gdl::ipc;

TEST_CASE("JSON: Grundtypen, Verschachtelung, Roundtrip") {
    auto r = parseJson(R"({"a":1,"b":[true,false,null],"c":{"d":"x"},"e":-1.5e3,"f":0})");
    CHECK(r.value.has_value());
    const Json& j = *r.value;
    CHECK(j.getNumber("a") == 1.0);
    CHECK(j.find("b")->asArray().size() == 3);
    CHECK(j.find("c")->getString("d") == "x");
    CHECK(j.getNumber("e") == -1500.0);
    auto again = parseJson(j.dump());
    CHECK(again.value.has_value() && again.value->dump() == j.dump());
}

TEST_CASE("JSON: Strings mit Escapes, Unicode und Surrogaten") {
    auto r = parseJson(R"(["\"\\\/\b\f\n\r\t", "\u00e4\u00f6\u00fc", "\ud83c\udfa7", "Kopfhörer"])");
    CHECK(r.value.has_value());
    const auto& a = r.value->asArray();
    CHECK(a[0].asString() == "\"\\/\b\f\n\r\t");
    CHECK(a[1].asString() == "äöü");
    CHECK(a[2].asString() == "\xF0\x9F\x8E\xA7");  // 🎧
    CHECK(a[3].asString() == "Kopfhörer");
    CHECK(Json(std::string("a\"b\n\x01")).dump() == R"("a\"b\n\u0001")");
}

TEST_CASE("JSON: Zahlen locale-unabhängig, NaN/Inf als null") {
    CHECK(Json(0.5).dump() == "0.5");
    CHECK(Json(-6.0).dump() == "-6");
    CHECK(Json(1e-7).dump().find(',') == std::string::npos);
    CHECK(Json(std::numeric_limits<double>::infinity()).dump() == "null");
    CHECK(Json(std::nan("")).dump() == "null");
}

TEST_CASE("JSON: ungültige Eingaben werden sauber abgelehnt") {
    const char* bad[] = {"", "{", "[1,]", "{\"a\":}", "01", "1.", "-", "tru", "\"abc", "\"\\x\"", "\"\\ud800\"",
                         "{\"a\" 1}", "[1 2]", "1e999", "{} x", "\"\x01\"", "{\"a\":1,}", "nul"};
    for (const char* b : bad) {
        auto r = parseJson(b);
        CHECK(!r.value.has_value());
        CHECK(!r.error.empty());
    }
}

TEST_CASE("JSON: Grenzen für Tiefe und Größe") {
    std::string deep(100, '[');
    deep += std::string(100, ']');
    CHECK(!parseJson(deep).value.has_value());
    std::string ok(60, '[');
    ok += std::string(60, ']');
    CHECK(parseJson(ok).value.has_value());
    ParseLimits small;
    small.maxBytes = 10;
    CHECK(!parseJson("[1,2,3,4,5,6,7]", small).value.has_value());
}

TEST_CASE("JSON: Zufallseingaben (Fuzz) stürzen nie ab") {
    std::mt19937 rng(12345);
    const std::string alphabet = "{}[]\",:0123456789-+.eEtrufalsn \\u\x01\xff";
    int parsed = 0;
    for (int i = 0; i < 20000; ++i) {
        std::string s;
        const int len = static_cast<int>(rng() % 40);
        for (int k = 0; k < len; ++k) s.push_back(alphabet[rng() % alphabet.size()]);
        auto r = parseJson(s);
        if (r.value) {
            ++parsed;
            CHECK(parseJson(r.value->dump()).value.has_value());
        }
    }
    CHECK(parsed >= 0);
}
