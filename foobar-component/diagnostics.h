// SPDX-License-Identifier: GPL-3.0-only
#pragma once

#include "stdafx.h"

#include <initializer_list>

namespace ncmbridge::diagnostics {

struct Metric {
    const char* name;
    double value;
};

// Diagnostics are opt-in. The capture script creates a fixed marker under
// %LOCALAPPDATA%; marker contents are deliberately ignored so they cannot
// redirect component output to an arbitrary path.
bool captureActive() noexcept;

// Called by the loopback server's timed wait so a capture can acknowledge the
// marker even when no playback callback happens at that exact moment.
void poll() noexcept;

bool logEvent(const char* category, const char* event,
              const std::string& sessionId = {},
              std::initializer_list<Metric> metrics = {},
              const std::string& detail = {}) noexcept;

class AudioTimeline {
public:
    AudioTimeline(const char* stage, bool analyzeSignal) noexcept;

    void reset(const std::string& sessionId) noexcept;
    void noteChunk(const audio_chunk& chunk) noexcept;
    void end(const char* reason) noexcept;

private:
    void beginWindow(const audio_chunk& chunk, int64_t qpc) noexcept;
    void addChunk(const audio_chunk& chunk, int64_t qpc) noexcept;
    void emitWindow(int64_t qpc) noexcept;

    const char* m_stage;
    bool m_analyzeSignal;
    bool m_capturing = false;
    std::string m_sessionId;
    int64_t m_frequency = 0;
    int64_t m_windowStartQpc = 0;
    int64_t m_previousQpc = 0;
    double m_previousChunkMs = 0;
    uint64_t m_chunkCount = 0;
    uint64_t m_valueCount = 0;
    uint64_t m_nearZeroCount = 0;
    double m_audioMs = 0;
    double m_maxGapMs = 0;
    double m_maxGapExcessMs = 0;
    double m_peak = 0;
    double m_squareSum = 0;
};

// Called from component shutdown on foobar2000's main thread.
void shutdown() noexcept;

} // namespace ncmbridge::diagnostics
