# Contributing

欢迎提交 issue 和 pull request。提交代码前请：

1. 说明网易云音乐、BetterNCM、foobar2000 和 Windows 版本。
2. 不要提交网易云账号、Cookie、下载内容、SDK 文件或构建产物。
3. 运行 `scripts/build.ps1`，并确认 Release x64 构建成功。
4. 运行可用的 JavaScript 语法检查；如安装了 Node.js，可执行 `node --check betterncm-plugin/main.js`。
5. 保留源文件中的 `SPDX-License-Identifier: GPL-3.0-only` 声明。

音频连续性问题请同时附上插件“源回调速率”和“传输统计”，并注明 foobar2000 输出模式、缓冲设置与声卡。
