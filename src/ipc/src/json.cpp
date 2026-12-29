#include "gdl/ipc/json.hpp"

#include <charconv>
#include <cmath>
#include <cstdio>

namespace gdl::ipc {

const Json* Json::find(std::string_view key) const {
    if (!isObject()) return nullptr;
    for (const auto& [k, v] : asObject()) {
        if (k == key) return &v;
    }
    return nullptr;
}

std::optional<std::string> Json::getString(std::string_view key) const {
    const Json* j = find(key);
    if (!j || !j->isString()) return std::nullopt;
    return j->asString();
}

std::optional<double> Json::getNumber(std::string_view key) const {
    const Json* j = find(key);
    if (!j || !j->isNumber()) return std::nullopt;
    return j->asNumber();
}

std::optional<bool> Json::getBool(std::string_view key) const {
    const Json* j = find(key);
    if (!j || !j->isBool()) return std::nullopt;
    return j->asBool();
}

namespace {

void dumpString(const std::string& s, std::string& out) {
    out.push_back('"');
    for (unsigned char c : s) {
        switch (c) {
            case '"': out += "\\\""; break;
            case '\\': out += "\\\\"; break;
            case '\n': out += "\\n"; break;
            case '\r': out += "\\r"; break;
            case '\t': out += "\\t"; break;
            case '\b': out += "\\b"; break;
            case '\f': out += "\\f"; break;
            default:
                if (c < 0x20) {
                    char buf[8];
                    std::snprintf(buf, sizeof buf, "\\u%04x", c);
                    out += buf;
                } else {
                    out.push_back(static_cast<char>(c));
                }
        }
    }
    out.push_back('"');
}

void dumpValue(const Json& j, std::string& out) {
    if (j.isNull()) {
        out += "null";
    } else if (j.isBool()) {
        out += j.asBool() ? "true" : "false";
    } else if (j.isNumber()) {
        const double d = j.asNumber();
        if (!std::isfinite(d)) {
            out += "null";  // JSON kennt kein NaN/Inf; -inf dB wird als null übertragen
        } else {
            // Locale-unabhängig (kein Dezimalkomma auf deutschen Systemen).
            char buf[64];
            auto res = std::to_chars(buf, buf + sizeof buf, d);
            out.append(buf, res.ptr);
        }
    } else if (j.isString()) {
        dumpString(j.asString(), out);
    } else if (j.isArray()) {
        out.push_back('[');
        bool first = true;
        for (const auto& e : j.asArray()) {
            if (!first) out.push_back(',');
            first = false;
            dumpValue(e, out);
        }
        out.push_back(']');
    } else {
        out.push_back('{');
        bool first = true;
        for (const auto& [k, v] : j.asObject()) {
            if (!first) out.push_back(',');
            first = false;
            dumpString(k, out);
            out.push_back(':');
            dumpValue(v, out);
        }
        out.push_back('}');
    }
}

class Parser {
public:
    Parser(std::string_view t, const ParseLimits& l) : s_(t), limits_(l) {}

    ParseResult run() {
        ParseResult r;
        if (s_.size() > limits_.maxBytes) {
            r.error = "Nachricht zu groß";
            return r;
        }
        skipWs();
        Json v;
        if (!value(v, 0)) {
            r.error = error_.empty() ? "Ungültiges JSON" : error_;
            r.offset = pos_;
            return r;
        }
        skipWs();
        if (pos_ != s_.size()) {
            r.error = "Zusätzliche Zeichen nach JSON-Wert";
            r.offset = pos_;
            return r;
        }
        r.value = std::move(v);
        return r;
    }

private:
    bool fail(const char* msg) {
        if (error_.empty()) error_ = msg;
        return false;
    }
    void skipWs() {
        while (pos_ < s_.size() && (s_[pos_] == ' ' || s_[pos_] == '\t' || s_[pos_] == '\n' || s_[pos_] == '\r')) ++pos_;
    }
    bool literal(std::string_view lit) {
        if (s_.substr(pos_, lit.size()) != lit) return fail("Unbekanntes Literal");
        pos_ += lit.size();
        return true;
    }

    bool value(Json& out, int depth) {
        if (depth > limits_.maxDepth) return fail("Verschachtelung zu tief");
        if (pos_ >= s_.size()) return fail("Unerwartetes Ende");
        const char c = s_[pos_];
        if (c == '{') return object(out, depth);
        if (c == '[') return array(out, depth);
        if (c == '"') {
            std::string str;
            if (!string(str)) return false;
            out = Json(std::move(str));
            return true;
        }
        if (c == 't') {
            if (!literal("true")) return false;
            out = Json(true);
            return true;
        }
        if (c == 'f') {
            if (!literal("false")) return false;
            out = Json(false);
            return true;
        }
        if (c == 'n') {
            if (!literal("null")) return false;
            out = Json();
            return true;
        }
        return number(out);
    }

    bool object(Json& out, int depth) {
        ++pos_;
        Json::Object obj;
        skipWs();
        if (pos_ < s_.size() && s_[pos_] == '}') {
            ++pos_;
            out = Json(std::move(obj));
            return true;
        }
        while (true) {
            skipWs();
            if (pos_ >= s_.size() || s_[pos_] != '"') return fail("Objektschlüssel erwartet");
            std::string key;
            if (!string(key)) return false;
            skipWs();
            if (pos_ >= s_.size() || s_[pos_] != ':') return fail("':' erwartet");
            ++pos_;
            skipWs();
            Json v;
            if (!value(v, depth + 1)) return false;
            obj.emplace_back(std::move(key), std::move(v));
            skipWs();
            if (pos_ >= s_.size()) return fail("Unerwartetes Ende im Objekt");
            if (s_[pos_] == ',') {
                ++pos_;
                continue;
            }
            if (s_[pos_] == '}') {
                ++pos_;
                out = Json(std::move(obj));
                return true;
            }
            return fail("',' oder '}' erwartet");
        }
    }

    bool array(Json& out, int depth) {
        ++pos_;
        Json::Array arr;
        skipWs();
        if (pos_ < s_.size() && s_[pos_] == ']') {
            ++pos_;
            out = Json(std::move(arr));
            return true;
        }
        while (true) {
            skipWs();
            Json v;
            if (!value(v, depth + 1)) return false;
            arr.push_back(std::move(v));
            skipWs();
            if (pos_ >= s_.size()) return fail("Unerwartetes Ende im Array");
            if (s_[pos_] == ',') {
                ++pos_;
                continue;
            }
            if (s_[pos_] == ']') {
                ++pos_;
                out = Json(std::move(arr));
                return true;
            }
            return fail("',' oder ']' erwartet");
        }
    }

    static int hex(char c) {
        if (c >= '0' && c <= '9') return c - '0';
        if (c >= 'a' && c <= 'f') return c - 'a' + 10;
        if (c >= 'A' && c <= 'F') return c - 'A' + 10;
        return -1;
    }

    bool hex4(unsigned& v) {
        if (pos_ + 4 > s_.size()) return fail("Unvollständige \\u-Sequenz");
        v = 0;
        for (int i = 0; i < 4; ++i) {
            const int h = hex(s_[pos_++]);
            if (h < 0) return fail("Ungültige \\u-Sequenz");
            v = (v << 4) | static_cast<unsigned>(h);
        }
        return true;
    }

    static void appendUtf8(std::string& out, unsigned cp) {
        if (cp < 0x80) {
            out.push_back(static_cast<char>(cp));
        } else if (cp < 0x800) {
            out.push_back(static_cast<char>(0xC0 | (cp >> 6)));
            out.push_back(static_cast<char>(0x80 | (cp & 0x3F)));
        } else if (cp < 0x10000) {
            out.push_back(static_cast<char>(0xE0 | (cp >> 12)));
            out.push_back(static_cast<char>(0x80 | ((cp >> 6) & 0x3F)));
            out.push_back(static_cast<char>(0x80 | (cp & 0x3F)));
        } else {
            out.push_back(static_cast<char>(0xF0 | (cp >> 18)));
            out.push_back(static_cast<char>(0x80 | ((cp >> 12) & 0x3F)));
            out.push_back(static_cast<char>(0x80 | ((cp >> 6) & 0x3F)));
            out.push_back(static_cast<char>(0x80 | (cp & 0x3F)));
        }
    }

    bool string(std::string& out) {
        ++pos_;  // '"'
        while (pos_ < s_.size()) {
            const auto c = static_cast<unsigned char>(s_[pos_++]);
            if (c == '"') return true;
            if (c < 0x20) return fail("Steuerzeichen im String");
            if (c != '\\') {
                out.push_back(static_cast<char>(c));
                continue;
            }
            if (pos_ >= s_.size()) return fail("Unvollständige Escape-Sequenz");
            const char e = s_[pos_++];
            switch (e) {
                case '"': out.push_back('"'); break;
                case '\\': out.push_back('\\'); break;
                case '/': out.push_back('/'); break;
                case 'b': out.push_back('\b'); break;
                case 'f': out.push_back('\f'); break;
                case 'n': out.push_back('\n'); break;
                case 'r': out.push_back('\r'); break;
                case 't': out.push_back('\t'); break;
                case 'u': {
                    unsigned cp = 0;
                    if (!hex4(cp)) return false;
                    if (cp >= 0xD800 && cp <= 0xDBFF) {
                        if (pos_ + 2 > s_.size() || s_[pos_] != '\\' || s_[pos_ + 1] != 'u') return fail("Fehlendes Low-Surrogate");
                        pos_ += 2;
                        unsigned lo = 0;
                        if (!hex4(lo)) return false;
                        if (lo < 0xDC00 || lo > 0xDFFF) return fail("Ungültiges Low-Surrogate");
                        cp = 0x10000 + ((cp - 0xD800) << 10) + (lo - 0xDC00);
                    } else if (cp >= 0xDC00 && cp <= 0xDFFF) {
                        return fail("Einzelnes Low-Surrogate");
                    }
                    appendUtf8(out, cp);
                    break;
                }
                default: return fail("Unbekannte Escape-Sequenz");
            }
        }
        return fail("String nicht geschlossen");
    }

    bool number(Json& out) {
        const std::size_t start = pos_;
        if (pos_ < s_.size() && s_[pos_] == '-') ++pos_;
        if (pos_ >= s_.size()) return fail("Zahl erwartet");
        if (s_[pos_] == '0') {
            ++pos_;
        } else if (s_[pos_] >= '1' && s_[pos_] <= '9') {
            while (pos_ < s_.size() && s_[pos_] >= '0' && s_[pos_] <= '9') ++pos_;
        } else {
            return fail("Ungültiger Wert");
        }
        if (pos_ < s_.size() && s_[pos_] == '.') {
            ++pos_;
            if (pos_ >= s_.size() || s_[pos_] < '0' || s_[pos_] > '9') return fail("Ziffer nach '.' erwartet");
            while (pos_ < s_.size() && s_[pos_] >= '0' && s_[pos_] <= '9') ++pos_;
        }
        if (pos_ < s_.size() && (s_[pos_] == 'e' || s_[pos_] == 'E')) {
            ++pos_;
            if (pos_ < s_.size() && (s_[pos_] == '+' || s_[pos_] == '-')) ++pos_;
            if (pos_ >= s_.size() || s_[pos_] < '0' || s_[pos_] > '9') return fail("Exponent erwartet");
            while (pos_ < s_.size() && s_[pos_] >= '0' && s_[pos_] <= '9') ++pos_;
        }
        double d = 0;
        const char* first = s_.data() + start;
        const char* last = s_.data() + pos_;
        auto res = std::from_chars(first, last, d);
        if (res.ec != std::errc() || res.ptr != last || !std::isfinite(d)) return fail("Zahl außerhalb des Bereichs");
        out = Json(d);
        return true;
    }

    std::string_view s_;
    const ParseLimits& limits_;
    std::size_t pos_ = 0;
    std::string error_;
};

}  // namespace

std::string Json::dump() const {
    std::string out;
    dumpValue(*this, out);
    return out;
}

ParseResult parseJson(std::string_view text, const ParseLimits& limits) { return Parser(text, limits).run(); }

}  // namespace gdl::ipc
