# Contributing

欢迎提交 issue 和 pull request。提交代码前请：

1. 说明网易云音乐、BetterNCM、foobar2000 和 Windows 版本。
2. 不要提交网易云账号、Cookie、完整签名音频 URL、下载内容、SDK 文件或构建产物。
3. 运行 `scripts/build.ps1`，并确认 Release x64 构建成功。
4. 运行 JavaScript 语法检查：`node --check betterncm-plugin/main.js` 和 `node --check tools/test-websocket.js`。
5. 若改动 v2 协议或播放状态机，请说明 LOAD/PLAY/PAUSE/SEEK/STOP/CLEAR 的复现序列；有条件时用一个无隐私内容的本地音频文件运行 `node tools/test-websocket.js <path>`。
6. 保留源文件中的 `SPDX-License-Identifier: GPL-3.0-only` 声明。

音频连续性问题请注明触发操作、两次操作之间的时间、foobar2000 输出模式与缓冲设置，以及问题发生时是否处于暂停 5 秒保持窗口。请勿公开包含账号参数的完整在线音频地址。
