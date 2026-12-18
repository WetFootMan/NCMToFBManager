// SPDX-License-Identifier: GPL-3.0-only
#pragma once

#include "stdafx.h"

namespace ncmbridge {

#ifndef NCM_BRIDGE_WEBSOCKET_PORT
#define NCM_BRIDGE_WEBSOCKET_PORT 37391
#endif
constexpr unsigned short kWebSocketPort = NCM_BRIDGE_WEBSOCKET_PORT;
constexpr unsigned short kControlPort = 37392;

// Public protocol marker shared with the BetterNCM plugin. This is not an
// authentication secret or a security boundary; the server is loopback-only.
constexpr char kProtocolMarker[] = "b541dc61f9af44f8ad7d32c84e87f51b";
constexpr char kBridgePathPrefix[] = "ncm-bridge://";

struct TrackDescriptor {
    std::string sessionId;
    std::string source;
    std::string format;
    std::string title;
    std::string artist;
    std::string album;
    std::string playId;
    std::string soundQuality;
    std::string destLevel;
    double durationSeconds = 0;
    double startPositionSeconds = 0;

    bool isMasterQuality() const noexcept {
        const bool soundMaster = _stricmp(soundQuality.c_str(), "jymaster") == 0;
        const bool destMaster = _stricmp(destLevel.c_str(), "jymaster") == 0;
        // A contradictory pair is treated as non-master. This keeps a stale
        // field from accidentally selecting the proprietary processing path.
        if (!soundQuality.empty() && !destLevel.empty()) {
            return soundMaster && destMaster;
        }
        return soundMaster || destMaster;
    }
};

bool isBridgePath(const char* path) noexcept;
bool extractSessionId(const char* path, std::string& sessionId);
std::string makeBridgePath(const std::string& sessionId);
bool getTrackDescriptor(const std::string& sessionId, TrackDescriptor& descriptor);

void startServer();
void stopServer();

} // namespace ncmbridge
