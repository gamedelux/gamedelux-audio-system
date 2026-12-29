#pragma once
// Minimaler, strikter JSON-Parser/-Serializer für das IPC-Protokoll (RFC 8259).
// Grenzen gegen bösartige Eingaben: Verschachtelungstiefe und Eingabegröße.

#include <cstdint>
#include <map>
#include <memory>
#include <optional>
#include <string>
#include <string_view>
#include <variant>
#include <vector>

namespace gdl::ipc {

class Json {
public:
    using Array = std::vector<Json>;
    using Object = std::vector<std::pair<std::string, Json>>;  // Reihenfolge bleibt erhalten

    Json() = default;  // null
    Json(std::nullptr_t) {}
    Json(bool b) : v_(b) {}
    Json(double d) : v_(d) {}
    Json(int i) : v_(static_cast<double>(i)) {}
    Json(std::int64_t i) : v_(static_cast<double>(i)) {}
    Json(std::uint64_t i) : v_(static_cast<double>(i)) {}
    Json(const char* s) : v_(std::string(s)) {}
    Json(std::string s) : v_(std::move(s)) {}
    Json(Array a) : v_(std::make_shared<Array>(std::move(a))) {}
    Json(Object o) : v_(std::make_shared<Object>(std::move(o))) {}

    bool isNull() const noexcept { return std::holds_alternative<std::monostate>(v_); }
    bool isBool() const noexcept { return std::holds_alternative<bool>(v_); }
    bool isNumber() const noexcept { return std::holds_alternative<double>(v_); }
    bool isString() const noexcept { return std::holds_alternative<std::string>(v_); }
    bool isArray() const noexcept { return std::holds_alternative<std::shared_ptr<Array>>(v_); }
    bool isObject() const noexcept { return std::holds_alternative<std::shared_ptr<Object>>(v_); }

    bool asBool() const { return std::get<bool>(v_); }
    double asNumber() const { return std::get<double>(v_); }
    const std::string& asString() const { return std::get<std::string>(v_); }
    const Array& asArray() const { return *std::get<std::shared_ptr<Array>>(v_); }
    const Object& asObject() const { return *std::get<std::shared_ptr<Object>>(v_); }
    Array& asArray() { return *std::get<std::shared_ptr<Array>>(v_); }
    Object& asObject() { return *std::get<std::shared_ptr<Object>>(v_); }

    // Objektzugriff; nullptr wenn kein Objekt oder Schlüssel fehlt.
    const Json* find(std::string_view key) const;

    // Typsichere Abfragen mit Rückgabe std::nullopt bei falschem Typ/fehlendem Schlüssel.
    std::optional<std::string> getString(std::string_view key) const;
    std::optional<double> getNumber(std::string_view key) const;
    std::optional<bool> getBool(std::string_view key) const;

    std::string dump() const;

private:
    std::variant<std::monostate, bool, double, std::string, std::shared_ptr<Array>, std::shared_ptr<Object>> v_;
};

struct ParseLimits {
    std::size_t maxBytes = 1u << 20;  // 1 MiB je Nachricht
    int maxDepth = 64;
};

struct ParseResult {
    std::optional<Json> value;
    std::string error;  // leer bei Erfolg
    std::size_t offset = 0;
};

ParseResult parseJson(std::string_view text, const ParseLimits& limits = {});

}  // namespace gdl::ipc
