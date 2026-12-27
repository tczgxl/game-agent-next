# 跟踪会话长测

在 Windows x64 的仓库根目录执行以下命令。末尾参数是正整数秒，省略时默认 30 秒。第一次运行先还原和编译，再单独启动程序，可避免编译信息混入统计日志。

```powershell
dotnet build tests/Soak/Soak.csproj -c Release
dotnet run --project tests/Soak/Soak.csproj -c Release --no-build -- 7200
```

程序每秒约投递 15 帧 960 × 540 的合成画面。它直接编译生产版 `TrackingSession.cs` 并使用真实 `TargetTracker`。每 36 帧重新模拟一次用户框选，循环使用视觉单元测试的 100 个固定种子。它不采集屏幕、不加载模型、不启动桌面界面，也不会写入图像。测试不包含提问期间的补帧跟踪，相关场景由 `Session.Tests` 单独覆盖。

启动、约第 5 秒、之后每分钟及结束时各向标准输出写一行 JSON。最终结果需要以 `status` 为 `end` 的记录为准。各项计数为累计值。

| 字段 | 含义 |
| --- | --- |
| `elapsed`、`fps`、`frames` | 单调时钟计时秒数、实际平均送帧率和送帧总数 |
| `selections`、`started` | 模拟框选次数和跟踪成功启动次数 |
| `visible`、`hits`、`success`、`meanIoU` | 排除初始化帧后的可见帧数、IoU ≥ 0.5 的命中帧数、命中比例和平均 IoU，空框按零计 |
| `wrong`、`missed`、`rejected` | 可见帧误标、漏标及会话拒收帧数 |
| `interrupted`、`cleared` | 进入中断时仍有目标的次数及目标实际清除次数 |
| `stale`、`relocks` | 中断期间仍有标记的帧数，以及目标重现时发生自动重锁的次数 |
| `maxClearMs` | 从开始生成首个中断帧到观察到会话目标清空的最长耗时，单位为毫秒 |
| `maxGapToClearMs` | 从上次观察可见帧到目标清空的最长间隔，含送帧等待，单位为毫秒 |
| `maxPushMs` | 单次会话接收帧的最长耗时，单位为毫秒 |
| `privateMiB`、`workingSetMiB`、`peakWorkingSetMiB`、`managedMiB` | 进程私有内存、工作集、工作集历史峰值、托管内存估计值 |
| `gen2Collections`、`cpuSeconds` | 第 2 代垃圾回收次数和累计 CPU 时间 |

退出码 1 表示出现拒收帧、可见帧命中率不足 85%、中断或重现时有残留标记、未完成撤销，或 `maxClearMs` 超过 300 毫秒。退出码 2 表示启动参数有误。判断长期内存变化应比较预热后的多次采样，需要同时考虑垃圾回收造成的波动。合成帧测试无法验证真实采集时延、用户界面刷新或游戏内识别率。
