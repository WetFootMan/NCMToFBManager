// SPDX-License-Identifier: GPL-3.0-only
#pragma once

#include "stdafx.h"

namespace ncmbridge {

constexpr unsigned kSampleRate = 48000;
constexpr unsigned kChannels = 2;
constexpr unsigned kBitsPerSample = 16;
constexpr size_t kBytesPerFrame = kChannels * (kBitsPerSample / 8);
constexpr unsigned short kWebSocketPort = 37391;

// Public protocol marker shared with the BetterNCM plugin. This is not an
// authentication secret or a security boundary; the server is loopback-only.
constexpr char kProtocolMarker[] = "b541dc61f9af44f8ad7d32c84e87f51b";

class PcmQueue final {
public:
    void push(const uint8_t* data, size_t bytes);
    bool pop(std::vector<uint8_t>& out, abort_callback& abort);
    void reset();
    void setClientConnected(bool connected);
    bool clientConnected() const noexcept;
    uint64_t packetsReceived() const noexcept;
    uint64_t packetsDropped() const noexcept;

private:
    mutable std::mutex m_mutex;
    std::condition_variable m_cv;
    std::deque<std::vector<uint8_t>> m_packets;
    size_t m_queuedBytes = 0;
    bool m_prefilled = false;
    std::atomic<bool> m_connected{false};
    std::atomic<uint64_t> m_received{0};
    std::atomic<uint64_t> m_dropped{0};
};

PcmQueue& pcmQueue();
void startServer();
void stopServer();

} // namespace ncmbridge
