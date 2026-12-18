// SPDX-License-Identifier: GPL-3.0-only
#include "stdafx.h"
#include "bridge.h"
#include "diagnostics.h"

DECLARE_COMPONENT_VERSION(
    "FiosLivetube-NCMtoFB",
    "0.2.3",
    "Relays NetEase Cloud Music source URLs and one-way playback commands "
    "to foobar2000, where the original compressed stream is decoded. "
    "Supported jymaster sessions can use the locally installed NetEase "
    "Master AI processor at 192 kHz.\n\n"
    "GPL-3.0-only");

VALIDATE_COMPONENT_FILENAME("foo_ncm_pcm_bridge.dll");
FOOBAR2000_IMPLEMENT_CFG_VAR_DOWNGRADE;

namespace {

class bridgeLifecycle : public initquit {
public:
    void on_init() override {
        ncmbridge::diagnostics::initLiveStateOnMainThread();
        ncmbridge::startServer();
    }
    void on_quit() override {
        ncmbridge::diagnostics::shutdown();
        ncmbridge::stopServer();
    }
};

static initquit_factory_t<bridgeLifecycle> g_lifecycleFactory;

} // namespace
