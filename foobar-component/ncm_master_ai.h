// SPDX-License-Identifier: GPL-3.0-only
#pragma once

#include "stdafx.h"

namespace ncmbridge {

// Thin, version-locked adapter around NetEase's locally installed Master AI
// processor. No NetEase binary or model is distributed with this component.
class MasterAiProcessor final {
public:
    enum class PullResult {
        Output,
        Empty,
        Finished,
        Error,
    };

    static std::unique_ptr<MasterAiProcessor> create(std::string& reason);
    ~MasterAiProcessor();

    MasterAiProcessor(const MasterAiProcessor&) = delete;
    MasterAiProcessor& operator=(const MasterAiProcessor&) = delete;

    bool reset(std::string& reason);
    bool push(const float* interleavedSamples, size_t valueCount, std::string& reason);
    bool finish(std::string& reason);
    PullResult pull(std::vector<float>& output, std::string& reason);

    static constexpr unsigned sampleRate() noexcept { return 192000; }
    static constexpr unsigned channels() noexcept { return 2; }

private:
    MasterAiProcessor() = default;
    bool initialize(std::string& reason);

    HMODULE m_aiModule = nullptr;
    void* m_object = nullptr;
    bool m_finishSent = false;
    bool m_finished = false;
    std::vector<float> m_pullBuffer;
};

} // namespace ncmbridge
