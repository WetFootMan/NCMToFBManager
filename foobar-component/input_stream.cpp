// SPDX-License-Identifier: GPL-3.0-only
#include "stdafx.h"
#include "bridge.h"

class input_ncm_stream_bridge final : public input_stubs {
public:
    void open(service_ptr_t<file>, const char* path, t_input_open_reason reason,
              abort_callback&) {
        if (reason == input_open_info_write) throw exception_tagging_unsupported();
        if (!ncmbridge::extractSessionId(path, m_sessionId) ||
            !ncmbridge::getTrackDescriptor(m_sessionId, m_descriptor)) {
            throw exception_io_unsupported_format();
        }
    }

    void get_info(file_info& info, abort_callback&) {
        if (!m_descriptor.title.empty()) info.meta_set("title", m_descriptor.title.c_str());
        if (!m_descriptor.artist.empty()) info.meta_set("artist", m_descriptor.artist.c_str());
        if (!m_descriptor.album.empty()) info.meta_set("album", m_descriptor.album.c_str());
        if (!m_descriptor.format.empty()) info.info_set("codec", m_descriptor.format.c_str());
        info.info_set("encoding", "NetEase source decoded by foobar2000");
        if (m_descriptor.durationSeconds > 0) info.set_length(m_descriptor.durationSeconds);
    }

    t_filestats2 get_stats2(unsigned, abort_callback&) { return filestats2_invalid; }
    t_filestats get_file_stats(abort_callback&) { return filestats_invalid; }

    void decode_initialize(unsigned flags, abort_callback& abort) {
        // Refresh the descriptor so a resume-after-release position written
        // immediately before playback starts is not lost to an earlier info read.
        ncmbridge::TrackDescriptor latest;
        if (ncmbridge::getTrackDescriptor(m_sessionId, latest)) m_descriptor = std::move(latest);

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
            }
        } else {
            filesystem::g_open_read(m_sourceFile, m_descriptor.source.c_str(), abort);
        }

        input_entry::g_open_for_decoding(
            m_decoder, m_sourceFile, decoderPath, abort, isHttp);
        m_decoder->initialize(0, flags, abort);
        if (m_descriptor.startPositionSeconds > 0 && m_decoder->can_seek()) {
            m_decoder->seek(m_descriptor.startPositionSeconds, abort);
            pfc::string8 message;
            message << "NCM Bridge v2: decoder seek for session "
                    << m_sessionId.c_str() << " to "
                    << pfc::format_float(m_descriptor.startPositionSeconds, 0, 3) << " s";
            console::print(message);
        }
    }

    bool decode_run(audio_chunk& chunk, abort_callback& abort) {
        return m_decoder.is_valid() && m_decoder->run(chunk, abort);
    }

    void decode_seek(double seconds, abort_callback& abort) {
        if (!m_decoder.is_valid() || !m_decoder->can_seek()) {
            throw exception_io_object_not_seekable();
        }
        m_decoder->seek(seconds, abort);
    }

    bool decode_can_seek() {
        return m_decoder.is_valid() && m_decoder->can_seek();
    }

    bool decode_get_dynamic_info(file_info& info, double& delta) {
        return m_decoder.is_valid() && m_decoder->get_dynamic_info(info, delta);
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
};

static input_singletrack_factory_t<input_ncm_stream_bridge> g_inputFactory;
