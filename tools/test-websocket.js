// SPDX-License-Identifier: GPL-3.0-only
"use strict";

const url = "ws://127.0.0.1:37391/ncm-foobar/v2?token=b541dc61f9af44f8ad7d32c84e87f51b";
const source = process.argv[2] || "";
const sessionId = `test${Date.now().toString(36)}`;
const ws = new WebSocket(url);
let finished = false;

function encodeFields(fields) {
  return fields.map(value => encodeURIComponent(String(value ?? ""))).join("\t");
}

function send(...fields) {
  ws.send(encodeFields(fields));
  console.log("sent", fields[0]);
}

function finish(code, message) {
  if (finished) return;
  finished = true;
  clearTimeout(timeout);
  if (message) console.log(message);
  if (ws.readyState === WebSocket.OPEN) ws.close(1000, "test-complete");
  setTimeout(() => process.exit(code), 50);
}

const timeout = setTimeout(() => finish(2, "timeout"), 15000);

ws.addEventListener("open", () => {
  send("HELLO", "2", "source-stream-control-test");
  if (!source) {
    finish(0, "websocket-v2-handshake-ok");
    return;
  }

  console.log("exercising source", source);
  send("LOAD", sessionId, source, "", "协议测试", "", "", "0", "test");
  send("PLAY", sessionId, "0");

  // First pause is resumed inside the hold window and must not release output.
  setTimeout(() => send("PAUSE", sessionId, "500", "1500"), 500);
  setTimeout(() => send("PLAY", sessionId, "900"), 900);

  // Second pause is allowed to expire, then PLAY must reopen at the saved point.
  setTimeout(() => send("PAUSE", sessionId, "1400", "1500"), 1400);
  setTimeout(() => send("PLAY", sessionId, "1400"), 3200);
  setTimeout(() => {
    send("CLEAR", sessionId);
    finish(0, "websocket-v2-state-sequence-sent");
  }, 4000);
});

ws.addEventListener("error", error => {
  console.error("websocket-error", error.message || error.type);
  finish(1);
});

ws.addEventListener("close", event => {
  if (!finished) finish(event.wasClean ? 0 : 1, `closed code=${event.code}`);
});
