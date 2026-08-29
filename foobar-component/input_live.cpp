// SPDX-License-Identifier: GPL-3.0-only
#include "stdafx.h"
#include "bridge.h"

class input_ncm_pcm_bridge final : public input_stubs {
public:
    void open(service_ptr_t<file>, const char* path, t_input_open_reason reason,
              abort_callback&) {
        if (reason == input_open_info_write) throw exception_tagging_unsupported();
        if (stricmp_utf8(path, "ncm-pcm://live") != 0) throw exception_io_unsupported_format();
    }

    void get_info(file_info& info, abort_callback&) {
        info.info_set_int("samplerate", ncmbridge::kSampleRate);
        info.info_set_int("channels", ncmbridge::kChannels);
        info.info_set_int("bitspersample", ncmbridge::kBitsPerSample);
        info.info_set("encoding", "lossless PCM relay");
        info.info_set_bitrate(
            ncmbridge::kBitsPerSample * ncmbridge::kChannels * ncmbridge::kSampleRate / 1000);
        info.meta_set("title", "NetEase Cloud Music live PCM");
        info.meta_set("artist", "NCM foobar2000 PCM Bridge");
    }

    t_filestats2 get_stats2(unsigned, abort_callback&) { return filestats2_invalid; }
    t_filestats get_file_stats(abort_callback&) { return filestats_invalid; }

    void decode_initialize(unsigned, abort_callback&) { ncmbridge::pcmQueue().reset(); }

    bool decode_run(audio_chunk& chunk, abort_callback& abort) {
        std::vector<uint8_t> packet;
        if (!ncmbridge::pcmQueue().pop(packet, abort)) return false;
        chunk.set_data_fixedpoint(packet.data(), packet.size(),
            ncmbridge::kSampleRate, ncmbridge::kChannels,
            ncmbridge::kBitsPerSample,
            audio_chunk::g_guess_channel_config(ncmbridge::kChannels));
        return true;
    }

    void decode_seek(double, abort_callback&) { throw exception_io_object_not_seekable(); }
    bool decode_can_seek() { return false; }
    bool decode_get_dynamic_info(file_info&, double&) { return false; }
    bool decode_get_dynamic_info_track(file_info&, double&) { return false; }
    void decode_on_idle(abort_callback&) {}
    void retag(const file_info&, abort_callback&) { throw exception_tagging_unsupported(); }
    void remove_tags(abort_callback&) { throw exception_tagging_unsupported(); }

    static bool g_is_our_content_type(const char*) { return false; }
    static bool g_is_our_path(const char* path, const char*) {
        return path != nullptr && stricmp_utf8(path, "ncm-pcm://live") == 0;
    }
    static const char* g_get_name() { return "NCM live PCM bridge"; }
    static const GUID g_get_guid() {
        static const GUID guid = {0xf99d8b95, 0xf897, 0x4a95,
            {0xb4, 0xc4, 0x67, 0xe9, 0x1d, 0x76, 0xd8, 0xc4}};
        return guid;
    }
};

static input_singletrack_factory_t<input_ncm_pcm_bridge> g_inputFactory;
