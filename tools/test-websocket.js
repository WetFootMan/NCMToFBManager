// SPDX-License-Identifier: GPL-3.0-only
"use strict";

const url = "ws://127.0.0.1:37391/ncm-foobar/v1?token=b541dc61f9af44f8ad7d32c84e87f51b";
const ws = new WebSocket(url);
const timeout = setTimeout(() => {
  console.error("timeout");
  process.exit(2);
}, 10000);

ws.addEventListener("open", async () => {
  const silence20ms = new ArrayBuffer(960 * 2 * 2);
  for (let i = 0; i < 50; i++) {
    ws.send(silence20ms);
    await new Promise(resolve => setTimeout(resolve, 20));
  }
  clearTimeout(timeout);
  console.log("websocket-ok frames=50 bytes=192000");
  ws.close(1000, "test-complete");
});

ws.addEventListener("error", error => {
  clearTimeout(timeout);
  console.error("websocket-error", error.message || error.type);
  process.exit(1);
});

ws.addEventListener("close", () => setTimeout(() => process.exit(0), 50));
