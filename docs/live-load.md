# 自绘窗口与本地视觉问答并发测试

用这项测试观察持续截取自绘窗口、跟踪方块并连续回答问题时，界面更新率和问答耗时怎样变化。**Hz 只表示 WPF 的绘制回调频率，不能代表实际游戏 FPS、显示器呈现帧率或游戏帧率损失。** 测试没有运行游戏，也没有启用语音、攻略、热键或悬浮层。

## 从仓库根目录运行

需要 Windows x64 交互式桌面、.NET 10 SDK、已还原的项目依赖和[已安装的本地视觉模型](models.md)。测试期间会显示一个 1920 × 1080 的无边框窗口。保持桌面解锁，避免最小化或遮挡该窗口。建议固定刷新率、分辨率和电源模式，至少独立重复三次。

```powershell
dotnet build tests/PresentationBench/PresentationBench.csproj -c Release --no-restore
$bench = 'tests/PresentationBench/bin/Release/net10.0-windows10.0.19041.0/PresentationBench.dll'
dotnet $bench --seconds 10 --models 'D:\GameAgent\models'
```

将示例路径换成含两个 GGUF 文件和 `llama-b13368` 子目录的本地模型根目录。只接受本地盘绝对路径，拒绝网络盘、路径链接和离线占位文件。现有视觉引擎会核验模型和运行库摘要。工具不会安装或下载模型。推理仅通过本机回环地址连接由本次测试启动的 llama.cpp 服务。

省略 `--models` 即运行[原有对照测试](presentation-bench.md)。默认模式不会启动模型或显存探测，原有字段保持不变。`--seconds` 默认 10，可设为 4 到 120 的整数。

使用 `--no-probe` 可以关闭显存采样。这个参数也适用于 3D 场景。它用于区分显存探测工具与助手本身的开销，正式客户端运行时不会启动 nvidia-smi。

## 测量顺序

1. 先测单独绘制的 `baseline`，再测 Windows Graphics Capture（WGC）采集和跟踪并行的 `capture`。唯一采集源是管道中报告自身句柄的子进程窗口，父进程核对句柄归属和尺寸。禁用光标采集，图像只在内存中处理。
2. 保持采集和跟踪运行，启动本地视觉引擎并用当前 WGC 帧预热一次。之后子窗口预留 2 秒，再从绘制回调发出计时信号。启动和预热时间单独记录。
3. 在 `liveLoad` 段，方块沿相同轨迹周期运动。每次从跟踪会话取得最新的 960 × 540 画面，以桌面端 JPEG 编码和问答逻辑询问「网格上的大方块外框是什么颜色？只回答颜色名，无需定位。」上一题完成后立刻发起下一题。问答返回的坐标不会覆盖初始跟踪框。采集和跟踪全程持续。
4. 问答段至少持续 `--seconds` 指定的时长。到时若还有问题在处理，等它返回后，子进程在下一次绘制回调结束计时。请使用实测 `Seconds` 比较平均速率。最后单独隐藏方块 1.5 秒，检查撤框。

## 读懂新增结果

标准输出为一行 JSON。顶层 `updateLossPercent` 仍比较采集段和基准段。以下字段均在 `liveLoad` 内。

| 字段 | 含义 |
| --- | --- |
| `Seconds`、`Updates`、`Hz`、`P95Ms` | 并发段实际时长、绘制回调间隔数、每秒回调次数、间隔的第 95 百分位毫秒数 |
| `updateLossPercent` | 100 × (1 − 并发段 Hz ÷ 基准段 Hz)。负值说明本次并发段更新更快 |
| `sampledFrames`、`sampledFps` | 接收的 WGC 样本数及每秒样本数，受采集限速影响 |
| `goodFrames`、`goodFps`、`trackingValid` | 跟踪中心误差在 8 个处理像素内的样本数及每秒样本数。通过条件为有样本、参考方块无缺失且达标样本占比至少 85% |
| `questions.startMs`、`questions.warmupMs` | 模型校验和服务启动耗时、首次预热问答耗时，均不计入后续延时 |
| `questions.count`、`questions.askMs`、`questions.meanMs`、`questions.p95Ms` | 完成的请求数、每题延时数组、均值和第 95 百分位。计时从获取会话快照到问答逻辑返回，包含 JPEG、推理和结果处理，不含界面绘制。样本很少时请直接查看数组 |
| `questions.visualReplies`、`questions.mentionsOrange` | 返回视觉回答的次数及其中含「橙」字的次数。后处理拒绝位置的请求仍计入延时。关键词命中数只能帮助排查异常，不能作为回答正确率 |
| `vram.BeforeStartMiB`、`vram.AfterWarmupMiB` | 采集和跟踪已运行时，在启动模型前及预热完成后各读一次的显存用量 |
| `vram.SampledPeakMiB`、`vram.Samples`、`vram.MissingReason` | 并发段约每秒一次读数的最大值、有效读数个数和缺失原因 |

显存只通过系统目录或 Program Files 下 NVIDIA NVSMI 目录中已有的 `nvidia-smi.exe` 查询 `memory.used`。每次读数是所有 NVIDIA 设备已用显存的总和，包含其他进程，不能据此确定单个模型独占用量或推理后端。采样有开销，可能漏掉短峰值。命令缺失、超时或有设备未返回数字时，保留已有成功样本，缺失读数为 `null`，同时给出原因。工具不会枚举其他进程。

退出码 0 表示原有跟踪和撤框检查以及并发段跟踪检查均通过。1 表示有测量结果但未达上述条件。2 表示参数、窗口、模型、采集或推理等发生异常。缺少显存读数不导致测试失败。退出码没有给问答正确率、响应耗时或更新率设定合格线。
