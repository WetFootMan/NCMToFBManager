// SPDX-License-Identifier: GPL-3.0-only
#include "stdafx.h"
#include "bridge.h"

DECLARE_COMPONENT_VERSION(
    "FiosLivetube-NCMtoFB",
    "0.1.0",
    "One-way 48 kHz / 16-bit / stereo PCM relay from NetEase Cloud Music "
    "to the foobar2000 playback engine.\n\nGPL-3.0-only");

VALIDATE_COMPONENT_FILENAME("foo_ncm_pcm_bridge.dll");
FOOBAR2000_IMPLEMENT_CFG_VAR_DOWNGRADE;

namespace {

class bridgeLifecycle : public initquit {
public:
    void on_init() override { ncmbridge::startServer(); }
    void on_quit() override { ncmbridge::stopServer(); }
};

static initquit_factory_t<bridgeLifecycle> g_lifecycleFactory;

} // namespace
