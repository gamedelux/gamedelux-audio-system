#include "gdl/ipc/flac_writer.hpp"

#include <algorithm>
#include <array>
#include <cmath>
#include <cstring>
#include <limits>

#ifdef _WIN32
#include <io.h>
#else
#include <unistd.h>
#endif

namespace gdl::ipc {

namespace {

std::FILE* openFile(const std::filesystem::path& path, const char* mode) {
#ifdef _WIN32
    std::wstring m(mode, mode + std::strlen(mode));
    return _wfopen(path.wstring().c_str(), m.c_str());
#else
    return std::fopen(path.string().c_str(), mode);
#endif
}

class BitWriter {
public:
    explicit BitWriter(std::vector<std::uint8_t>& out) : out_(out) {}
    void put(std::uint64_t v, unsigned bits) {
        for (unsigned i = bits; i-- > 0;) {
            acc_ = static_cast<std::uint8_t>((acc_ << 1) | ((v >> i) & 1u));
            if (++n_ == 8) { out_.push_back(acc_); acc_ = 0; n_ = 0; }
        }
    }
    void putSigned(std::int64_t v, unsigned bits) { put(static_cast<std::uint64_t>(v) & ((bits == 64) ? ~0ull : ((1ull << bits) - 1)), bits); }
    void unary(std::uint32_t q) {  // q Nullen, dann eine 1
        while (q >= 8 && n_ == 0) { out_.push_back(0); q -= 8; }
        for (; q > 0; --q) put(0, 1);
        put(1, 1);
    }
    void align() { if (n_) put(0, 8 - n_); }
private:
    std::vector<std::uint8_t>& out_;
    std::uint8_t acc_ = 0;
    unsigned n_ = 0;
};

std::uint8_t crc8(const std::uint8_t* d, std::size_t n) {
    std::uint8_t c = 0;
    for (std::size_t i = 0; i < n; ++i) {
        c ^= d[i];
        for (int b = 0; b < 8; ++b) c = static_cast<std::uint8_t>((c & 0x80) ? (c << 1) ^ 0x07 : (c << 1));
    }
    return c;
}
std::uint16_t crc16(const std::uint8_t* d, std::size_t n) {
    std::uint16_t c = 0;
    for (std::size_t i = 0; i < n; ++i) {
        c ^= static_cast<std::uint16_t>(d[i] << 8);
        for (int b = 0; b < 8; ++b) c = static_cast<std::uint16_t>((c & 0x8000) ? (c << 1) ^ 0x8005 : (c << 1));
    }
    return c;
}

inline std::uint64_t zigzag(std::int64_t v) { return v >= 0 ? static_cast<std::uint64_t>(v) << 1 : (static_cast<std::uint64_t>(-v) << 1) - 1; }

// Restsignal eines festen Prädiktors der Ordnung k (k ≤ 4)
void fixedResidual(const std::int64_t* x, std::size_t n, unsigned k, std::int64_t* r) {
    for (std::size_t i = k; i < n; ++i) {
        switch (k) {
            case 0: r[i] = x[i]; break;
            case 1: r[i] = x[i] - x[i - 1]; break;
            case 2: r[i] = x[i] - 2 * x[i - 1] + x[i - 2]; break;
            case 3: r[i] = x[i] - 3 * x[i - 1] + 3 * x[i - 2] - x[i - 3]; break;
            default: r[i] = x[i] - 4 * x[i - 1] + 6 * x[i - 2] - 4 * x[i - 3] + x[i - 4]; break;
        }
    }
}

struct RicePlan {
    unsigned order = 0;
    std::vector<unsigned> params;
    std::uint64_t bits = std::numeric_limits<std::uint64_t>::max();
};

// Bitbedarf eines Rice-Parameters für eine Partition
std::uint64_t riceBits(const std::int64_t* r, std::size_t from, std::size_t to, unsigned k) {
    std::uint64_t b = 0;
    for (std::size_t i = from; i < to; ++i) b += (zigzag(r[i]) >> k) + 1 + k;
    return b;
}

RicePlan planRice(const std::int64_t* r, std::size_t n, unsigned predOrder) {
    RicePlan best;
    for (unsigned p = 0; p <= 8; ++p) {
        const std::size_t parts = std::size_t{1} << p;
        if (n % parts != 0 || n / parts <= predOrder) break;
        RicePlan cur;
        cur.order = p;
        cur.bits = 0;
        const std::size_t len = n / parts;
        for (std::size_t q = 0; q < parts; ++q) {
            const std::size_t from = q == 0 ? predOrder : q * len, to = (q + 1) * len;
            std::uint64_t sum = 0;
            for (std::size_t i = from; i < to; ++i) sum += zigzag(r[i]);
            const std::size_t cnt = to - from;
            unsigned k = 0;
            if (cnt > 0) while (k < 30 && (static_cast<std::uint64_t>(cnt) << (k + 1)) < sum) ++k;
            std::uint64_t bk = riceBits(r, from, to, k);
            for (unsigned t : {k > 0 ? k - 1 : k, k + 1}) {
                if (t > 30) continue;
                const auto bt = riceBits(r, from, to, t);
                if (bt < bk) { bk = bt; k = t; }
            }
            cur.params.push_back(k);
            cur.bits += bk + 5;
        }
        cur.bits += 4;
        if (cur.bits < best.bits) best = std::move(cur);
    }
    return best;
}

// Ein Subframe in den Bitstrom; bps = Bittiefe dieses Kanals (Seitenkanal +1)
void writeSubframe(BitWriter& bw, const std::int64_t* x, std::size_t n, unsigned bps, std::vector<std::int64_t>& scratch) {
    bool constant = true;
    for (std::size_t i = 1; i < n && constant; ++i) constant = x[i] == x[0];
    if (constant) {
        bw.put(0, 1);
        bw.put(0b000000, 6);
        bw.put(0, 1);
        bw.putSigned(x[0], bps);
        return;
    }
    scratch.resize(n);
    unsigned bestK = 0;
    RicePlan bestPlan;
    std::uint64_t bestTotal = std::numeric_limits<std::uint64_t>::max();
    std::vector<std::int64_t> bestRes;
    for (unsigned k = 0; k <= std::min<unsigned>(4, static_cast<unsigned>(n - 1)); ++k) {
        fixedResidual(x, n, k, scratch.data());
        auto plan = planRice(scratch.data(), n, k);
        if (plan.bits == std::numeric_limits<std::uint64_t>::max()) continue;
        const std::uint64_t total = plan.bits + static_cast<std::uint64_t>(k) * bps;
        if (total < bestTotal) {
            bestTotal = total;
            bestK = k;
            bestPlan = std::move(plan);
            bestRes.assign(scratch.begin(), scratch.end());
        }
    }
    // Verbatim, falls kleiner
    if (bestRes.empty() || static_cast<std::uint64_t>(n) * bps <= bestTotal) {
        bw.put(0, 1);
        bw.put(0b000001, 6);
        bw.put(0, 1);
        for (std::size_t i = 0; i < n; ++i) bw.putSigned(x[i], bps);
        return;
    }
    bw.put(0, 1);
    bw.put(0b001000 | bestK, 6);  // FIXED, Ordnung k
    bw.put(0, 1);
    for (unsigned i = 0; i < bestK; ++i) bw.putSigned(x[i], bps);
    bw.put(0b01, 2);              // Rice2 (5-Bit-Parameter)
    bw.put(bestPlan.order, 4);
    const std::size_t parts = std::size_t{1} << bestPlan.order, len = n / parts;
    for (std::size_t q = 0; q < parts; ++q) {
        const unsigned k = bestPlan.params[q];
        bw.put(k, 5);
        const std::size_t from = q == 0 ? bestK : q * len, to = (q + 1) * len;
        for (std::size_t i = from; i < to; ++i) {
            const std::uint64_t u = zigzag(bestRes[i]);
            bw.unary(static_cast<std::uint32_t>(u >> k));
            if (k) bw.put(u & ((1ull << k) - 1), k);
        }
    }
}

void putUtf8(std::vector<std::uint8_t>& o, std::uint64_t v) {
    if (v < 0x80) { o.push_back(static_cast<std::uint8_t>(v)); return; }
    int bytes = 2;
    while (bytes < 7 && v >= (1ull << (5 * bytes + 1))) ++bytes;
    o.push_back(static_cast<std::uint8_t>((0xFF00u >> bytes) | (v >> (6 * (bytes - 1)))));
    for (int i = bytes - 2; i >= 0; --i) o.push_back(static_cast<std::uint8_t>(0x80 | ((v >> (6 * i)) & 0x3F)));
}

}  // namespace

FlacWriter::~FlacWriter() { close(); }

bool FlacWriter::open(const std::filesystem::path& path, std::uint32_t sampleRate, std::uint16_t channels, std::uint32_t bitsPerSample) {
    close();
    if (channels == 0 || channels > 8 || (bitsPerSample != 16 && bitsPerSample != 24)) return false;
    file_ = openFile(path, "wb");
    if (!file_) return false;
    sampleRate_ = sampleRate;
    channels_ = channels;
    bps_ = bitsPerSample;
    for (auto& p : pending_) p.clear();
    encodedFrames_ = frameNumber_ = 0;
    minFrame_ = 0xFFFFFF;
    maxFrame_ = 0;
    // "fLaC" + STREAMINFO (letzter Metadatenblock, 34 Byte)
    std::array<std::uint8_t, 42> h{};
    std::memcpy(&h[0], "fLaC", 4);
    h[4] = 0x80;  // last-metadata-block, Typ 0
    h[7] = 34;
    h[8] = kBlockSize >> 8; h[9] = kBlockSize & 0xFF;      // min block
    h[10] = kBlockSize >> 8; h[11] = kBlockSize & 0xFF;    // max block
    // min/max Framegröße 0 = unbekannt
    const std::uint64_t packed = (static_cast<std::uint64_t>(sampleRate) << 44) | (static_cast<std::uint64_t>(channels - 1) << 41) |
                                 (static_cast<std::uint64_t>(bitsPerSample - 1) << 36);  // + 36 Bit Gesamt-Samples (0)
    for (int i = 0; i < 8; ++i) h[18 + i] = static_cast<std::uint8_t>(packed >> (56 - 8 * i));
    // MD5 16 × 0 = nicht berechnet (erlaubt)
    if (std::fwrite(h.data(), 1, h.size(), file_) != h.size()) return false;
    fileBytes_ = safeBytes_ = h.size();
    safeFrames_ = 0;
    return true;
}

bool FlacWriter::write(std::span<const float> interleaved) {
    if (!file_ || interleaved.size() % channels_ != 0) return false;
    const double scale = bps_ == 24 ? 8388607.0 : 32767.0;
    const std::size_t frames = interleaved.size() / channels_;
    for (std::size_t f = 0; f < frames; ++f) {
        for (unsigned c = 0; c < channels_; ++c) {
            float x = interleaved[f * channels_ + c];
            if (!std::isfinite(x)) x = 0.0f;
            x = std::clamp(x, -1.0f, 1.0f);
            pending_[c].push_back(static_cast<std::int32_t>(std::lrint(static_cast<double>(x) * scale)));
        }
        if (pending_[0].size() == kBlockSize && !encodeBlock(kBlockSize)) return false;
    }
    return true;
}

bool FlacWriter::encodeBlock(std::size_t n) {
    out_.clear();
    BitWriter bw(out_);
    // Stereo-Dekorrelation wählen (nur bei 2 Kanälen)
    std::vector<std::int64_t> ch[8], scratch;
    for (unsigned c = 0; c < channels_; ++c) ch[c].assign(pending_[c].begin(), pending_[c].begin() + static_cast<std::ptrdiff_t>(n));
    unsigned assign = channels_ - 1u;  // unabhängig
    std::vector<std::int64_t> mid, side;
    if (channels_ == 2) {
        mid.resize(n);
        side.resize(n);
        for (std::size_t i = 0; i < n; ++i) {
            side[i] = ch[0][i] - ch[1][i];
            mid[i] = (ch[0][i] + ch[1][i]) >> 1;
        }
        // grobe Schätzung über die Summe der Beträge 2. Ordnung
        auto cost = [&](const std::vector<std::int64_t>& v) {
            std::uint64_t s = 0;
            for (std::size_t i = 2; i < n; ++i) s += static_cast<std::uint64_t>(std::llabs(v[i] - 2 * v[i - 1] + v[i - 2]));
            return s;
        };
        const auto l = cost(ch[0]), r = cost(ch[1]), m = cost(mid), s = cost(side);
        const std::uint64_t opts[4] = {l + r, l + s, r + s, m + s};
        const unsigned codes[4] = {1u, 8u, 9u, 10u};
        int best = 0;
        for (int i = 1; i < 4; ++i) if (opts[i] < opts[best]) best = i;
        assign = codes[best];
    }
    // Frame-Kopf
    bw.put(0b11111111111110, 14);
    bw.put(0, 1);
    bw.put(0, 1);  // feste Blockgröße
    unsigned bsCode = 0b0111;  // 16-Bit-Blockgröße-1 am Kopfende
    if (n == 4096) bsCode = 0b1100;
    bw.put(bsCode, 4);
    unsigned srCode = 0;
    switch (sampleRate_) {
        case 44100: srCode = 0b1001; break;
        case 48000: srCode = 0b1010; break;
        case 96000: srCode = 0b1011; break;
        case 88200: srCode = 0b0001; break;
        case 192000: srCode = 0b0011; break;
        default: srCode = 0; break;  // aus STREAMINFO
    }
    bw.put(srCode, 4);
    bw.put(assign, 4);
    bw.put(bps_ == 24 ? 0b110 : 0b100, 3);
    bw.put(0, 1);
    putUtf8(out_, frameNumber_);
    if (bsCode == 0b0111) { out_.push_back(static_cast<std::uint8_t>((n - 1) >> 8)); out_.push_back(static_cast<std::uint8_t>((n - 1) & 0xFF)); }
    out_.push_back(crc8(out_.data(), out_.size()));
    // Subframes
    auto sub = [&](const std::vector<std::int64_t>& v, unsigned bits) { writeSubframe(bw, v.data(), n, bits, scratch); };
    switch (assign) {
        case 8: sub(ch[0], bps_); sub(side, bps_ + 1); break;
        case 9: sub(side, bps_ + 1); sub(ch[1], bps_); break;
        case 10: sub(mid, bps_); sub(side, bps_ + 1); break;
        default: for (unsigned c = 0; c < channels_; ++c) sub(ch[c], bps_); break;
    }
    bw.align();
    const std::uint16_t crc = crc16(out_.data(), out_.size());
    out_.push_back(static_cast<std::uint8_t>(crc >> 8));
    out_.push_back(static_cast<std::uint8_t>(crc & 0xFF));
    if (std::fwrite(out_.data(), 1, out_.size(), file_) != out_.size()) return false;
    fileBytes_ += out_.size();
    minFrame_ = std::min<std::uint32_t>(minFrame_, static_cast<std::uint32_t>(out_.size()));
    maxFrame_ = std::max<std::uint32_t>(maxFrame_, static_cast<std::uint32_t>(out_.size()));
    for (unsigned c = 0; c < channels_; ++c) pending_[c].erase(pending_[c].begin(), pending_[c].begin() + static_cast<std::ptrdiff_t>(n));
    encodedFrames_ += n;
    ++frameNumber_;
    return true;
}

bool FlacWriter::writeTotal() {
    // Byte 18..25: Samplerate(20) Kanäle(3) Bits(5) Gesamt(36)
    const std::uint64_t packed = (static_cast<std::uint64_t>(sampleRate_) << 44) | (static_cast<std::uint64_t>(channels_ - 1) << 41) |
                                 (static_cast<std::uint64_t>(bps_ - 1) << 36) | (encodedFrames_ & 0xFFFFFFFFFull);
    std::uint8_t b[8];
    for (int i = 0; i < 8; ++i) b[i] = static_cast<std::uint8_t>(packed >> (56 - 8 * i));
    bool ok = std::fseek(file_, 18, SEEK_SET) == 0 && std::fwrite(b, 1, 8, file_) == 8;
    ok = ok && std::fseek(file_, 0, SEEK_END) == 0;
    return ok;
}

bool FlacWriter::checkpoint(bool durable) {
    if (!file_) return false;
    bool ok = writeTotal() && std::fflush(file_) == 0;
#ifdef _WIN32
    if (ok && durable) ok = _commit(_fileno(file_)) == 0;
#else
    if (ok && durable) ok = fsync(fileno(file_)) == 0;
#endif
    if (ok) { safeBytes_ = fileBytes_; safeFrames_ = encodedFrames_; }
    return ok;
}

bool FlacWriter::close() {
    if (!file_) return true;
    bool ok = true;
    if (pendingFrames() > 0) ok = encodeBlock(pendingFrames());
    // min/max Framegröße eintragen (Byte 12..17), dann Gesamtlänge
    if (maxFrame_ > 0) {
        std::uint8_t b[6] = {static_cast<std::uint8_t>(minFrame_ >> 16), static_cast<std::uint8_t>(minFrame_ >> 8), static_cast<std::uint8_t>(minFrame_),
                             static_cast<std::uint8_t>(maxFrame_ >> 16), static_cast<std::uint8_t>(maxFrame_ >> 8), static_cast<std::uint8_t>(maxFrame_)};
        ok = ok && std::fseek(file_, 12, SEEK_SET) == 0 && std::fwrite(b, 1, 6, file_) == 6;
    }
    ok = ok && writeTotal();
    ok = (std::fclose(file_) == 0) && ok;
    file_ = nullptr;
    safeBytes_ = fileBytes_;
    safeFrames_ = encodedFrames_;
    return ok;
}

bool FlacWriter::repair(const std::filesystem::path& path, std::uint64_t safeBytes, std::uint64_t safeFrames) {
    std::error_code ec;
    const auto size = std::filesystem::file_size(path, ec);
    if (ec || size < 42 || safeBytes < 42) return false;
    if (size > safeBytes) std::filesystem::resize_file(path, safeBytes, ec);
    if (ec) return false;
    std::FILE* f = openFile(path, "r+b");
    if (!f) return false;
    std::uint8_t b[8];
    bool ok = std::fseek(f, 18, SEEK_SET) == 0 && std::fread(b, 1, 8, f) == 8;
    if (ok) {
        std::uint64_t packed = 0;
        for (int i = 0; i < 8; ++i) packed = (packed << 8) | b[i];
        packed = (packed & ~0xFFFFFFFFFull) | (safeFrames & 0xFFFFFFFFFull);
        for (int i = 0; i < 8; ++i) b[i] = static_cast<std::uint8_t>(packed >> (56 - 8 * i));
        ok = std::fseek(f, 18, SEEK_SET) == 0 && std::fwrite(b, 1, 8, f) == 8;
    }
    return (std::fclose(f) == 0) && ok;
}

}  // namespace gdl::ipc
