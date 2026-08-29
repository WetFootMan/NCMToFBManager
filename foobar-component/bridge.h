// SPDX-License-Identifier: GPL-3.0-only
#pragma once

#include "stdafx.h"

namespace ncmbridge {

constexpr unsigned short kWebSocketPort = 37391;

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
    double durationSeconds = 0;
    double startPositionSeconds = 0;
};

bool isBridgePath(const char* path) noexcept;
bool extractSessionId(const char* path, std::string& sessionId);
std::string makeBridgePath(const std::string& sessionId);
bool getTrackDescriptor(const std::string& sessionId, TrackDescriptor& descriptor);

void startServer();
void stopServer();

} // namespace ncmbridge
