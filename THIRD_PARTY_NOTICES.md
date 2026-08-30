# Third-party notices

## InfLink-rs

The BetterNCM playback-module discovery and singleton subscription approach was derived from [InfLink-rs](https://github.com/apoint123/inflink-rs), inspected at commit `8514ca0b797b366f6168f7a2612f255eb435af83`.

InfLink-rs is licensed under the GNU General Public License v3.0 only. The complete GPL-3.0 text is included in this repository as `LICENSE`.

The 0.1.0 PCM transport also used its visualization-callback approach. Version 0.2.0 no longer transports PCM, but retains the relevant BetterNCM module-discovery structure.

## foobar2000 2.x SDK

The compiled foobar2000 component links against the foobar2000 2.x SDK. The SDK source is not included in this repository.

> Copyright (c) 2002-2025, Peter Pawlowski  
> All rights reserved.

Redistribution and use in source and binary forms, with or without modification, are permitted provided that the following conditions are met:

Redistributions of source code must retain the above copyright notice, this list of conditions and the following disclaimer. Neither the name of the author nor the names of its contributors may be used to endorse or promote products derived from this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE AUTHORS OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## PFC

PFC is included by the foobar2000 SDK and linked into the component.

> Copyright (C) 2002-2024 Peter Pawlowski

This software is provided 'as-is', without any express or implied warranty. In no event will the authors be held liable for any damages arising from the use of this software.

Permission is granted to anyone to use this software for any purpose, including commercial applications, and to alter it and redistribute it freely, subject to the following restrictions:

1. The origin of this software must not be misrepresented; you must not claim that you wrote the original software. If you use this software in a product, an acknowledgment in the product documentation would be appreciated but is not required.
2. Altered source versions must be plainly marked as such, and must not be misrepresented as being the original software.
3. This notice may not be removed or altered from any source distribution.

## BetterNCM 1.3.4

EXE 安装器包含 BetterNCM 1.3.4 官方发布的未修改 x64 注入器 `BetterNCMII.dll`，安装时按 BetterNCM 官方方式以 `msimg32.dll` 文件名放入网易云音乐目录。

上游项目与对应源码：<https://github.com/std-microblock/chromatic/tree/1.3.4>

BetterNCM 以 GNU General Public License v3.0 发布。本项目根目录的 `LICENSE` 包含完整 GPL-3.0 文本。

## Inno Setup 与简体中文翻译

Windows EXE 安装器由 Inno Setup 6.7.3 生成。Inno Setup 版权归 Jordan Russell、Martijn Laan 及其贡献者所有，许可与源码见 <https://github.com/jrsoftware/issrc>。

安装器使用 Kira 维护的 Inno Setup 简体中文翻译，固定于提交 `1ff90acc4ed4aee82b1cda43253243deee3daed4`。该翻译以 MIT License 发布：<https://github.com/kira-96/Inno-Setup-Chinese-Simplified-Translation>。

## Microsoft Visual C++ Redistributable

Windows EXE 安装器包含微软签名的 Microsoft Visual C++ 2015–2022 x64 Redistributable，用于在缺少兼容运行库的宿主上补齐 BetterNCM 加载器与 foobar2000 组件的运行依赖。

微软的受支持下载与许可说明：<https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist>

该运行库是共享系统组件；本项目卸载程序不会移除它。

## 网易云音乐本机组件与母带模型

“超清母带”功能在运行时使用用户自行安装的网易云音乐客户端文件。`cloudmusic.dll`、`neaudioaiif.dll`、`model_192k`、`model_96k` 及其解密内容均不属于本项目，也不会包含在源码、构建产物或 Release 附件中。

本项目只提供版本锁定的互操作适配代码。网易云音乐及相关二进制、模型、商标和服务由其各自权利人所有；用户仍须遵守网易云音乐客户端与服务的适用条款。
