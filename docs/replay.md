# 用本地逐帧标注验证跟踪

源码包中的 `tests/ReplayBench` 在 Windows x64 上直接运行生产版 `TrackingSession` 和 `TargetTracker`。它只读取指定目录内的 `annotations.json` 及其中列出的 PNG/JPEG 文件，在同一目录新建两份统计报告。工具不抓屏、不调用模型、不联网，也不复制原图到报告。请选择本地可写的非同步目录，避免把真实素材放进代码仓库。

## 先运行自带示例

安装 .NET 10 SDK 及 Visual C++ x64 运行库后，在仓库根目录打开 PowerShell。首次构建需要还原项目已有的 OpenCvSharp 包。图像读写使用 Windows 自带的 WPF 编解码器，无需 FFmpeg。

```powershell
$project = 'tests/ReplayBench/ReplayBench.csproj'
dotnet build $project -c Release
$demo = Join-Path (Resolve-Path 'tests/ReplayBench/obj').Path ('example-' + [guid]::NewGuid().ToString('N'))
dotnet run --project $project -c Release --no-build -- --example $demo
dotnet run --project $project -c Release --no-build -- --run $demo
Get-Content -LiteralPath (Join-Path $demo 'annotations.json')
Get-Content -Path (Join-Path $demo '*.segments.jsonl') | ConvertFrom-Json
```

`--example` 只接受尚不存在的新目录，父目录须已存在。示例在 320 × 180 的背景上绘制移动彩色方块，再让它消失，共 12 帧。首帧初始化，8 个可见帧用于评分，最后 3 帧验证撤标。它只能验证读写和评分流程。真实游戏的跟踪成功率需另外测量。

## 准备自己的序列

先将有权使用的画面导出为独立 PNG、JPG 或 JPEG，并按实际解码出的像素位置逐帧人工标注。建议使用与桌面采集相同的分辨率和帧率，例如 960 × 540、约 15 fps。回放保留输入尺寸，按数组顺序尽快处理，不等待帧间隔，也不自动旋转、缩放或补帧。

在素材目录中创建 UTF-8 编码的 `annotations.json`，格式如下。示例中的文件名需要对应自己的帧。

```json
{
  "synthetic": false,
  "segments": [
    {
      "frames": [
        {"file":"a001.png", "timestampMs":0,   "truth":[0.20,0.30,0.10,0.18]},
        {"file":"a002.jpg", "timestampMs":67,  "truth":[0.21,0.30,0.10,0.18]},
        {"file":"a003.png", "timestampMs":133, "truth":null},
        {"file":"a004.png", "timestampMs":200, "truth":null}
      ]
    }
  ]
}
```

- `synthetic` 由标注者声明，合成素材填 `true`。两类素材分目录运行，程序无法鉴别素材来源。
- 每个 `segments` 数组元素代表一次人工锁定。从至少两帧连续可见的画面开始，首帧用真值初始化一次。后续帧的真值只用于评分。遮挡、消失或切屏时填 `null`，建议保留至少 300 ms 后续画面。目标重现且需要重新锁定时，另起一段。
- `timestampMs` 是素材时间轴上的非负整数毫秒，每段内严格递增。时间间隔超过 600 ms 或分辨率改变会触发生产会话的中断逻辑。
- `truth` 依次为左上角横坐标、纵坐标、宽、高，分别除以图像宽度或高度。框须完全位于图内。取景过小、没有纹理等情况会导致首帧锁定失败，保留为失败样本。
- 只接受本地固定或可移动磁盘的绝对目录路径。文件名不含路径分隔符、盘符或数据流。拒绝 UNC、网络盘、子目录引用、重解析点及多硬链接文件。单文件最多 32 MiB，单图最多 16,777,216 像素，一次最多 200,000 帧。

准备好后运行以下命令，将路径替换为自己的素材目录。

```powershell
dotnet run --project tests/ReplayBench/ReplayBench.csproj -c Release --no-build -- --run 'D:\ReplayData\run01'
```

## 读懂结果

控制台输出一次汇总，`id` 是随机生成的报告前缀。每次运行都新建报告，段号和帧号从 1 开始。退出码 0 表示评测完成，退出码 2 表示参数、输入或运行环境有误。退出码不判定游戏是否达标。

| 报告 | 统计口径 |
| --- | --- |
| `<id>.frames.jsonl` | 每帧一行。首帧是 `seed` 或 `seedFailed`。可见帧按 IoU ≥ 0.5 记 `hit`，位置错误记 `wrong`，空框记 `miss` 且 IoU 为 0。遮挡时仍有框记 `stale`，空框记 `empty` |
| `<id>.segments.jsonl` | 每段一行。含总帧数、可见评测帧数、命中数、误标数、漏标数、平均 IoU、可见帧命中率 `success`、中断后残留帧数及计时 |
| 控制台汇总 | `segmentSuccess` 是所有可见评测帧均命中的段占比，`frameSuccess` 是所有可见评测帧的合并命中率。二者都不把初始化帧算作命中 |

**时间要分三种看。** `timestampMs` 和 `clearMediaMs` 使用素材时间轴。后者从首个标为 `null` 的帧计到首次撤销，首帧即撤销记 0。采样间隙中目标实际消失的时刻未知。只有遮挡前仍在跟踪的段计入 `interrupted`。同时核对 `cleared` 和 `maxClearMediaMs`，不能只看已成功撤销的段。

`processingMs` 是单帧提交和读取会话结果的实际经过时间，不含图像读盘、解码和报告写入。段内 `meanUpdateMs`、`p95UpdateMs`、`maxUpdateMs` 统计可见评测帧，`seedProcessingMs` 单列首帧。带 `CpuMs` 的字段和逐帧 `cpuMs` 来自进程累计 CPU 时间差，多线程可超过实际经过时间，系统计时精度也可能使短操作显示为 0。

`clearance` 的值包括已撤销 `cleared`、直到段末仍有框 `uncleared`、遮挡前已丢失 `alreadyLost`、没有遮挡样本 `notObserved`。只有已撤销时才给出 `clearMediaMs`、`clearProcessingMs` 和 `clearCpuMs`，后两项分别累加从首个遮挡帧到首次撤销的处理耗时与 CPU 用时。回放没有测量实时采集和屏幕浮层刷新延迟。
