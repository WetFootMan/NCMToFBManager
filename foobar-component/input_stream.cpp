// SPDX-License-Identifier: GPL-3.0-only
#include "stdafx.h"
#include "bridge.h"
#include "diagnostics.h"
#include "ncm_master_ai.h"

class input_ncm_stream_bridge final : public input_stubs {
public:
    void open(service_ptr_t<file>, const char* path, t_input_open_reason reason,
              abort_callback&) {
        if (reason == input_open_info_write) throw exception_tagging_unsupported();
        if (!ncmbridge::extractSessionId(path, m_sessionId) ||
            !ncmbridge::getTrackDescriptor(m_sessionId, m_descriptor)) {
            throw exception_io_unsupported_format();
        }
        m_decodeTimeline.reset(m_sessionId);
    }

    void get_info(file_info& info, abort_callback& abort) {
        ensureDecoderOpen(abort);

        // The bridge path is only a control indirection. Technical fields must
        // come from the decoder that actually opened the NetEase source; using
        // the format string supplied by NetEase would merely label the item and
        // leaves bitrate, sample rate, channel layout and bit depth unknown.
        file_info_impl sourceInfo;
        m_decoder->get_info(0, sourceInfo, abort);
        info.copy(sourceInfo);

        if (!m_descriptor.title.empty()) info.meta_set("title", m_descriptor.title.c_str());
        if (!m_descriptor.artist.empty()) info.meta_set("artist", m_descriptor.artist.c_str());
        if (!m_descriptor.album.empty()) info.meta_set("album", m_descriptor.album.c_str());
        if (info.info_find("codec") == SIZE_MAX && !m_descriptor.format.empty()) {
            info.info_set("codec", m_descriptor.format.c_str());
        }
        if (info.get_length() <= 0 && m_descriptor.durationSeconds > 0) {
            info.set_length(m_descriptor.durationSeconds);
        }

        m_infoSampleRate = static_cast<unsigned>(
            std::max<t_int64>(0, info.info_get_int("samplerate")));
    }

    t_filestats2 get_stats2(unsigned, abort_callback&) { return filestats2_invalid; }
    t_filestats get_file_stats(abort_callback&) { return filestats_invalid; }

    void decode_initialize(unsigned flags, abort_callback& abort) {
        // Refresh the descriptor so a resume-after-release position written
        // immediately before playback starts is not lost to an earlier info read.
        ncmbridge::TrackDescriptor latest;
        if (ncmbridge::getTrackDescriptor(m_sessionId, latest)) m_descriptor = std::move(latest);

        ensureDecoderOpen(abort);
        m_decoder->initialize(0, flags, abort);
        m_loggedPcmFormat = false;
        m_emitPcmFormat = false;
        m_pcmSampleRate = 0;
        m_pcmChannels = 0;
        m_pcmChannelMask = 0;
        m_restoreSourceCodec = false;
        resetMasterPipeline();
        if (m_descriptor.startPositionSeconds > 0 && m_decoder->can_seek()) {
            m_decoder->seek(m_descriptor.startPositionSeconds, abort);
            pfc::string8 message;
            message << "NCM Bridge v2: decoder seek for session "
                    << m_sessionId.c_str() << " to "
                    << pfc::format_float(m_descriptor.startPositionSeconds, 0, 3) << " s";
            console::print(message);
        }
        m_masterBaseSeconds = m_descriptor.startPositionSeconds;
        m_decodeTimeline.reset(m_sessionId);
        ncmbridge::diagnostics::logEvent("decoder", "initialize", m_sessionId,
            {{"start_seconds", m_descriptor.startPositionSeconds}});
        if (m_descriptor.isMasterQuality()) {
            std::string reason;
            m_master = ncmbridge::MasterAiProcessor::create(reason);
            if (m_master) {
                m_masterActive = true;
                pfc::string8 message;
                message << "NCM Bridge v2: enabled NetEase Master AI for session "
                        << m_sessionId.c_str() << " (192000 Hz, stereo)";
                console::print(message);
            } else {
                logMasterFallback(reason);
            }
        }
    }

    bool decode_run(audio_chunk& chunk, abort_callback& abort) {
        const bool result = m_masterActive
            ? decodeRunMaster(chunk, abort) : decodeRunSource(chunk, abort);
        if (result) m_decodeTimeline.noteChunk(chunk);
        else m_decodeTimeline.end("decoder_eof");
        return result;
    }

    void decode_seek(double seconds, abort_callback& abort) {
        if (!m_decoder.is_valid() || !m_decoder->can_seek()) {
            throw exception_io_object_not_seekable();
        }
        m_decoder->seek(seconds, abort);
        ncmbridge::diagnostics::logEvent("decoder", "seek", m_sessionId,
            {{"seconds", seconds}});
        if (m_masterActive) {
            clearMasterBuffers();
            m_masterBaseSeconds = seconds;
            std::string reason;
            if (!m_master->reset(reason)) {
                fallbackToSource(abort, reason, seconds);
            }
        }
    }

    bool decode_can_seek() {
        return m_decoder.is_valid() && m_decoder->can_seek();
    }

    bool decode_get_dynamic_info(file_info& info, double& delta) {
        bool changed = m_decoder.is_valid() && m_decoder->get_dynamic_info(info, delta);
        // A source decoder can publish another dynamic-info update after our
        // first output chunk. Reapply the format actually sent downstream so
        // a late 44.1 kHz FLAC update cannot overwrite a 192 kHz Master stream
        // in foobar2000's status display.
        if (m_emitPcmFormat || (changed && m_loggedPcmFormat)) {
            m_emitPcmFormat = false;
            info.info_set_int("samplerate", m_pcmSampleRate);
            info.info_set_channels_ex(m_pcmChannels, m_pcmChannelMask);
            if (m_pcmIsMaster) {
                info.info_set("codec", "NetEase AI Master (FLAC source)");
                info.info_set_int("bitspersample", 32);
            } else if (m_restoreSourceCodec && !m_descriptor.format.empty()) {
                info.info_set("codec", m_descriptor.format.c_str());
                m_restoreSourceCodec = false;
            }
            changed = true;
        }
        return changed;
    }

    bool decode_get_dynamic_info_track(file_info& info, double& delta) {
        return m_decoder.is_valid() && m_decoder->get_dynamic_info_track(info, delta);
    }

    void decode_on_idle(abort_callback& abort) {
        if (m_decoder.is_valid()) m_decoder->on_idle(abort);
    }

    void retag(const file_info&, abort_callback&) { throw exception_tagging_unsupported(); }
    void remove_tags(abort_callback&) { throw exception_tagging_unsupported(); }

    static bool g_is_our_content_type(const char*) { return false; }
    static bool g_is_our_path(const char* path, const char*) {
        return ncmbridge::isBridgePath(path);
    }
    static const char* g_get_name() { return "NetEase source stream bridge"; }
    static const GUID g_get_guid() {
        static const GUID guid = {0xf99d8b95, 0xf897, 0x4a95,
            {0xb4, 0xc4, 0x67, 0xe9, 0x1d, 0x76, 0xd8, 0xc4}};
        return guid;
    }

private:
    static constexpr size_t kMasterBlockFrames = 4096;
    static constexpr size_t kMasterBlockValues =
        kMasterBlockFrames * ncmbridge::MasterAiProcessor::channels();

    bool decodeRunSource(audio_chunk& chunk, abort_callback& abort) {
        const bool result = m_decoder.is_valid() && m_decoder->run(chunk, abort);
        if (result) notePcmFormat(chunk, false);
        return result;
    }

    bool decodeRunMaster(audio_chunk& output, abort_callback& abort) {
        for (size_t iteration = 0; iteration < 4096; ++iteration) {
            abort.check();
            if (popMasterOutput(output)) return true;
            if (m_masterFinished) return false;

            std::string reason;
            if (m_masterFinalized) {
                if (!drainMasterOutput(reason)) {
                    return fallbackAndRunSource(output, abort, reason);
                }
                if (popMasterOutput(output)) return true;
                if (m_masterFinished) return false;
                if (++m_emptyPullsAfterFinish > 64) {
                    return fallbackAndRunSource(output, abort,
                        "NetEase AI did not finish draining");
                }
                continue;
            }

            audio_chunk_impl sourceChunk;
            if (m_decoder->run(sourceChunk, abort)) {
                if (!appendSourceChunk(sourceChunk, abort, reason)) {
                    return fallbackAndRunSource(output, abort, reason);
                }
                continue;
            }
            if (!finalizeMaster(abort, reason)) {
                return fallbackAndRunSource(output, abort, reason);
            }
        }
        return fallbackAndRunSource(output, abort,
            "NetEase AI warm-up exceeded its safety limit");
    }

    bool appendSourceChunk(const audio_chunk& source, abort_callback& abort,
                           std::string& reason) {
        if (source.get_sample_count() == 0) return true;
        if (!source.is_spec_valid() || source.get_channels() !=
                ncmbridge::MasterAiProcessor::channels()) {
            reason = "Master AI requires a valid stereo source";
            return false;
        }
        const unsigned sourceRate = source.get_srate();
        if (m_masterSourceRate == 0) {
            m_masterSourceRate = sourceRate;
            if (sourceRate != ncmbridge::MasterAiProcessor::sampleRate() &&
                !resampler_entry::g_create(m_resampler, sourceRate,
                    ncmbridge::MasterAiProcessor::sampleRate(), 1.0f)) {
                reason = "foobar2000 could not create a 192 kHz resampler";
                return false;
            }
        } else if (sourceRate != m_masterSourceRate) {
            reason = "source sample rate changed during Master processing";
            return false;
        }

        if (sourceRate == ncmbridge::MasterAiProcessor::sampleRate()) {
            if (!appendMasterPcm(source, reason)) return false;
        } else {
            dsp_chunk_list_impl chunks;
            chunks.add_chunk(&source);
            m_resampler->run_abortable(&chunks, dsp_track_t(), 0, abort);
            for (t_size index = 0; index < chunks.get_count(); ++index) {
                if (!appendMasterPcm(*chunks.get_item(index), reason)) return false;
            }
        }
        return pushReadyMasterBlocks(reason);
    }

    bool appendMasterPcm(const audio_chunk& chunk, std::string& reason) {
        if (!chunk.is_spec_valid() ||
            chunk.get_srate() != ncmbridge::MasterAiProcessor::sampleRate() ||
            chunk.get_channels() != ncmbridge::MasterAiProcessor::channels()) {
            reason = "foobar2000 resampler returned an unexpected PCM format";
            return false;
        }
        const size_t values = chunk.get_used_size();
        const audio_sample* data = chunk.get_data();
        m_masterInput.reserve(m_masterInput.size() + values);
        for (size_t index = 0; index < values; ++index) {
            m_masterInput.push_back(static_cast<float>(data[index]));
        }
        return true;
    }

    bool pushReadyMasterBlocks(std::string& reason) {
        while (m_masterInput.size() - m_masterInputOffset >= kMasterBlockValues) {
            if (!m_master->push(m_masterInput.data() + m_masterInputOffset,
                    kMasterBlockValues, reason)) return false;
            m_masterInputOffset += kMasterBlockValues;
            if (!drainMasterOutput(reason)) return false;
        }
        compactMasterInput();
        return true;
    }

    bool drainMasterOutput(std::string& reason) {
        for (size_t iteration = 0; iteration < 4096; ++iteration) {
            std::vector<float> samples;
            const auto result = m_master->pull(samples, reason);
            if (result == ncmbridge::MasterAiProcessor::PullResult::Output) {
                if (samples.empty() || samples.size() %
                        ncmbridge::MasterAiProcessor::channels() != 0) {
                    reason = "NetEase AI produced a misaligned PCM block";
                    return false;
                }
                m_masterOutput.emplace_back(std::move(samples));
                continue;
            }
            if (result == ncmbridge::MasterAiProcessor::PullResult::Finished) {
                m_masterFinished = true;
                return true;
            }
            return result == ncmbridge::MasterAiProcessor::PullResult::Empty;
        }
        reason = "NetEase AI output drain exceeded its safety limit";
        return false;
    }

    bool finalizeMaster(abort_callback& abort, std::string& reason) {
        if (m_resampler.is_valid()) {
            dsp_chunk_list_impl tail;
            m_resampler->run_abortable(
                &tail, dsp_track_t(), dsp::END_OF_TRACK, abort);
            for (t_size index = 0; index < tail.get_count(); ++index) {
                if (!appendMasterPcm(*tail.get_item(index), reason)) return false;
            }
        }
        if (!pushReadyMasterBlocks(reason)) return false;
        const size_t remaining = m_masterInput.size() - m_masterInputOffset;
        if (remaining > 0) {
            if (remaining % ncmbridge::MasterAiProcessor::channels() != 0 ||
                !m_master->push(m_masterInput.data() + m_masterInputOffset,
                    remaining, reason)) return false;
            m_masterInputOffset += remaining;
            if (!drainMasterOutput(reason)) return false;
        }
        compactMasterInput();
        if (!m_master->finish(reason) || !drainMasterOutput(reason)) return false;
        m_masterFinalized = true;
        return true;
    }

    bool popMasterOutput(audio_chunk& chunk) {
        if (m_masterOutput.empty()) return false;
        std::vector<float> samples = std::move(m_masterOutput.front());
        m_masterOutput.pop_front();
        const size_t frames = samples.size() /
            ncmbridge::MasterAiProcessor::channels();
        chunk.set_data_32(samples.data(), frames,
            ncmbridge::MasterAiProcessor::channels(),
            ncmbridge::MasterAiProcessor::sampleRate());
        m_masterOutputFrames += frames;
        notePcmFormat(chunk, true);
        return true;
    }

    void compactMasterInput() {
        if (m_masterInputOffset == 0) return;
        if (m_masterInputOffset == m_masterInput.size()) {
            m_masterInput.clear();
            m_masterInputOffset = 0;
        } else if (m_masterInputOffset >= 64 * 1024) {
            m_masterInput.erase(m_masterInput.begin(),
                m_masterInput.begin() + m_masterInputOffset);
            m_masterInputOffset = 0;
        }
    }

    void notePcmFormat(const audio_chunk& chunk, bool master) {
        if (m_loggedPcmFormat || chunk.get_sample_count() == 0 ||
            !chunk.is_spec_valid()) return;
        m_loggedPcmFormat = true;
        m_emitPcmFormat = true;
        m_pcmIsMaster = master;
        m_pcmSampleRate = chunk.get_srate();
        m_pcmChannels = chunk.get_channels();
        m_pcmChannelMask = chunk.get_channel_config();

        pfc::string8 message;
        message << "NCM Bridge v2: decoded PCM format for session "
                << m_sessionId.c_str() << ": " << m_pcmSampleRate
                << " Hz, " << m_pcmChannels << " channels, mask 0x"
                << pfc::format_hex(m_pcmChannelMask);
        if (master) message << " (NetEase Master AI)";
        else if (m_infoSampleRate > 0 && m_infoSampleRate != m_pcmSampleRate) {
            message << " (source info reported " << m_infoSampleRate << " Hz)";
        }
        console::print(message);
    }

    bool fallbackAndRunSource(audio_chunk& output, abort_callback& abort,
                              const std::string& reason) {
        fallbackToSource(abort, reason,
            m_masterBaseSeconds + static_cast<double>(m_masterOutputFrames) /
                ncmbridge::MasterAiProcessor::sampleRate());
        return decodeRunSource(output, abort);
    }

    void fallbackToSource(abort_callback& abort, const std::string& reason,
                          double logicalPosition) {
        if (m_decoder.is_valid() && m_decoder->can_seek()) {
            m_decoder->seek(std::max(0.0, logicalPosition), abort);
        }
        const bool emittedMaster = m_loggedPcmFormat && m_pcmIsMaster;
        resetMasterPipeline();
        m_loggedPcmFormat = false;
        m_emitPcmFormat = false;
        m_pcmIsMaster = false;
        m_restoreSourceCodec = emittedMaster;
        logMasterFallback(reason);
    }

    void logMasterFallback(const std::string& reason) const {
        pfc::string8 message;
        message << "NCM Bridge v2: Master AI unavailable for session "
                << m_sessionId.c_str() << "; using original source";
        if (!reason.empty()) message << " (" << reason.c_str() << ")";
        console::print(message);
    }

    void clearMasterBuffers() {
        if (m_resampler.is_valid()) m_resampler->flush();
        m_resampler.release();
        m_masterInput.clear();
        m_masterInputOffset = 0;
        m_masterOutput.clear();
        m_masterSourceRate = 0;
        m_masterOutputFrames = 0;
        m_masterFinalized = false;
        m_masterFinished = false;
        m_emptyPullsAfterFinish = 0;
        m_loggedPcmFormat = false;
        m_emitPcmFormat = false;
        m_pcmIsMaster = false;
    }

    void resetMasterPipeline() {
        clearMasterBuffers();
        m_master.reset();
        m_masterActive = false;
    }

    void ensureDecoderOpen(abort_callback& abort) {
        if (m_decoder.is_valid()) return;

        const bool isHttp = starts_with_i(m_descriptor.source.c_str(), "http://") ||
            starts_with_i(m_descriptor.source.c_str(), "https://");
        pfc::string8 decoderHint;
        const char* decoderPath = m_descriptor.source.c_str();

        // NetEase CDN URLs carry a signed query string. Letting the input
        // registry inspect that whole URL makes an otherwise valid `.m4a?...`
        // path miss the MP4/AAC decoder. Open the HTTP resource first, then
        // select the decoder with a clean extension-only hint. The returned
        // foobar2000 HTTP file remains seekable through Range requests.
        if (isHttp) {
            auto request = http_client::get()->create_request("GET");
            m_sourceFile = request->run(m_descriptor.source.c_str(), abort);
            if (validDecoderExtension(m_descriptor.format)) {
                decoderHint << "ncm-stream." << m_descriptor.format.c_str();
                decoderPath = decoderHint.c_str();

                // NetEase can serve FLAC resources with the misleading
                // Content-Type "audio/mpeg". The generic SDK opener tries that
                // MIME type before the clean path hint; depending on the
                // FLAC's leading bytes, the MP3 input either falls back or
                // reports a corrupted file immediately. Select candidates by
                // the validated extension only while keeping foobar2000's
                // seekable HTTP file. If no format was reported, retain the
                // generic SDK fallback below instead of guessing a decoder.
                pfc::list_t<input_entry::ptr> decoderEntries;
                if (!input_entry::g_find_inputs_by_path(
                        decoderEntries, decoderPath, true)) {
                    throw exception_io_unsupported_format();
                }
                m_decoder ^= input_entry::g_open_from_list(
                    decoderEntries, input_decoder::class_guid, m_sourceFile,
                    decoderPath, nullptr, abort);
                return;
            }
        } else {
            filesystem::g_open_read(m_sourceFile, m_descriptor.source.c_str(), abort);
        }

        input_entry::g_open_for_decoding(
            m_decoder, m_sourceFile, decoderPath, abort, isHttp);
    }

    static bool starts_with_i(const char* value, const char* prefix) {
        if (value == nullptr || prefix == nullptr) return false;
        const size_t length = std::strlen(prefix);
        return _strnicmp(value, prefix, length) == 0;
    }

    static bool validDecoderExtension(const std::string& value) {
        if (value.empty() || value.size() > 12) return false;
        return std::all_of(value.begin(), value.end(), [](unsigned char c) {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                (c >= '0' && c <= '9');
        });
    }

    std::string m_sessionId;
    ncmbridge::TrackDescriptor m_descriptor;
    service_ptr_t<file> m_sourceFile;
    service_ptr_t<input_decoder> m_decoder;
    unsigned m_infoSampleRate = 0;
    bool m_loggedPcmFormat = false;
    bool m_emitPcmFormat = false;
    bool m_pcmIsMaster = false;
    bool m_restoreSourceCodec = false;
    unsigned m_pcmSampleRate = 0;
    unsigned m_pcmChannels = 0;
    unsigned m_pcmChannelMask = 0;
    std::unique_ptr<ncmbridge::MasterAiProcessor> m_master;
    service_ptr_t<dsp> m_resampler;
    std::vector<float> m_masterInput;
    size_t m_masterInputOffset = 0;
    std::deque<std::vector<float>> m_masterOutput;
    unsigned m_masterSourceRate = 0;
    uint64_t m_masterOutputFrames = 0;
    double m_masterBaseSeconds = 0;
    size_t m_emptyPullsAfterFinish = 0;
    bool m_masterActive = false;
    bool m_masterFinalized = false;
    bool m_masterFinished = false;
    ncmbridge::diagnostics::AudioTimeline m_decodeTimeline{"decoder", false};
};

static input_singletrack_factory_t<input_ncm_stream_bridge> g_inputFactory;
