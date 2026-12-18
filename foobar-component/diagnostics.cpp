// SPDX-License-Identifier: GPL-3.0-only
#include "stdafx.h"
#include "bridge.h"
#include "diagnostics.h"

#include <iomanip>
#include <locale>
#include <sstream>

namespace ncmbridge::diagnostics {
namespace {

constexpr ULONGLONG kMarkerPollMs = 500;
constexpr ULONGLONG kMeterHoldMs = 5000;
constexpr ULONGLONG kSignalFreshMs = 400;
constexpr double kWindowMs = 1000.0;
constexpr double kGapWarningMs = 250.0;
constexpr double kNearZeroThreshold = 1.0e-7;

std::atomic<bool> g_captureActive{false};
std::atomic<bool> g_captureAcknowledged{false};
std::atomic<ULONGLONG> g_nextMarkerPoll{0};
std::atomic<ULONGLONG> g_lastMeterPollTick{0};
std::atomic<ULONGLONG> g_lastChunkTick{0};
std::atomic<bool> g_syncQueued{false};
std::atomic<float> g_liveVolumeDb{0.0f};
std::atomic<bool> g_liveMuted{false};
std::atomic<bool> g_livePlaying{false};
std::atomic<bool> g_livePaused{false};
std::atomic<float> g_livePeakDbfs{-100.0f};
std::atomic<float> g_liveRmsDbfs{-100.0f};
std::atomic<bool> g_volumeLockEnabled{false};
std::atomic<bool> g_hasManagedTarget{false};
std::atomic<float> g_managedVolumeDb{0.0f};
std::atomic<bool> g_managedMuted{false};
std::atomic<bool> g_applyingManagedVolume{false};
std::atomic<bool> g_enforceQueued{false};
std::mutex g_markerMutex;
std::mutex g_logMutex;

bool meterRecentlyPolled() noexcept {
    const ULONGLONG last = g_lastMeterPollTick.load(std::memory_order_relaxed);
    if (last == 0) return false;
    return (GetTickCount64() - last) <= kMeterHoldMs;
}

float linearToDbfs(double linear) noexcept {
    if (!std::isfinite(linear) || linear <= 1.0e-5) return -100.0f;
    const double db = 20.0 * std::log10(linear);
    return static_cast<float>(std::max(-100.0, std::min(6.0, db)));
}

std::wstring diagnosticsRoot() {
    DWORD chars = GetEnvironmentVariableW(L"LOCALAPPDATA", nullptr, 0);
    if (chars <= 1) return {};
    std::wstring value(chars, L'\0');
    const DWORD copied = GetEnvironmentVariableW(
        L"LOCALAPPDATA", value.data(), static_cast<DWORD>(value.size()));
    if (copied == 0 || copied >= value.size()) return {};
    value.resize(copied);
    value += L"\\FiosLivetube-NCMtoFB\\diagnostics";
    return value;
}

std::wstring markerPath() {
    std::wstring value = diagnosticsRoot();
    if (!value.empty()) value += L"\\capture.active";
    return value;
}

std::wstring logPath() {
    std::wstring value = diagnosticsRoot();
    if (!value.empty()) value += L"\\bridge-events.jsonl";
    return value;
}

void ensureDirectories() {
    DWORD chars = GetEnvironmentVariableW(L"LOCALAPPDATA", nullptr, 0);
    if (chars <= 1) return;
    std::wstring base(chars, L'\0');
    const DWORD copied = GetEnvironmentVariableW(
        L"LOCALAPPDATA", base.data(), static_cast<DWORD>(base.size()));
    if (copied == 0 || copied >= base.size()) return;
    base.resize(copied);
    base += L"\\FiosLivetube-NCMtoFB";
    CreateDirectoryW(base.c_str(), nullptr);
    base += L"\\diagnostics";
    CreateDirectoryW(base.c_str(), nullptr);
}

std::string jsonEscape(const std::string& value) {
    std::string output;
    output.reserve(value.size() + 8);
    static const char hex[] = "0123456789abcdef";
    for (unsigned char character : value) {
        switch (character) {
        case '\"': output += "\\\""; break;
        case '\\': output += "\\\\"; break;
        case '\b': output += "\\b"; break;
        case '\f': output += "\\f"; break;
        case '\n': output += "\\n"; break;
        case '\r': output += "\\r"; break;
        case '\t': output += "\\t"; break;
        default:
            if (character < 0x20) {
                output += "\\u00";
                output.push_back(hex[(character >> 4) & 0xf]);
                output.push_back(hex[character & 0xf]);
            } else {
                output.push_back(static_cast<char>(character));
            }
            break;
        }
    }
    return output;
}

std::string utcTimestamp() {
    SYSTEMTIME value{};
    GetSystemTime(&value);
    char output[40]{};
    sprintf_s(output, "%04u-%02u-%02uT%02u:%02u:%02u.%03uZ",
        value.wYear, value.wMonth, value.wDay, value.wHour, value.wMinute,
        value.wSecond, value.wMilliseconds);
    return output;
}

int64_t queryCounter() noexcept {
    LARGE_INTEGER value{};
    QueryPerformanceCounter(&value);
    return value.QuadPart;
}

int64_t queryFrequency() noexcept {
    LARGE_INTEGER value{};
    QueryPerformanceFrequency(&value);
    return value.QuadPart;
}

class OutputCaptureCallback final : public playback_stream_capture_callback {
public:
    void on_chunk(const audio_chunk& chunk) override {
        if ((meterRecentlyPolled() || captureActive()) &&
            chunk.is_spec_valid() && !chunk.is_empty()) {
            const audio_sample* values = chunk.get_data();
            const size_t count = chunk.get_used_size();
            if (values != nullptr && count > 0) {
                double peak = 0.0;
                double squareSum = 0.0;
                for (size_t i = 0; i < count; ++i) {
                    const double v = static_cast<double>(values[i]);
                    const double a = std::abs(v);
                    if (a > peak) peak = a;
                    squareSum += v * v;
                }
                const double rms = std::sqrt(squareSum / static_cast<double>(count));
                const float peakDb = linearToDbfs(peak);
                const float rmsDb = linearToDbfs(rms);
                const float prevPeak = g_livePeakDbfs.load(std::memory_order_relaxed);
                const float prevRms = g_liveRmsDbfs.load(std::memory_order_relaxed);
                const float smoothedPeak = peakDb >= prevPeak
                    ? peakDb
                    : std::max(peakDb, prevPeak - 1.5f);
                const float smoothedRms = prevRms <= -95.0f
                    ? rmsDb
                    : (prevRms * 0.55f + rmsDb * 0.45f);
                g_livePeakDbfs.store(smoothedPeak, std::memory_order_relaxed);
                g_liveRmsDbfs.store(smoothedRms, std::memory_order_relaxed);
                g_lastChunkTick.store(GetTickCount64(), std::memory_order_relaxed);
            }
        }
        if (captureActive()) {
            m_timeline.noteChunk(chunk);
        }
    }

    void setSession(const std::string& sessionId) noexcept {
        m_timeline.reset(sessionId);
    }

    void end(const char* reason) noexcept {
        m_timeline.end(reason);
    }

private:
    AudioTimeline m_timeline{"foobar-output", true};
};

class DiagnosticPlaybackCallback;
DiagnosticPlaybackCallback* g_diagnosticPlaybackCallback = nullptr;

class DiagnosticPlaybackCallback : public play_callback_static {
public:
    ~DiagnosticPlaybackCallback() {
        g_diagnosticPlaybackCallback = nullptr;
    }

    unsigned get_flags() override {
        return flag_on_playback_starting | flag_on_playback_new_track |
            flag_on_playback_stop | flag_on_playback_seek |
            flag_on_playback_pause | flag_on_playback_time |
            flag_on_volume_change;
    }

    void on_playback_starting(play_control::t_track_command command,
                              bool paused) override {
        g_livePlaying.store(true, std::memory_order_relaxed);
        g_livePaused.store(paused, std::memory_order_relaxed);
        syncOutputCapture();
        logEvent("foobar", "playback_starting", {},
            {{"command", static_cast<double>(command)},
             {"paused", paused ? 1.0 : 0.0}});
    }

    void on_playback_new_track(metadb_handle_ptr track) override {
        g_livePlaying.store(true, std::memory_order_relaxed);
        syncOutputCapture();
        std::string sessionId;
        if (track.is_valid()) extractSessionId(track->get_path(), sessionId);
        m_sessionId = sessionId;
        m_output.setSession(sessionId);
        logEvent("foobar", "new_track", sessionId);
    }

    void on_playback_stop(play_control::t_stop_reason reason) override {
        g_livePlaying.store(false, std::memory_order_relaxed);
        g_livePaused.store(false, std::memory_order_relaxed);
        g_lastChunkTick.store(0, std::memory_order_relaxed);
        g_livePeakDbfs.store(-100.0f, std::memory_order_relaxed);
        g_liveRmsDbfs.store(-100.0f, std::memory_order_relaxed);
        logEvent("foobar", "playback_stop", m_sessionId,
            {{"reason", static_cast<double>(reason)}});
        m_output.end("playback_stop");
        m_sessionId.clear();
        syncOutputCapture();
    }

    void on_playback_seek(double time) override {
        syncOutputCapture();
        logEvent("foobar", "playback_seek", m_sessionId, {{"seconds", time}});
    }

    void on_playback_pause(bool paused) override {
        g_livePaused.store(paused, std::memory_order_relaxed);
        if (paused) {
            g_lastChunkTick.store(0, std::memory_order_relaxed);
            g_livePeakDbfs.store(-100.0f, std::memory_order_relaxed);
            g_liveRmsDbfs.store(-100.0f, std::memory_order_relaxed);
        }
        syncOutputCapture();
        logEvent("foobar", paused ? "playback_pause" : "playback_resume",
            m_sessionId);
    }

    void on_playback_time(double time) override {
        g_livePlaying.store(true, std::memory_order_relaxed);
        syncOutputCapture();
        logEvent("foobar", "playback_time", m_sessionId, {{"seconds", time}});
    }

    void on_volume_change(float value) override {
        updateCachedVolume(value);
        if (g_volumeLockEnabled.load(std::memory_order_relaxed) &&
            g_hasManagedTarget.load(std::memory_order_relaxed) &&
            meterRecentlyPolled() &&
            !g_applyingManagedVolume.load(std::memory_order_relaxed)) {
            const float targetDb = g_managedMuted.load(std::memory_order_relaxed)
                ? static_cast<float>(playback_control::volume_mute)
                : g_managedVolumeDb.load(std::memory_order_relaxed);
            if (std::abs(value - targetDb) > 0.35f) {
                bool expected = false;
                if (g_enforceQueued.compare_exchange_strong(
                        expected, true, std::memory_order_relaxed)) {
                    try {
                        class EnforceVolumeCallback : public main_thread_callback {
                        public:
                            void callback_run() override {
                                g_enforceQueued.store(false, std::memory_order_relaxed);
                                if (!g_volumeLockEnabled.load(std::memory_order_relaxed) ||
                                    !g_hasManagedTarget.load(std::memory_order_relaxed) ||
                                    !meterRecentlyPolled()) {
                                    return;
                                }
                                try {
                                    const float db = g_managedMuted.load(std::memory_order_relaxed)
                                        ? static_cast<float>(playback_control::volume_mute)
                                        : g_managedVolumeDb.load(std::memory_order_relaxed);
                                    g_applyingManagedVolume.store(true, std::memory_order_relaxed);
                                    auto playback = playback_control::get();
                                    playback->set_volume(db);
                                    updateCachedVolume(playback->get_volume());
                                } catch (...) {
                                }
                                g_applyingManagedVolume.store(false, std::memory_order_relaxed);
                            }
                        };
                        main_thread_callback_manager::get()->add_callback(
                            new service_impl_t<EnforceVolumeCallback>());
                    } catch (...) {
                        g_enforceQueued.store(false, std::memory_order_relaxed);
                    }
                }
            }
        }
        syncOutputCapture();
        logEvent("foobar", "volume_change", m_sessionId,
            {{"decibels", static_cast<double>(value)}});
    }

    void on_playback_edited(metadb_handle_ptr) override {}
    void on_playback_dynamic_info(const file_info&) override {}
    void on_playback_dynamic_info_track(const file_info&) override {}

    void ensureMeterSync() noexcept {
        syncOutputCapture();
    }

    void stop() noexcept {
        if (!m_outputRegistered) return;
        try {
            playback_stream_capture::get()->remove_callback(&m_output);
        } catch (...) {
        }
        m_outputRegistered = false;
        m_output.end("component_shutdown");
    }

    DiagnosticPlaybackCallback() {
        g_diagnosticPlaybackCallback = this;
    }

private:
    void syncOutputCapture() noexcept {
        const bool wantCapture = captureActive() || meterRecentlyPolled();
        if (wantCapture == m_outputRegistered) return;
        try {
            if (wantCapture) {
                auto api = playback_stream_capture::get();
                playback_stream_capture_v2::ptr v2;
                if (v2 &= api) v2->add_callback_v2(&m_output, 0.05);
                else api->add_callback(&m_output);
                m_outputRegistered = true;
                if (captureActive()) {
                    logEvent("foobar-output", "capture_registered", m_sessionId);
                }
            } else {
                playback_stream_capture::get()->remove_callback(&m_output);
                m_outputRegistered = false;
                m_output.end("capture_disabled");
            }
        } catch (const std::exception& error) {
            logEvent("foobar-output", "capture_registration_error", m_sessionId,
                {}, error.what());
        } catch (...) {
            logEvent("foobar-output", "capture_registration_error", m_sessionId,
                {}, "unknown error");
        }
    }

    bool m_outputRegistered = false;
    std::string m_sessionId;
    OutputCaptureCallback m_output;

};

class MeterSyncCallback : public main_thread_callback {
public:
    void callback_run() override {
        g_syncQueued.store(false, std::memory_order_relaxed);
        initLiveStateOnMainThread();
        if (g_diagnosticPlaybackCallback != nullptr) {
            g_diagnosticPlaybackCallback->ensureMeterSync();
        }
    }
};

play_callback_static_factory_t<DiagnosticPlaybackCallback> g_playbackFactory;

} // namespace

bool captureActive() noexcept {
    const ULONGLONG now = GetTickCount64();
    if (now < g_nextMarkerPoll.load(std::memory_order_relaxed)) {
        return g_captureActive.load(std::memory_order_relaxed);
    }

    std::lock_guard<std::mutex> guard(g_markerMutex);
    if (now >= g_nextMarkerPoll.load(std::memory_order_relaxed)) {
        const std::wstring path = markerPath();
        const bool active = !path.empty() &&
            GetFileAttributesW(path.c_str()) != INVALID_FILE_ATTRIBUTES;
        g_captureActive.store(active, std::memory_order_relaxed);
        g_nextMarkerPoll.store(now + kMarkerPollMs, std::memory_order_relaxed);
    }
    return g_captureActive.load(std::memory_order_relaxed);
}

void poll() noexcept {
    const bool active = captureActive();
    if (!active) {
        g_captureAcknowledged.store(false, std::memory_order_relaxed);
        return;
    }
    bool expected = false;
    if (g_captureAcknowledged.compare_exchange_strong(
            expected, true, std::memory_order_relaxed)) {
        if (!logEvent("diagnostics", "capture_active")) {
            // Keep retrying on later server-loop ticks. A transient directory
            // or sharing failure must not permanently suppress the handshake.
            g_captureAcknowledged.store(false, std::memory_order_relaxed);
        }
    }
}

bool logEvent(const char* category, const char* event,
              const std::string& sessionId,
              std::initializer_list<Metric> metrics,
              const std::string& detail) noexcept {
    if (!captureActive() || category == nullptr || event == nullptr) return false;
    try {
        LARGE_INTEGER frequency{};
        LARGE_INTEGER counter{};
        QueryPerformanceFrequency(&frequency);
        QueryPerformanceCounter(&counter);

        std::ostringstream line;
        line.imbue(std::locale::classic());
        line << std::setprecision(12)
             << "{\"utc\":\"" << utcTimestamp()
             << "\",\"qpc\":" << counter.QuadPart
             << ",\"qpc_frequency\":" << frequency.QuadPart
             << ",\"pid\":" << GetCurrentProcessId()
             << ",\"tid\":" << GetCurrentThreadId()
             << ",\"category\":\"" << jsonEscape(category)
             << "\",\"event\":\"" << jsonEscape(event) << "\"";
        if (!sessionId.empty()) {
            line << ",\"session\":\"" << jsonEscape(sessionId) << "\"";
        }
        for (const Metric& metric : metrics) {
            if (metric.name == nullptr || !std::isfinite(metric.value)) continue;
            line << ",\"" << jsonEscape(metric.name) << "\":" << metric.value;
        }
        if (!detail.empty()) {
            line << ",\"detail\":\"" << jsonEscape(detail) << "\"";
        }
        line << "}\r\n";
        const std::string bytes = line.str();

        std::lock_guard<std::mutex> guard(g_logMutex);
        ensureDirectories();
        const std::wstring path = logPath();
        if (path.empty()) return false;
        HANDLE file = CreateFileW(path.c_str(), FILE_APPEND_DATA,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr,
            OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (file == INVALID_HANDLE_VALUE) return false;
        DWORD written = 0;
        const BOOL succeeded = WriteFile(file, bytes.data(),
            static_cast<DWORD>(bytes.size()), &written, nullptr);
        CloseHandle(file);
        return succeeded && written == bytes.size();
    } catch (...) {
        // Diagnostics must never interfere with playback.
        return false;
    }
}

AudioTimeline::AudioTimeline(const char* stage, bool analyzeSignal) noexcept
    : m_stage(stage), m_analyzeSignal(analyzeSignal), m_frequency(queryFrequency()) {}

void AudioTimeline::reset(const std::string& sessionId) noexcept {
    if (m_capturing) end("timeline_reset");
    m_sessionId = sessionId;
    m_capturing = false;
    m_windowStartQpc = 0;
    m_previousQpc = 0;
}

void AudioTimeline::noteChunk(const audio_chunk& chunk) noexcept {
    if (!captureActive() || !chunk.is_spec_valid() || chunk.is_empty()) {
        if (!captureActive()) m_capturing = false;
        return;
    }
    const int64_t now = queryCounter();
    if (!m_capturing) {
        m_capturing = true;
        beginWindow(chunk, now);
        logEvent(m_stage, "timeline_begin", m_sessionId,
            {{"sample_rate", static_cast<double>(chunk.get_srate())},
             {"channels", static_cast<double>(chunk.get_channels())}});
        return;
    }
    addChunk(chunk, now);
    const double windowMs = m_frequency > 0
        ? static_cast<double>(now - m_windowStartQpc) * 1000.0 /
            static_cast<double>(m_frequency)
        : 0;
    if (windowMs >= kWindowMs) {
        emitWindow(now);
        m_windowStartQpc = now;
        m_previousQpc = now;
        m_previousChunkMs = chunk.get_duration() * 1000.0;
        m_chunkCount = 0;
        m_valueCount = 0;
        m_nearZeroCount = 0;
        m_audioMs = 0;
        m_maxGapMs = 0;
        m_maxGapExcessMs = 0;
        m_peak = 0;
        m_squareSum = 0;
    }
}

void AudioTimeline::end(const char* reason) noexcept {
    if (!m_capturing) return;
    const int64_t now = queryCounter();
    if (m_chunkCount > 0) emitWindow(now);
    logEvent(m_stage, "timeline_end", m_sessionId, {}, reason ? reason : "end");
    m_capturing = false;
    m_windowStartQpc = 0;
    m_previousQpc = 0;
}

void AudioTimeline::beginWindow(const audio_chunk& chunk, int64_t qpc) noexcept {
    m_windowStartQpc = qpc;
    m_previousQpc = qpc;
    m_previousChunkMs = chunk.get_duration() * 1000.0;
    m_chunkCount = 0;
    m_valueCount = 0;
    m_nearZeroCount = 0;
    m_audioMs = 0;
    m_maxGapMs = 0;
    m_maxGapExcessMs = 0;
    m_peak = 0;
    m_squareSum = 0;
    addChunk(chunk, qpc);
}

void AudioTimeline::addChunk(const audio_chunk& chunk, int64_t qpc) noexcept {
    const double gapMs = m_previousQpc > 0 && m_frequency > 0
        ? static_cast<double>(qpc - m_previousQpc) * 1000.0 /
            static_cast<double>(m_frequency)
        : 0;
    const double gapExcessMs = std::max(0.0, gapMs - m_previousChunkMs);
    m_maxGapMs = std::max(m_maxGapMs, gapMs);
    m_maxGapExcessMs = std::max(m_maxGapExcessMs, gapExcessMs);
    if (gapExcessMs >= kGapWarningMs) {
        logEvent(m_stage, "callback_gap", m_sessionId,
            {{"gap_ms", gapMs}, {"previous_chunk_ms", m_previousChunkMs},
             {"gap_excess_ms", gapExcessMs}});
    }

    ++m_chunkCount;
    m_audioMs += chunk.get_duration() * 1000.0;
    if (m_analyzeSignal) {
        const audio_sample* values = chunk.get_data();
        const size_t count = chunk.get_used_size();
        for (size_t index = 0; index < count; ++index) {
            const double value = static_cast<double>(values[index]);
            const double absolute = std::abs(value);
            m_peak = std::max(m_peak, absolute);
            m_squareSum += value * value;
            if (absolute <= kNearZeroThreshold) ++m_nearZeroCount;
        }
        m_valueCount += count;
    }
    m_previousQpc = qpc;
    m_previousChunkMs = chunk.get_duration() * 1000.0;
}

void AudioTimeline::emitWindow(int64_t qpc) noexcept {
    const double wallMs = m_frequency > 0
        ? static_cast<double>(qpc - m_windowStartQpc) * 1000.0 /
            static_cast<double>(m_frequency)
        : 0;
    const double rms = m_valueCount > 0
        ? std::sqrt(m_squareSum / static_cast<double>(m_valueCount)) : 0;
    const double nearZeroFraction = m_valueCount > 0
        ? static_cast<double>(m_nearZeroCount) / static_cast<double>(m_valueCount) : 0;
    logEvent(m_stage, "audio_window", m_sessionId,
        {{"wall_ms", wallMs},
         {"audio_ms", m_audioMs},
         {"chunk_count", static_cast<double>(m_chunkCount)},
         {"max_callback_gap_ms", m_maxGapMs},
         {"max_callback_gap_excess_ms", m_maxGapExcessMs},
         {"peak", m_peak},
         {"rms", rms},
         {"near_zero_fraction", nearZeroFraction}});
}

void updateCachedVolume(float volumeDb) noexcept {
    if (volumeDb <= static_cast<float>(playback_control::volume_mute) + 0.01f) {
        g_liveMuted.store(true, std::memory_order_relaxed);
    } else {
        g_liveMuted.store(false, std::memory_order_relaxed);
        g_liveVolumeDb.store(std::max(-100.0f, std::min(0.0f, volumeDb)),
            std::memory_order_relaxed);
    }
}

void setManagedVolumeTarget(float volumeDb, bool muted) noexcept {
    g_managedMuted.store(muted, std::memory_order_relaxed);
    if (!muted) {
        g_managedVolumeDb.store(std::max(-100.0f, std::min(0.0f, volumeDb)),
            std::memory_order_relaxed);
    }
    g_hasManagedTarget.store(true, std::memory_order_relaxed);
}

void setVolumeLockEnabled(bool enabled) noexcept {
    g_volumeLockEnabled.store(enabled, std::memory_order_relaxed);
}

void setApplyingManagedVolume(bool applying) noexcept {
    g_applyingManagedVolume.store(applying, std::memory_order_relaxed);
}

void initLiveStateOnMainThread() noexcept {
    try {
        auto playback = playback_control::get();
        const float vol = playback->get_volume();
        updateCachedVolume(vol);
        g_livePlaying.store(playback->is_playing(), std::memory_order_relaxed);
        g_livePaused.store(playback->is_paused(), std::memory_order_relaxed);
    } catch (...) {
    }
}

void notifyMeterPolled() noexcept {
    g_lastMeterPollTick.store(GetTickCount64(), std::memory_order_relaxed);
    bool expected = false;
    if (g_syncQueued.compare_exchange_strong(expected, true, std::memory_order_relaxed)) {
        try {
            main_thread_callback_manager::get()->add_callback(
                new service_impl_t<MeterSyncCallback>());
        } catch (...) {
            g_syncQueued.store(false, std::memory_order_relaxed);
        }
    }
}

LiveAudioTelemetry getLiveTelemetry() noexcept {
    LiveAudioTelemetry t;
    t.volumeDb = g_liveVolumeDb.load(std::memory_order_relaxed);
    t.muted = g_liveMuted.load(std::memory_order_relaxed);
    t.playing = g_livePlaying.load(std::memory_order_relaxed);
    t.paused = g_livePaused.load(std::memory_order_relaxed);
    t.preVolume = true;
    t.volumeLocked = g_volumeLockEnabled.load(std::memory_order_relaxed);
    const ULONGLONG lastChunk = g_lastChunkTick.load(std::memory_order_relaxed);
    const bool fresh = lastChunk != 0 && (GetTickCount64() - lastChunk) <= kSignalFreshMs;
    if (fresh && t.playing && !t.paused) {
        t.signalActive = true;
        t.peakDbfs = g_livePeakDbfs.load(std::memory_order_relaxed);
        t.rmsDbfs = g_liveRmsDbfs.load(std::memory_order_relaxed);
    } else {
        t.signalActive = false;
        t.peakDbfs = -100.0f;
        t.rmsDbfs = -100.0f;
    }
    return t;
}

void shutdown() noexcept {
    if (g_diagnosticPlaybackCallback != nullptr) {
        g_diagnosticPlaybackCallback->stop();
    }
}

} // namespace ncmbridge::diagnostics
