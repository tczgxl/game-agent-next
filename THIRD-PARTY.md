# 第三方组件与署名

本说明对应 Windows x64 基础程序。源码中的 LICENSE 适用于本项目的原创部分。第三方组件保留各自的版权和授权。发行包的授权目录包含本说明、Apache-2.0.txt、NuGet.csv、Third-party-licenses.txt、Intel-IPP-EULA.rtf 和 .NET 运行时提供的许可与声明。NuGet.csv 列出这次构建还原的包版本、作者、版权、许可和来源。

## 游戏及攻略来源

寻迹为独立项目。ZERO Sievert、英雄联盟等游戏名称及相关标识归各自权利人所有。项目原创攻略按 [CC BY-SA 4.0](packs/CC-BY-SA-4.0.txt) 共享。社区视频、图表和外部文档的授权由各来源单独说明，参见[来源记录](packs/game-center/steam-1782120/sources.json)。仓库不分发游戏安装文件、从本机生成的物品表、第三方视频或 Riot 根证书。历史配方与未核验的任务条件仅供参考。

## 可选外部服务

可独立连接 [OhWhale](https://github.com/chauko0423/ohwhale-deploy) v0.1.0a1（四季，原项目代码 MIT）和 GPT-SoVITS。个人安装中的模型、参考音频、人设、词典、角色图像和第三方运行环境均不打入寻迹发行包。原项目对音色、模型和图像的第三方授权有单独的[来源说明](https://github.com/chauko0423/ohwhale-deploy/blob/v0.1.0a1/assets/ASSETS.md)，商用或再分发前需另行核实。

发行包不包含鹊桥 Magpie、WorkBuddy、Codex 客户端或云端模型额度。使用网关或自定义 API 时，请核对相应服务的条款、计费和数据留存设置。连接和分享范围见发行包根目录下的 `docs/models.md`。

## 程序依赖

| 组件 | 来源和许可 |
| --- | --- |
| .NET 10、WPF | [.NET Foundation and Contributors](https://github.com/dotnet/runtime)，MIT。自包含包附带 .NET Core、Windows Desktop 许可和第三方说明。 |
| Microsoft.Windows.SDK.NET、WinRT.Runtime | Microsoft Corporation，[Windows SDK 条款](https://aka.ms/WinSDKLicenseURL)和 [C#/WinRT 许可](https://github.com/microsoft/CsWinRT/blob/master/LICENSE)。 |
| Microsoft.Data.Sqlite、Microsoft.Data.Sqlite.Core 10.0.11 | Microsoft Corporation 和 .NET Foundation 贡献者，[MIT](https://github.com/dotnet/efcore/blob/v10.0.11/LICENSE.txt)。 |
| SQLitePCLRaw 2.1.12 | Eric Sink，Copyright 2014–2024 SourceGear, LLC。bundle_e_sqlite3、core、lib.e_sqlite3、provider.e_sqlite3 使用 [Apache-2.0](https://github.com/ericsink/SQLitePCL.raw)。内置 [SQLite 引擎](https://www.sqlite.org/copyright.html)属公有领域。 |
| NAudio.Core、NAudio.WinMM 2.3.0 | Mark Heath，[MIT](https://github.com/naudio/NAudio/blob/c89fee940ee6f8d7374d18714a6b85d8b7a18ab0/license.txt)。 |
| Vosk 0.3.38 | Alpha Cephei Inc.，[Apache-2.0](https://github.com/alphacep/vosk-api/blob/master/COPYING)。包含 C# 绑定和 libvosk.dll，语音权重另行安装。 |
| OpenCvSharp4、OpenCvSharp4.runtime.win 4.13.0.20260627 | shimat，Copyright 2008–2026，[Apache-2.0](https://github.com/shimat/opencvsharp/tree/b161e7e012f5101f6d5dc68a835c59db6cc88b18)。OpenCvSharpExtern.dll 含 [OpenCV 4.13.0](https://github.com/opencv/opencv/tree/4.13.0) 和 [opencv_contrib](https://github.com/opencv/opencv_contrib/tree/4.13.0)。 |

### 原生组件

This software is based in part on the work of the Independent JPEG Group.

OpenCvSharpExtern 的编译清单包含 Intel IPP 2022.2.0、ITT、libjpeg-turbo、WebP、libpng、libtiff、OpenJPEG、OpenEXR、zlib、Protobuf、FlatBuffers 和 OpenCL 头文件。Intel® Integrated Performance Primitives (Intel® IPP) © 1997 Intel Corporation。其单独条款见 Intel-IPP-EULA.rtf。Third-party-licenses.txt 保留图像编解码、计算内核、FLANN、旧版 OpenCV、contrib 模块及其他组件的许可或署名，并列出对应上游位置。FlatBuffers 使用 Apache-2.0。

跟踪器接收内存图像，不需要视频解码。Windows NuGet 还原目录和普通构建目录可能含有独立的 opencv_videoio_ffmpeg4130_64.dll。基础发行包在发布时排除此插件。若自行加入插件，请核对实际二进制的版本、编译选项、对应源码及 [FFmpeg 的 LGPL/GPL 说明](https://ffmpeg.org/legal.html)。

Vosk 使用 Kaldi、OpenFst 和 OpenBLAS 等组件。所带 libgcc_s_seh-1.dll 和 libstdc++-6.dll 为 GCC 运行库，附 [GPL v3 及 GCC Runtime Library Exception 3.1](https://github.com/gcc-mirror/gcc/blob/releases/gcc-8.3.0/COPYING.RUNTIME)。libwinpthread-1.dll 来自 [MinGW-w64 winpthreads](https://github.com/mingw-w64/mingw-w64/blob/v6.0.0/mingw-w64-libraries/winpthreads/COPYING)。相关条款及 Kaldi、OpenBLAS、LAPACK 声明见 Third-party-licenses.txt。原生库通过 NuGet 上游包原样引入，包清单没有记载所有静态依赖的精确修订号。

## 由用户另行选择的资源

基础发行包不附带下列文件。它们通过「模型与语音」安装，也可以直接选择本地目录。

- [Qwen3-VL-4B-Instruct-GGUF](https://huggingface.co/Qwen/Qwen3-VL-4B-Instruct-GGUF) 主模型和视觉投影，Qwen 团队，Apache-2.0。
- [vosk-model-small-cn-0.22](https://alphacephei.com/vosk/models) 中文语音模型，Alpha Cephei，Apache-2.0。
- [llama.cpp b13368](https://github.com/ggml-org/llama.cpp/releases/tag/b13368) 本地服务端及配套库。llama.cpp 使用 [MIT](https://github.com/ggml-org/llama.cpp/blob/b13368/LICENSE)。压缩包自带 LICENSE-LLVM-OpenMP，安装时保留。

## 维护者复现

在完成 `win-x64` 自包含发布后，从仓库根目录调用 `./tools/Collect-Notices.ps1 -Destination ./publish/licenses -PackageRoot <NuGet缓存根目录>`。脚本离线读取 Desktop 的还原依赖图，排除单元测试工具，复制 NuGet 内置声明和 tools/notices 中随源码保存的上游文本。升级原生库时需重新核对静态依赖和附属声明。
