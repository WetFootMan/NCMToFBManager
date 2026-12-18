// SPDX-License-Identifier: GPL-3.0-only
#include "stdafx.h"
#include "bridge.h"
#include "diagnostics.h"

namespace ncmbridge {
namespace {

constexpr size_t kMaxTextFrameBytes = 256 * 1024;
constexpr size_t kMaxRememberedTracks = 16;
constexpr unsigned kDefaultPauseHoldMs = 5000;
constexpr unsigned kMaxPauseHoldMs = 60000;

std::atomic<bool> g_stopping{false};
std::thread g_serverThread;
std::thread g_pauseTimerThread;
std::thread g_controlThread;
std::mutex g_socketMutex;
SOCKET g_listenSocket = INVALID_SOCKET;
SOCKET g_clientSocket = INVALID_SOCKET;
SOCKET g_controlListenSocket = INVALID_SOCKET;

std::mutex g_tracksMutex;
std::unordered_map<std::string, TrackDescriptor> g_tracks;
std::deque<std::string> g_trackOrder;

struct PlaybackState {
    std::string sessionId;
    bool loaded = false;
    bool playing = false;
    bool paused = false;
    bool released = true;
    bool timerArmed = false;
    double positionSeconds = 0;
    uint64_t revision = 0;
    std::chrono::steady_clock::time_point releaseDeadline{};
};

std::mutex g_stateMutex;
std::condition_variable g_stateCv;
PlaybackState g_state;
std::atomic<bool> g_shouldMuteCloudMusic{false};
std::atomic<bool> g_bridgeEnabled{true};

std::wstring bridgeDisabledMarkerPath() {
    DWORD chars = GetEnvironmentVariableW(L"LOCALAPPDATA", nullptr, 0);
    if (chars <= 1) return {};
    std::wstring value(chars, L'\0');
    const DWORD copied = GetEnvironmentVariableW(
        L"LOCALAPPDATA", value.data(), static_cast<DWORD>(value.size()));
    if (copied == 0 || copied >= value.size()) return {};
    value.resize(copied);
    value += L"\\FiosLivetube-NCMtoFB\\manager\\bridge.disabled";
    return value;
}

bool readBridgeEnabledFromDisk() {
    const std::wstring path = bridgeDisabledMarkerPath();
    if (path.empty()) return true;
    return GetFileAttributesW(path.c_str()) == INVALID_FILE_ATTRIBUTES;
}

enum class MainActionKind {
    Start,
    Pause,
    Resume,
    Seek,
    ReleaseAfterPause,
    StopSession,
};

struct MainAction {
    MainActionKind kind = MainActionKind::StopSession;
    std::string sessionId;
    uint64_t revision = 0;
    double positionSeconds = 0;
};

void logLine(const char* text) {
    console::print(text);
}

void logSession(const char* prefix, const std::string& sessionId) {
    pfc::string8 message;
    message << prefix << sessionId.c_str();
    console::print(message);
}

void logSessionPosition(const char* prefix, const std::string& sessionId, double seconds) {
    pfc::string8 message;
    message << prefix << sessionId.c_str() << " at "
            << pfc::format_float(seconds, 0, 3) << " s";
    console::print(message);
}

bool validSessionId(const std::string& value) {
    if (value.empty() || value.size() > 128) return false;
    return std::all_of(value.begin(), value.end(), [](unsigned char c) {
        return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
            (c >= '0' && c <= '9') || c == '-' || c == '_';
    });
}

bool startsWithNoCase(const std::string& value, const char* prefix) {
    const size_t prefixLength = std::strlen(prefix);
    return value.size() >= prefixLength &&
        _strnicmp(value.c_str(), prefix, prefixLength) == 0;
}

bool validSource(const std::string& value) {
    if (value.empty() || value.size() > 64 * 1024 ||
        value.find('\0') != std::string::npos || isBridgePath(value.c_str())) {
        return false;
    }
    if (startsWithNoCase(value, "https://") || startsWithNoCase(value, "http://") ||
        startsWithNoCase(value, "file://")) {
        return true;
    }
    const bool drivePath = value.size() >= 3 &&
        ((value[0] >= 'a' && value[0] <= 'z') ||
         (value[0] >= 'A' && value[0] <= 'Z')) &&
        value[1] == ':' && (value[2] == '\\' || value[2] == '/');
    const bool uncPath = value.size() >= 3 && value[0] == '\\' && value[1] == '\\';
    return drivePath || uncPath;
}

void rememberTrack(TrackDescriptor descriptor) {
    std::lock_guard<std::mutex> guard(g_tracksMutex);
    const std::string key = descriptor.sessionId;
    const bool isNew = g_tracks.find(key) == g_tracks.end();
    g_tracks[key] = std::move(descriptor);
    if (isNew) g_trackOrder.push_back(key);
    while (g_trackOrder.size() > kMaxRememberedTracks) {
        const std::string oldest = g_trackOrder.front();
        g_trackOrder.pop_front();
        g_tracks.erase(oldest);
    }
}

void updateStartPosition(const std::string& sessionId, double seconds) {
    std::lock_guard<std::mutex> guard(g_tracksMutex);
    const auto found = g_tracks.find(sessionId);
    if (found != g_tracks.end()) found->second.startPositionSeconds = std::max(0.0, seconds);
}

bool currentNowPlayingSession(std::string& sessionId) {
    auto playback = playback_control::get();
    metadb_handle_ptr item;
    if (!playback->get_now_playing(item)) return false;
    return extractSessionId(item->get_path(), sessionId);
}

bool nowPlayingMatches(const std::string& sessionId) {
    std::string current;
    return currentNowPlayingSession(current) && current == sessionId;
}

bool validateStateAction(const MainAction& action) {
    if (action.kind == MainActionKind::StopSession) return true;
    std::lock_guard<std::mutex> guard(g_stateMutex);
    if (g_state.sessionId != action.sessionId || g_state.revision != action.revision) {
        return false;
    }
    switch (action.kind) {
    case MainActionKind::Start:
        return g_state.loaded && g_state.playing && !g_state.paused && !g_state.released;
    case MainActionKind::Pause:
        return g_state.playing && g_state.paused && !g_state.released;
    case MainActionKind::Resume:
        return g_state.playing && !g_state.paused && !g_state.released;
    case MainActionKind::Seek:
        return g_state.loaded && !g_state.released;
    case MainActionKind::ReleaseAfterPause:
        return g_state.playing && g_state.paused && g_state.released;
    case MainActionKind::StopSession:
        return true;
    }
    return false;
}

void startTrackOnMainThread(const MainAction& action) {
    if (!validateStateAction(action)) return;
    updateStartPosition(action.sessionId, action.positionSeconds);
    const std::string path = makeBridgePath(action.sessionId);

    try {
        auto playlists = playlist_manager::get();
        t_size count = playlists->activeplaylist_get_item_count();
        pfc::bit_array_bittable staleBridgeItems(count);
        bool hasStaleBridgeItems = false;
        for (t_size i = 0; i < count; ++i) {
            metadb_handle_ptr item;
            if (!playlists->activeplaylist_get_item_handle(item, i)) continue;
            if (isBridgePath(item->get_path()) &&
                stricmp_utf8(item->get_path(), path.c_str()) != 0) {
                staleBridgeItems.set(i, true);
                hasStaleBridgeItems = true;
            }
        }
        if (hasStaleBridgeItems) {
            playlists->activeplaylist_remove_items(staleBridgeItems);
            count = playlists->activeplaylist_get_item_count();
        }
        for (t_size i = 0; i < count; ++i) {
            metadb_handle_ptr item;
            if (playlists->activeplaylist_get_item_handle(item, i) &&
                stricmp_utf8(item->get_path(), path.c_str()) == 0) {
                playlists->activeplaylist_execute_default_action(i);
                logSession("NCM Bridge v2: resumed session ", action.sessionId);
                return;
            }
        }

        pfc::list_t<const char*> locations;
        locations.add_item(path.c_str());
        if (playlists->activeplaylist_add_locations(
                locations, true, core_api::get_main_window())) {
            const t_size newCount = playlists->activeplaylist_get_item_count();
            if (newCount > 0) {
                playlists->activeplaylist_execute_default_action(newCount - 1);
                logSession("NCM Bridge v2: started session ", action.sessionId);
            }
        }
    } catch (const std::exception& e) {
        pfc::string8 message;
        message << "NCM Bridge v2: cannot start source stream: " << e.what();
        console::print(message);
    }
}

class PlaybackActionCallback : public main_thread_callback {
public:
    explicit PlaybackActionCallback(MainAction action) : m_action(std::move(action)) {}

    void callback_run() override {
        auto playback = playback_control::get();
        switch (m_action.kind) {
        case MainActionKind::Start:
            startTrackOnMainThread(m_action);
            break;
        case MainActionKind::Pause:
            if (validateStateAction(m_action) && nowPlayingMatches(m_action.sessionId) &&
                playback->is_playing()) {
                const double actualPosition = playback->playback_get_position();
                {
                    std::lock_guard<std::mutex> guard(g_stateMutex);
                    if (g_state.sessionId == m_action.sessionId &&
                        g_state.revision == m_action.revision && g_state.paused) {
                        g_state.positionSeconds = std::max(0.0, actualPosition);
                    }
                }
                updateStartPosition(m_action.sessionId, actualPosition);
                logSessionPosition("NCM Bridge v2: captured pause position for session ",
                    m_action.sessionId, actualPosition);
                // Persist the exact position before asking the output chain to
                // pause. Some exclusive-mode drivers do not return from the
                // pause transition immediately; saving first keeps the later
                // five-second release and reopen independent of that latency.
                if (!playback->is_paused()) playback->pause(true);
            }
            break;
        case MainActionKind::Resume:
            if (!validateStateAction(m_action)) break;
            if (nowPlayingMatches(m_action.sessionId) && playback->is_playing()) {
                if (playback->is_paused()) playback->pause(false);
            } else {
                startTrackOnMainThread(MainAction{
                    MainActionKind::Start, m_action.sessionId,
                    m_action.revision, m_action.positionSeconds});
            }
            break;
        case MainActionKind::Seek:
            if (validateStateAction(m_action) && nowPlayingMatches(m_action.sessionId) &&
                playback->playback_can_seek()) {
                playback->playback_seek(m_action.positionSeconds);
            }
            break;
        case MainActionKind::ReleaseAfterPause:
            if (validateStateAction(m_action) && nowPlayingMatches(m_action.sessionId) &&
                playback->is_playing()) {
                playback->stop();
                logSession("NCM Bridge v2: released output after pause for session ",
                    m_action.sessionId);
            }
            break;
        case MainActionKind::StopSession:
            if (nowPlayingMatches(m_action.sessionId) && playback->is_playing()) {
                playback->stop();
            }
            break;
        }
    }

private:
    MainAction m_action;
};

void queueMainAction(MainAction action) {
    if (g_stopping.load()) return;
    main_thread_callback_manager::get()->add_callback(
        new service_impl_t<PlaybackActionCallback>(std::move(action)));
}

bool parseNumber(const std::string& text, double& value) {
    if (text.empty()) {
        value = 0;
        return true;
    }
    char* end = nullptr;
    const double parsed = std::strtod(text.c_str(), &end);
    if (end == text.c_str() || *end != '\0' || !std::isfinite(parsed)) return false;
    value = parsed;
    return true;
}

int hexValue(char c) {
    if (c >= '0' && c <= '9') return c - '0';
    if (c >= 'a' && c <= 'f') return c - 'a' + 10;
    if (c >= 'A' && c <= 'F') return c - 'A' + 10;
    return -1;
}

bool percentDecode(const std::string& input, std::string& output) {
    output.clear();
    output.reserve(input.size());
    for (size_t i = 0; i < input.size(); ++i) {
        if (input[i] != '%') {
            output.push_back(input[i]);
            continue;
        }
        if (i + 2 >= input.size()) return false;
        const int high = hexValue(input[i + 1]);
        const int low = hexValue(input[i + 2]);
        if (high < 0 || low < 0) return false;
        output.push_back(static_cast<char>((high << 4) | low));
        i += 2;
    }
    return true;
}

bool splitProtocolFields(const std::string& payload, std::vector<std::string>& fields) {
    fields.clear();
    size_t offset = 0;
    for (;;) {
        const size_t tab = payload.find('\t', offset);
        const std::string encoded = payload.substr(offset,
            tab == std::string::npos ? std::string::npos : tab - offset);
        std::string decoded;
        if (!percentDecode(encoded, decoded)) return false;
        fields.emplace_back(std::move(decoded));
        if (tab == std::string::npos) return true;
        offset = tab + 1;
    }
}

void handleLoad(const std::vector<std::string>& fields) {
    if (fields.size() < 9 || !validSessionId(fields[1]) || !validSource(fields[2])) return;
    double durationMs = 0;
    if (!parseNumber(fields[7], durationMs)) return;

    TrackDescriptor descriptor;
    descriptor.sessionId = fields[1];
    descriptor.source = fields[2];
    descriptor.format = fields[3];
    descriptor.title = fields[4];
    descriptor.artist = fields[5];
    descriptor.album = fields[6];
    descriptor.durationSeconds = std::max(0.0, durationMs / 1000.0);
    descriptor.playId = fields[8];
    // Optional since protocol v2.1. Keeping the original nine fields valid
    // lets an updated component continue to work with the released plugin.
    if (fields.size() > 9) descriptor.soundQuality = fields[9];
    if (fields.size() > 10) descriptor.destLevel = fields[10];
    rememberTrack(descriptor);
    diagnostics::logEvent("bridge", "load", descriptor.sessionId,
        {{"duration_seconds", descriptor.durationSeconds}},
        std::string("soundQuality=") +
            (descriptor.soundQuality.empty() ? "unreported" : descriptor.soundQuality) +
            ";destLevel=" +
            (descriptor.destLevel.empty() ? "unreported" : descriptor.destLevel));

    {
        std::lock_guard<std::mutex> guard(g_stateMutex);
        ++g_state.revision;
        g_state.sessionId = descriptor.sessionId;
        g_state.loaded = true;
        g_state.playing = false;
        g_state.paused = false;
        g_state.released = true;
        g_state.timerArmed = false;
        g_state.positionSeconds = 0;
    }
    g_stateCv.notify_all();
    // LOAD is observed before NetEase performs its native call. Claim mute
    // ownership immediately so the new native audio session cannot leak while
    // PLAY and the foobar2000 start callback are still in flight.
    g_shouldMuteCloudMusic.store(true);
    // Do not stop the old foobar2000 item on LOAD. PLAY follows only after the
    // BetterNCM side has resolved a usable signed source; keeping the old item
    // alive until the new Start action avoids manufacturing an audible gap.
    // Executing the new playlist item below performs the actual hand-off.
    pfc::string8 message;
    message << "NCM Bridge v2: loaded session " << descriptor.sessionId.c_str()
            << " (soundQuality="
            << (descriptor.soundQuality.empty() ? "unreported" : descriptor.soundQuality.c_str())
            << ", destLevel="
            << (descriptor.destLevel.empty() ? "unreported" : descriptor.destLevel.c_str())
            << ")";
    console::print(message);
}

void handlePlay(const std::vector<std::string>& fields) {
    if (fields.size() < 3) return;
    double positionMs = 0;
    if (!parseNumber(fields[2], positionMs)) return;
    const double positionSeconds = std::max(0.0, positionMs / 1000.0);
    double targetPositionSeconds = positionSeconds;
    bool resumingReleasedPause = false;
    MainAction action;
    {
        std::lock_guard<std::mutex> guard(g_stateMutex);
        if (!g_state.loaded || g_state.sessionId != fields[1]) return;
        // After the pause hold expires, foobar2000 has already captured its
        // exact decoder position before stopping. NetEase's shadow-player
        // progress can lag behind that point, so do not let the next PLAY
        // overwrite the more accurate saved position. Explicit SEEK updates
        // g_state.positionSeconds and is therefore still honored here.
        resumingReleasedPause = g_state.released && g_state.playing && g_state.paused;
        if (resumingReleasedPause) targetPositionSeconds = g_state.positionSeconds;
        const bool needsRestart = g_state.released || !g_state.playing;
        g_state.playing = true;
        g_state.paused = false;
        g_state.released = false;
        g_state.timerArmed = false;
        g_state.positionSeconds = targetPositionSeconds;
        ++g_state.revision;
        action = MainAction{
            needsRestart ? MainActionKind::Start : MainActionKind::Resume,
            g_state.sessionId, g_state.revision, targetPositionSeconds};
    }
    updateStartPosition(action.sessionId, action.positionSeconds);
    diagnostics::logEvent("bridge", resumingReleasedPause ? "play_reopen" : "play",
        action.sessionId, {{"position_seconds", action.positionSeconds}});
    if (resumingReleasedPause) {
        logSessionPosition("NCM Bridge v2: reopening paused session ",
            action.sessionId, action.positionSeconds);
    }
    g_stateCv.notify_all();
    g_shouldMuteCloudMusic.store(true);
    queueMainAction(std::move(action));
}

void handlePause(const std::vector<std::string>& fields) {
    if (fields.size() < 4) return;
    double positionMs = 0;
    double holdMsValue = kDefaultPauseHoldMs;
    if (!parseNumber(fields[2], positionMs) || !parseNumber(fields[3], holdMsValue)) return;
    const unsigned holdMs = static_cast<unsigned>(std::max(0.0,
        std::min<double>(kMaxPauseHoldMs, holdMsValue)));

    MainAction action;
    {
        std::lock_guard<std::mutex> guard(g_stateMutex);
        if (!g_state.loaded || !g_state.playing || g_state.sessionId != fields[1]) return;
        g_state.positionSeconds = std::max(0.0, positionMs / 1000.0);
        if (g_state.paused) return; // Duplicate native/direct pause event must not extend the hold.
        g_state.paused = true;
        g_state.timerArmed = true;
        g_state.releaseDeadline = std::chrono::steady_clock::now() +
            std::chrono::milliseconds(holdMs);
        ++g_state.revision;
        action = MainAction{MainActionKind::Pause, g_state.sessionId,
            g_state.revision, g_state.positionSeconds};
    }
    g_stateCv.notify_all();
    diagnostics::logEvent("bridge", "pause", action.sessionId,
        {{"position_seconds", action.positionSeconds},
         {"hold_ms", static_cast<double>(holdMs)}});
    queueMainAction(std::move(action));
}

void handleSeek(const std::vector<std::string>& fields) {
    if (fields.size() < 3) return;
    double positionMs = 0;
    if (!parseNumber(fields[2], positionMs)) return;
    MainAction action;
    bool queue = false;
    {
        std::lock_guard<std::mutex> guard(g_stateMutex);
        if (!g_state.loaded || g_state.sessionId != fields[1]) return;
        g_state.positionSeconds = std::max(0.0, positionMs / 1000.0);
        updateStartPosition(g_state.sessionId, g_state.positionSeconds);
        if (!g_state.released) {
            action = MainAction{MainActionKind::Seek, g_state.sessionId,
                g_state.revision, g_state.positionSeconds};
            queue = true;
        }
    }
    diagnostics::logEvent("bridge", "seek", fields[1],
        {{"position_seconds", std::max(0.0, positionMs / 1000.0)}});
    if (queue) queueMainAction(std::move(action));
}

void handleStop(const std::vector<std::string>& fields) {
    if (fields.size() < 2) return;
    std::string sessionId;
    {
        std::lock_guard<std::mutex> guard(g_stateMutex);
        if (g_state.sessionId != fields[1]) return;
        sessionId = g_state.sessionId;
        ++g_state.revision;
        g_state.playing = false;
        g_state.paused = false;
        g_state.released = true;
        g_state.timerArmed = false;
    }
    g_stateCv.notify_all();
    // STOP keeps the source loaded and keeps NetEase muted. A later PLAY can
    // restart this session, and an end -> load transition has no unmute gap.
    g_shouldMuteCloudMusic.store(true);
    diagnostics::logEvent("bridge", "stop", sessionId);
    queueMainAction(MainAction{MainActionKind::StopSession, sessionId, 0, 0});
}

void handleClear(const std::vector<std::string>& fields) {
    if (fields.size() < 2) return;
    std::string sessionId;
    {
        std::lock_guard<std::mutex> guard(g_stateMutex);
        if (g_state.sessionId != fields[1]) return;
        sessionId = g_state.sessionId;
        const uint64_t nextRevision = g_state.revision + 1;
        g_state = PlaybackState{};
        g_state.revision = nextRevision;
    }
    g_stateCv.notify_all();
    g_shouldMuteCloudMusic.store(false);
    diagnostics::logEvent("bridge", "clear", sessionId);
    queueMainAction(MainAction{MainActionKind::StopSession, sessionId, 0, 0});
}

void processTextFrame(const uint8_t* payload, size_t bytes) {
    if (bytes == 0 || bytes > kMaxTextFrameBytes) return;
    std::vector<std::string> fields;
    if (!splitProtocolFields(
            std::string(reinterpret_cast<const char*>(payload), bytes), fields) ||
        fields.empty()) {
        return;
    }
    if (fields[0] == "HELLO") return;
    if (fields[0] == "LOAD") handleLoad(fields);
    else if (fields[0] == "PLAY") handlePlay(fields);
    else if (fields[0] == "PAUSE") handlePause(fields);
    else if (fields[0] == "SEEK") handleSeek(fields);
    else if (fields[0] == "STOP") handleStop(fields);
    else if (fields[0] == "CLEAR") handleClear(fields);
}

void handleClientDisconnected() {
    std::string sessionId;
    {
        std::lock_guard<std::mutex> guard(g_stateMutex);
        sessionId = g_state.sessionId;
        ++g_state.revision;
        g_state.loaded = false;
        g_state.playing = false;
        g_state.paused = false;
        g_state.released = true;
        g_state.timerArmed = false;
        g_state.sessionId.clear();
    }
    g_stateCv.notify_all();
    g_shouldMuteCloudMusic.store(false);
    diagnostics::logEvent("bridge", "client_disconnected", sessionId);
    if (!sessionId.empty()) {
        queueMainAction(MainAction{MainActionKind::StopSession, sessionId, 0, 0});
    }
}

void pauseTimerMain() {
    std::unique_lock<std::mutex> lock(g_stateMutex);
    while (!g_stopping.load()) {
        if (!g_state.timerArmed) {
            g_stateCv.wait(lock, [] { return g_stopping.load() || g_state.timerArmed; });
            continue;
        }
        const auto deadline = g_state.releaseDeadline;
        const uint64_t revision = g_state.revision;
        const std::string sessionId = g_state.sessionId;
        const bool changed = g_stateCv.wait_until(lock, deadline, [&] {
            return g_stopping.load() || !g_state.timerArmed ||
                g_state.revision != revision || g_state.sessionId != sessionId;
        });
        if (changed || g_stopping.load()) continue;
        if (!g_state.paused || g_state.released) {
            g_state.timerArmed = false;
            continue;
        }
        g_state.timerArmed = false;
        g_state.released = true;
        const MainAction action{MainActionKind::ReleaseAfterPause,
            sessionId, revision, g_state.positionSeconds};
        diagnostics::logEvent("bridge", "pause_hold_released", sessionId,
            {{"position_seconds", g_state.positionSeconds}});
        lock.unlock();
        queueMainAction(action);
        lock.lock();
    }
}

bool recvExact(SOCKET socket, void* output, size_t bytes) {
    auto* cursor = static_cast<uint8_t*>(output);
    while (bytes > 0 && !g_stopping.load()) {
        const int amount = recv(socket, reinterpret_cast<char*>(cursor),
            static_cast<int>(std::min<size_t>(bytes, INT_MAX)), 0);
        if (amount == 0) return false;
        if (amount == SOCKET_ERROR) {
            const int error = WSAGetLastError();
            if (error == WSAEINTR) continue;
            return false;
        }
        cursor += amount;
        bytes -= static_cast<size_t>(amount);
    }
    return bytes == 0;
}

bool sendAll(SOCKET socket, const void* input, size_t bytes) {
    auto* cursor = static_cast<const uint8_t*>(input);
    while (bytes > 0 && !g_stopping.load()) {
        const int amount = send(socket, reinterpret_cast<const char*>(cursor),
            static_cast<int>(std::min<size_t>(bytes, INT_MAX)), 0);
        if (amount <= 0) return false;
        cursor += amount;
        bytes -= static_cast<size_t>(amount);
    }
    return bytes == 0;
}

std::string trim(std::string value) {
    while (!value.empty() && (value.front() == ' ' || value.front() == '\t')) {
        value.erase(value.begin());
    }
    while (!value.empty() &&
           (value.back() == ' ' || value.back() == '\t' || value.back() == '\r')) {
        value.pop_back();
    }
    return value;
}

std::string headerValue(const std::string& request, const std::string& name) {
    size_t offset = 0;
    while (offset < request.size()) {
        const size_t end = request.find("\n", offset);
        const std::string line = request.substr(offset,
            end == std::string::npos ? std::string::npos : end - offset);
        if (line.size() > name.size() &&
            _strnicmp(line.c_str(), name.c_str(), name.size()) == 0 &&
            line[name.size()] == ':') {
            return trim(line.substr(name.size() + 1));
        }
        if (end == std::string::npos) break;
        offset = end + 1;
    }
    return {};
}

bool sha1(const uint8_t* input, size_t size, std::vector<uint8_t>& output) {
    BCRYPT_ALG_HANDLE algorithm = nullptr;
    BCRYPT_HASH_HANDLE hash = nullptr;
    DWORD objectBytes = 0, hashBytes = 0, copied = 0;
    std::vector<uint8_t> object;
    bool ok = false;

    if (BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA1_ALGORITHM, nullptr, 0) < 0) goto done;
    if (BCryptGetProperty(algorithm, BCRYPT_OBJECT_LENGTH,
            reinterpret_cast<PUCHAR>(&objectBytes), sizeof(objectBytes), &copied, 0) < 0) goto done;
    if (BCryptGetProperty(algorithm, BCRYPT_HASH_LENGTH,
            reinterpret_cast<PUCHAR>(&hashBytes), sizeof(hashBytes), &copied, 0) < 0) goto done;
    object.resize(objectBytes);
    output.resize(hashBytes);
    if (BCryptCreateHash(algorithm, &hash, object.data(), objectBytes, nullptr, 0, 0) < 0) goto done;
    if (BCryptHashData(hash, const_cast<PUCHAR>(input), static_cast<ULONG>(size), 0) < 0) goto done;
    if (BCryptFinishHash(hash, output.data(), hashBytes, 0) < 0) goto done;
    ok = true;

done:
    if (hash) BCryptDestroyHash(hash);
    if (algorithm) BCryptCloseAlgorithmProvider(algorithm, 0);
    return ok;
}

std::string base64(const std::vector<uint8_t>& input) {
    DWORD chars = 0;
    if (!CryptBinaryToStringA(input.data(), static_cast<DWORD>(input.size()),
            CRYPT_STRING_BASE64 | CRYPT_STRING_NOCRLF, nullptr, &chars)) return {};
    std::string output(chars, '\0');
    if (!CryptBinaryToStringA(input.data(), static_cast<DWORD>(input.size()),
            CRYPT_STRING_BASE64 | CRYPT_STRING_NOCRLF, output.data(), &chars)) return {};
    if (!output.empty() && output.back() == '\0') output.pop_back();
    return output;
}

bool handshake(SOCKET socket) {
    std::string request;
    request.reserve(2048);
    char buffer[1024];
    while (request.find("\r\n\r\n") == std::string::npos && request.size() < 8192) {
        const int amount = recv(socket, buffer, sizeof(buffer), 0);
        if (amount <= 0) return false;
        request.append(buffer, amount);
    }

    const std::string expectedPath = std::string("GET /ncm-foobar/v2?token=") +
        kProtocolMarker + " ";
    if (request.rfind(expectedPath, 0) != 0) return false;
    const std::string key = headerValue(request, "Sec-WebSocket-Key");
    if (key.empty()) return false;

    const std::string source = key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
    std::vector<uint8_t> digest;
    if (!sha1(reinterpret_cast<const uint8_t*>(source.data()), source.size(), digest)) return false;
    const std::string accept = base64(digest);
    if (accept.empty()) return false;

    const std::string response =
        "HTTP/1.1 101 Switching Protocols\r\n"
        "Upgrade: websocket\r\n"
        "Connection: Upgrade\r\n"
        "Sec-WebSocket-Accept: " + accept + "\r\n\r\n";
    return sendAll(socket, response.data(), response.size());
}

bool sendFrame(SOCKET socket, uint8_t opcode, const uint8_t* payload, size_t bytes) {
    std::vector<uint8_t> header;
    header.push_back(static_cast<uint8_t>(0x80 | opcode));
    if (bytes <= 125) {
        header.push_back(static_cast<uint8_t>(bytes));
    } else if (bytes <= 0xffff) {
        header.push_back(126);
        header.push_back(static_cast<uint8_t>((bytes >> 8) & 0xff));
        header.push_back(static_cast<uint8_t>(bytes & 0xff));
    } else {
        header.push_back(127);
        for (int shift = 56; shift >= 0; shift -= 8) {
            header.push_back(static_cast<uint8_t>((bytes >> shift) & 0xff));
        }
    }
    return sendAll(socket, header.data(), header.size()) &&
        (bytes == 0 || sendAll(socket, payload, bytes));
}

bool receiveFrame(SOCKET socket) {
    uint8_t first[2];
    if (!recvExact(socket, first, sizeof(first))) return false;
    const bool finalFrame = (first[0] & 0x80) != 0;
    const uint8_t opcode = first[0] & 0x0f;
    const bool masked = (first[1] & 0x80) != 0;
    uint64_t bytes = first[1] & 0x7f;
    if (!finalFrame || !masked) return false;
    if (bytes == 126) {
        uint8_t extended[2];
        if (!recvExact(socket, extended, sizeof(extended))) return false;
        bytes = (static_cast<uint64_t>(extended[0]) << 8) | extended[1];
    } else if (bytes == 127) {
        uint8_t extended[8];
        if (!recvExact(socket, extended, sizeof(extended))) return false;
        bytes = 0;
        for (uint8_t value : extended) bytes = (bytes << 8) | value;
    }
    if (bytes > kMaxTextFrameBytes) return false;

    uint8_t mask[4];
    if (!recvExact(socket, mask, sizeof(mask))) return false;
    std::vector<uint8_t> payload(static_cast<size_t>(bytes));
    if (bytes > 0 && !recvExact(socket, payload.data(), payload.size())) return false;
    for (size_t i = 0; i < payload.size(); ++i) payload[i] ^= mask[i & 3];

    if (opcode == 0x8) {
        sendFrame(socket, 0x8, payload.data(), payload.size());
        return false;
    }
    if (opcode == 0x9) return sendFrame(socket, 0xA, payload.data(), payload.size());
    if (opcode == 0x1) processTextFrame(payload.data(), payload.size());
    return true;
}

std::wstring processImageName(DWORD pid) {
    HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (!process) return {};
    std::wstring path(32768, L'\0');
    DWORD chars = static_cast<DWORD>(path.size());
    const BOOL ok = QueryFullProcessImageNameW(process, 0, path.data(), &chars);
    CloseHandle(process);
    if (!ok) return {};
    path.resize(chars);
    const size_t slash = path.find_last_of(L"\\/");
    return slash == std::wstring::npos ? path : path.substr(slash + 1);
}

struct MutedSession {
    Microsoft::WRL::ComPtr<ISimpleAudioVolume> volume;
    Microsoft::WRL::ComPtr<IUnknown> identity;
    BOOL wasMuted = FALSE;
};

void muteCloudMusicSessions(std::vector<MutedSession>& muted) {
    using Microsoft::WRL::ComPtr;
    ComPtr<IMMDeviceEnumerator> enumerator;
    ComPtr<IMMDeviceCollection> devices;
    if (FAILED(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL,
            IID_PPV_ARGS(&enumerator)))) return;
    if (FAILED(enumerator->EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, &devices))) return;

    UINT deviceCount = 0;
    devices->GetCount(&deviceCount);
    for (UINT deviceIndex = 0; deviceIndex < deviceCount; ++deviceIndex) {
        ComPtr<IMMDevice> device;
        ComPtr<IAudioSessionManager2> manager;
        ComPtr<IAudioSessionEnumerator> sessions;
        if (FAILED(devices->Item(deviceIndex, &device))) continue;
        if (FAILED(device->Activate(__uuidof(IAudioSessionManager2), CLSCTX_ALL,
                nullptr, &manager))) continue;
        if (FAILED(manager->GetSessionEnumerator(&sessions))) continue;
        int count = 0;
        sessions->GetCount(&count);
        for (int i = 0; i < count; ++i) {
            ComPtr<IAudioSessionControl> control;
            ComPtr<IAudioSessionControl2> control2;
            ComPtr<ISimpleAudioVolume> volume;
            ComPtr<IUnknown> identity;
            if (FAILED(sessions->GetSession(i, &control))) continue;
            if (FAILED(control.As(&control2))) continue;
            DWORD pid = 0;
            if (FAILED(control2->GetProcessId(&pid)) || pid == 0) continue;
            if (_wcsicmp(processImageName(pid).c_str(), L"cloudmusic.exe") != 0) continue;
            if (FAILED(control.As(&volume))) continue;
            if (FAILED(volume.As(&identity))) continue;

            const bool alreadyTracked = std::any_of(muted.begin(), muted.end(),
                [&](const MutedSession& entry) { return entry.identity.Get() == identity.Get(); });
            if (!alreadyTracked) {
                BOOL wasMuted = FALSE;
                if (SUCCEEDED(volume->GetMute(&wasMuted))) {
                    muted.push_back({volume, identity, wasMuted});
                    diagnostics::logEvent("audio-session", "cloudmusic_muted", {},
                        {{"pid", static_cast<double>(pid)},
                         {"previously_muted", wasMuted ? 1.0 : 0.0}});
                }
            }
            volume->SetMute(TRUE, nullptr);
        }
    }
}

void unmuteAllCloudMusicSessions() {
    using Microsoft::WRL::ComPtr;
    ComPtr<IMMDeviceEnumerator> enumerator;
    ComPtr<IMMDeviceCollection> devices;
    if (FAILED(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL,
            IID_PPV_ARGS(&enumerator)))) return;
    if (FAILED(enumerator->EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, &devices))) return;

    UINT deviceCount = 0;
    devices->GetCount(&deviceCount);
    for (UINT deviceIndex = 0; deviceIndex < deviceCount; ++deviceIndex) {
        ComPtr<IMMDevice> device;
        ComPtr<IAudioSessionManager2> manager;
        ComPtr<IAudioSessionEnumerator> sessions;
        if (FAILED(devices->Item(deviceIndex, &device))) continue;
        if (FAILED(device->Activate(__uuidof(IAudioSessionManager2), CLSCTX_ALL,
                nullptr, &manager))) continue;
        if (FAILED(manager->GetSessionEnumerator(&sessions))) continue;
        int count = 0;
        sessions->GetCount(&count);
        for (int i = 0; i < count; ++i) {
            ComPtr<IAudioSessionControl> control;
            ComPtr<IAudioSessionControl2> control2;
            ComPtr<ISimpleAudioVolume> volume;
            if (FAILED(sessions->GetSession(i, &control))) continue;
            if (FAILED(control.As(&control2))) continue;
            DWORD pid = 0;
            if (FAILED(control2->GetProcessId(&pid)) || pid == 0) continue;
            if (_wcsicmp(processImageName(pid).c_str(), L"cloudmusic.exe") != 0) continue;
            if (SUCCEEDED(control.As(&volume))) {
                volume->SetMute(FALSE, nullptr);
            }
        }
    }
}

void restoreCloudMusicSessions(std::vector<MutedSession>& muted) {
    const size_t restored = muted.size();
    for (auto& entry : muted) {
        if (entry.volume) entry.volume->SetMute(FALSE, nullptr);
    }
    muted.clear();
    unmuteAllCloudMusicSessions();
    if (restored > 0) {
        diagnostics::logEvent("audio-session", "cloudmusic_restored", {},
            {{"session_count", static_cast<double>(restored)}});
    }
}

void handleClientDisconnected();

void setBridgeEnabled(bool enabled) {
    g_bridgeEnabled.store(enabled);
    if (!enabled) {
        g_shouldMuteCloudMusic.store(false);
        handleClientDisconnected();
        {
            std::lock_guard<std::mutex> guard(g_socketMutex);
            if (g_clientSocket != INVALID_SOCKET) shutdown(g_clientSocket, SD_BOTH);
        }
        unmuteAllCloudMusicSessions();
    }
}

void serverMain() {
    WSADATA data{};
    if (WSAStartup(MAKEWORD(2, 2), &data) != 0) {
        logLine("NCM Bridge v2: WSAStartup failed");
        return;
    }
    const HRESULT comResult = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    if (FAILED(comResult)) {
        WSACleanup();
        return;
    }

    sockaddr_in address{};
    address.sin_family = AF_INET;
    address.sin_port = htons(kWebSocketPort);
    inet_pton(AF_INET, "127.0.0.1", &address.sin_addr);
    SOCKET listener = INVALID_SOCKET;
    bool loggedBindRetry = false;
    while (!g_stopping.load()) {
        diagnostics::poll();
        listener = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        if (listener == INVALID_SOCKET) break;
        {
            std::lock_guard<std::mutex> guard(g_socketMutex);
            g_listenSocket = listener;
        }
        BOOL exclusive = TRUE;
        setsockopt(listener, SOL_SOCKET, SO_EXCLUSIVEADDRUSE,
            reinterpret_cast<const char*>(&exclusive), sizeof(exclusive));

        if (bind(listener, reinterpret_cast<sockaddr*>(&address), sizeof(address)) != SOCKET_ERROR &&
            listen(listener, 1) != SOCKET_ERROR) {
            break;
        }
        const int bindError = WSAGetLastError();
        closesocket(listener);
        listener = INVALID_SOCKET;
        {
            std::lock_guard<std::mutex> guard(g_socketMutex);
            g_listenSocket = INVALID_SOCKET;
        }
        if (bindError != WSAEADDRINUSE && bindError != WSAEACCES) break;
        if (!loggedBindRetry) {
            logLine("NCM Bridge v2: port 37391 busy, waiting to retry");
            loggedBindRetry = true;
        }
        std::this_thread::sleep_for(std::chrono::milliseconds(250));
    }
    if (listener == INVALID_SOCKET || g_stopping.load()) {
        if (listener != INVALID_SOCKET) closesocket(listener);
        {
            std::lock_guard<std::mutex> guard(g_socketMutex);
            g_listenSocket = INVALID_SOCKET;
        }
        WSACleanup();
        CoUninitialize();
        return;
    }
    logLine("NCM Bridge v2: listening on 127.0.0.1:37391");

    auto lastDiskSync = std::chrono::steady_clock::time_point{};
    while (!g_stopping.load()) {
        const auto loopNow = std::chrono::steady_clock::now();
        if (loopNow - lastDiskSync >= std::chrono::milliseconds(500)) {
            const bool diskEnabled = readBridgeEnabledFromDisk();
            if (diskEnabled != g_bridgeEnabled.load()) {
                setBridgeEnabled(diskEnabled);
            }
            lastDiskSync = loopNow;
        }
        fd_set readSet;
        FD_ZERO(&readSet);
        FD_SET(listener, &readSet);
        timeval timeout{};
        timeout.tv_usec = 500000;
        const int ready = select(0, &readSet, nullptr, nullptr, &timeout);
        diagnostics::poll();
        if (ready == 0) continue;
        if (ready == SOCKET_ERROR) {
            if (g_stopping.load()) break;
            continue;
        }
        SOCKET client = accept(listener, nullptr, nullptr);
        if (client == INVALID_SOCKET) continue;
        if (!readBridgeEnabledFromDisk() || !g_bridgeEnabled.load()) {
            g_bridgeEnabled.store(false);
            static const char kDisabledReply[] =
                "HTTP/1.1 503 Service Unavailable\r\nConnection: close\r\n\r\n";
            sendAll(client, kDisabledReply, sizeof(kDisabledReply) - 1);
            shutdown(client, SD_BOTH);
            closesocket(client);
            continue;
        }
        {
            std::lock_guard<std::mutex> guard(g_socketMutex);
            g_clientSocket = client;
        }

        if (handshake(client)) {
            std::vector<MutedSession> muted;
            auto lastMuteScan = std::chrono::steady_clock::time_point{};
            logLine("NCM Bridge v2: BetterNCM connected");
            diagnostics::logEvent("bridge", "client_connected");
            bool connected = true;
            while (!g_stopping.load() && connected && g_bridgeEnabled.load()) {
                fd_set clientRead;
                FD_ZERO(&clientRead);
                FD_SET(client, &clientRead);
                timeval clientTimeout{};
                clientTimeout.tv_usec = 250000;
                const int clientReady = select(0, &clientRead, nullptr, nullptr, &clientTimeout);
                diagnostics::poll();
                if (clientReady == SOCKET_ERROR) break;
                if (clientReady > 0) connected = receiveFrame(client);

                const auto now = std::chrono::steady_clock::now();
                if (now - lastDiskSync >= std::chrono::milliseconds(500)) {
                    const bool diskEnabled = readBridgeEnabledFromDisk();
                    lastDiskSync = now;
                    if (!diskEnabled) {
                        g_bridgeEnabled.store(false);
                        g_shouldMuteCloudMusic.store(false);
                        break;
                    }
                }
                if (g_shouldMuteCloudMusic.load()) {
                    if (now - lastMuteScan >= std::chrono::milliseconds(250)) {
                        muteCloudMusicSessions(muted);
                        lastMuteScan = now;
                    }
                } else if (!muted.empty()) {
                    restoreCloudMusicSessions(muted);
                }
            }
            handleClientDisconnected();
            restoreCloudMusicSessions(muted);
            logLine("NCM Bridge v2: BetterNCM disconnected");
        }
        shutdown(client, SD_BOTH);
        closesocket(client);
        {
            std::lock_guard<std::mutex> guard(g_socketMutex);
            g_clientSocket = INVALID_SOCKET;
        }
    }

    closesocket(listener);
    {
        std::lock_guard<std::mutex> guard(g_socketMutex);
        g_listenSocket = INVALID_SOCKET;
    }
    unmuteAllCloudMusicSessions();
    CoUninitialize();
    WSACleanup();
}

class VolumeControlCallback : public main_thread_callback {
public:
    enum class Action { SetVolume, SetMute };

    VolumeControlCallback(Action action, float dbValue, bool muteState)
        : m_action(action), m_dbValue(dbValue), m_muteState(muteState) {}

    void callback_run() override {
        try {
            diagnostics::setApplyingManagedVolume(true);
            auto playback = playback_control::get();
            if (m_action == Action::SetVolume) {
                const float clamped = std::max(-100.0f, std::min(0.0f, m_dbValue));
                playback->set_volume(clamped);
                const float actual = playback->get_volume();
                diagnostics::updateCachedVolume(actual);
                diagnostics::setManagedVolumeTarget(
                    clamped, clamped <= static_cast<float>(playback_control::volume_mute) + 0.01f);
            } else {
                const bool currentlyMuted = playback->is_muted();
                if (currentlyMuted != m_muteState) {
                    playback->volume_mute_toggle();
                }
                const float actual = playback->get_volume();
                diagnostics::updateCachedVolume(actual);
                diagnostics::setManagedVolumeTarget(actual, m_muteState);
            }
        } catch (...) {
        }
        diagnostics::setApplyingManagedVolume(false);
    }

private:
    Action m_action;
    float m_dbValue;
    bool m_muteState;
};

std::string handleControlLine(const std::string& line) {
    std::string trimmed = trim(line);
    if (trimmed.empty()) return "ERR\n";

    std::vector<std::string> tokens;
    size_t pos = 0;
    while (pos < trimmed.size()) {
        while (pos < trimmed.size() && (trimmed[pos] == ' ' || trimmed[pos] == '\t')) ++pos;
        if (pos >= trimmed.size()) break;
        size_t next = pos;
        while (next < trimmed.size() && trimmed[next] != ' ' && trimmed[next] != '\t') ++next;
        tokens.push_back(trimmed.substr(pos, next - pos));
        pos = next;
    }
    if (tokens.size() < 2 || tokens[1] != kProtocolMarker) return "ERR\n";

    char outBuf[256]{};
    if (tokens[0] == "STATUS") {
        diagnostics::notifyMeterPolled();
        const diagnostics::LiveAudioTelemetry t = diagnostics::getLiveTelemetry();
        _snprintf_s(outBuf, _TRUNCATE,
            "OK vol=%.2f muted=%d playing=%d paused=%d peak_dbfs=%.2f rms_dbfs=%.2f active=%d pre_vol=%d enabled=%d locked=%d\n",
            static_cast<double>(t.volumeDb),
            t.muted ? 1 : 0,
            t.playing ? 1 : 0,
            t.paused ? 1 : 0,
            static_cast<double>(t.peakDbfs),
            static_cast<double>(t.rmsDbfs),
            t.signalActive ? 1 : 0,
            t.preVolume ? 1 : 0,
            g_bridgeEnabled.load() ? 1 : 0,
            t.volumeLocked ? 1 : 0);
        return std::string(outBuf);
    }
    if (tokens[0] == "LOCKVOL" && tokens.size() >= 3) {
        const bool targetLock = (tokens[2] == "1" || _stricmp(tokens[2].c_str(), "true") == 0);
        diagnostics::setVolumeLockEnabled(targetLock);
        _snprintf_s(outBuf, _TRUNCATE, "OK locked=%d\n", targetLock ? 1 : 0);
        return std::string(outBuf);
    }
    if (tokens[0] == "ENABLE" && tokens.size() >= 3) {
        const bool targetEnabled = (tokens[2] == "1" || _stricmp(tokens[2].c_str(), "true") == 0);
        setBridgeEnabled(targetEnabled);
        _snprintf_s(outBuf, _TRUNCATE, "OK enabled=%d\n", targetEnabled ? 1 : 0);
        return std::string(outBuf);
    }
    if (tokens[0] == "SETVOL" && tokens.size() >= 3) {
        double parsedDb = 0.0;
        if (!parseNumber(tokens[2], parsedDb)) return "ERR\n";
        const float clampedDb = static_cast<float>(std::max(-100.0, std::min(0.0, parsedDb)));
        const bool targetMuted = clampedDb <= static_cast<float>(playback_control::volume_mute) + 0.01f;
        diagnostics::updateCachedVolume(clampedDb);
        diagnostics::setManagedVolumeTarget(clampedDb, targetMuted);
        main_thread_callback_manager::get()->add_callback(
            new service_impl_t<VolumeControlCallback>(
                VolumeControlCallback::Action::SetVolume, clampedDb, false));
        _snprintf_s(outBuf, _TRUNCATE, "OK vol=%.2f\n", static_cast<double>(clampedDb));
        return std::string(outBuf);
    }
    if (tokens[0] == "MUTE" && tokens.size() >= 3) {
        const bool targetMute = (tokens[2] == "1" || _stricmp(tokens[2].c_str(), "true") == 0);
        const diagnostics::LiveAudioTelemetry t = diagnostics::getLiveTelemetry();
        if (targetMute) {
            diagnostics::updateCachedVolume(static_cast<float>(playback_control::volume_mute));
        } else {
            diagnostics::updateCachedVolume(t.volumeDb);
        }
        diagnostics::setManagedVolumeTarget(t.volumeDb, targetMute);
        main_thread_callback_manager::get()->add_callback(
            new service_impl_t<VolumeControlCallback>(
                VolumeControlCallback::Action::SetMute, 0.0f, targetMute));
        _snprintf_s(outBuf, _TRUNCATE, "OK muted=%d\n", targetMute ? 1 : 0);
        return std::string(outBuf);
    }
    return "ERR\n";
}

void controlServerMain() {
    WSADATA data{};
    if (WSAStartup(MAKEWORD(2, 2), &data) != 0) return;
    const HRESULT comResult = CoInitializeEx(nullptr, COINIT_MULTITHREADED);

    sockaddr_in address{};
    address.sin_family = AF_INET;
    address.sin_port = htons(kControlPort);
    inet_pton(AF_INET, "127.0.0.1", &address.sin_addr);

    SOCKET listener = INVALID_SOCKET;
    while (!g_stopping.load()) {
        listener = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        if (listener == INVALID_SOCKET) break;
        {
            std::lock_guard<std::mutex> guard(g_socketMutex);
            g_controlListenSocket = listener;
        }
        BOOL exclusive = TRUE;
        setsockopt(listener, SOL_SOCKET, SO_EXCLUSIVEADDRUSE,
            reinterpret_cast<const char*>(&exclusive), sizeof(exclusive));

        if (bind(listener, reinterpret_cast<sockaddr*>(&address), sizeof(address)) != SOCKET_ERROR &&
            listen(listener, 4) != SOCKET_ERROR) {
            break;
        }
        const int bindError = WSAGetLastError();
        closesocket(listener);
        listener = INVALID_SOCKET;
        {
            std::lock_guard<std::mutex> guard(g_socketMutex);
            g_controlListenSocket = INVALID_SOCKET;
        }
        if (bindError != WSAEADDRINUSE && bindError != WSAEACCES) break;
        std::this_thread::sleep_for(std::chrono::milliseconds(250));
    }
    if (listener == INVALID_SOCKET || g_stopping.load()) {
        if (listener != INVALID_SOCKET) closesocket(listener);
        {
            std::lock_guard<std::mutex> guard(g_socketMutex);
            g_controlListenSocket = INVALID_SOCKET;
        }
        WSACleanup();
        return;
    }

    while (!g_stopping.load()) {
        fd_set readSet;
        FD_ZERO(&readSet);
        FD_SET(listener, &readSet);
        timeval timeout{};
        timeout.tv_usec = 200000;
        const int ready = select(0, &readSet, nullptr, nullptr, &timeout);
        if (ready <= 0) continue;

        SOCKET client = accept(listener, nullptr, nullptr);
        if (client == INVALID_SOCKET) continue;

        DWORD ioTimeoutMs = 200;
        setsockopt(client, SOL_SOCKET, SO_RCVTIMEO,
            reinterpret_cast<const char*>(&ioTimeoutMs), sizeof(ioTimeoutMs));
        setsockopt(client, SOL_SOCKET, SO_SNDTIMEO,
            reinterpret_cast<const char*>(&ioTimeoutMs), sizeof(ioTimeoutMs));

        std::string req;
        req.reserve(256);
        char buf[512];
        while (!g_stopping.load() && req.size() < 512) {
            const int n = recv(client, buf, sizeof(buf), 0);
            if (n <= 0) break;
            req.append(buf, n);
            const size_t nl = req.find('\n');
            if (nl != std::string::npos) {
                const std::string reply = handleControlLine(req.substr(0, nl));
                sendAll(client, reply.data(), reply.size());
                break;
            }
        }
        shutdown(client, SD_BOTH);
        closesocket(client);
    }

    closesocket(listener);
    {
        std::lock_guard<std::mutex> guard(g_socketMutex);
        g_controlListenSocket = INVALID_SOCKET;
    }
    if (SUCCEEDED(comResult)) CoUninitialize();
    WSACleanup();
}

} // namespace

bool isBridgePath(const char* path) noexcept {
    return path != nullptr &&
        _strnicmp(path, kBridgePathPrefix, std::strlen(kBridgePathPrefix)) == 0;
}

bool extractSessionId(const char* path, std::string& sessionId) {
    sessionId.clear();
    if (!isBridgePath(path)) return false;
    const char* cursor = path + std::strlen(kBridgePathPrefix);
    while (*cursor && *cursor != '?' && *cursor != '#' && *cursor != '/') {
        sessionId.push_back(*cursor++);
        if (sessionId.size() > 128) return false;
    }
    return validSessionId(sessionId);
}

std::string makeBridgePath(const std::string& sessionId) {
    return std::string(kBridgePathPrefix) + sessionId;
}

bool getTrackDescriptor(const std::string& sessionId, TrackDescriptor& descriptor) {
    std::lock_guard<std::mutex> guard(g_tracksMutex);
    const auto found = g_tracks.find(sessionId);
    if (found == g_tracks.end()) return false;
    descriptor = found->second;
    return true;
}

void startServer() {
    if (g_serverThread.joinable()) return;
    g_stopping.store(false);
    g_bridgeEnabled.store(readBridgeEnabledFromDisk());
    g_pauseTimerThread = std::thread(pauseTimerMain);
    g_serverThread = std::thread(serverMain);
    g_controlThread = std::thread(controlServerMain);
}

void stopServer() {
    g_stopping.store(true);
    g_stateCv.notify_all();
    {
        std::lock_guard<std::mutex> guard(g_socketMutex);
        if (g_clientSocket != INVALID_SOCKET) shutdown(g_clientSocket, SD_BOTH);
        if (g_listenSocket != INVALID_SOCKET) shutdown(g_listenSocket, SD_BOTH);
        if (g_controlListenSocket != INVALID_SOCKET) shutdown(g_controlListenSocket, SD_BOTH);
    }
    if (g_serverThread.joinable()) g_serverThread.join();
    if (g_pauseTimerThread.joinable()) g_pauseTimerThread.join();
    if (g_controlThread.joinable()) g_controlThread.join();
}

} // namespace ncmbridge
