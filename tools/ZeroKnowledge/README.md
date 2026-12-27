# 零希沃特 · 知识生产与库存助手

## 在桌面端使用

新手卡可直接使用。要启用详细物品、库存和拾取功能，请[生成本机索引](本机生成.md)。免安装版重启寻迹即可，源码版需要重新构建。拾取插件所需的 `items.script` 也由这一步生成。

打开「游戏管理中心」，选择「零希沃特」。1.5.2 对应 Steam 构建 27653889，随游戏分发的 Mod API 5 文档页头仍标 1.5.1。导入资料不会安装 Mod。

- **攻略资料库** 可按流程、枪械、一图流、统计表查询，也能点「整理攻略」新增笔记。填写来源链接、作者、视频分 P 和时间或图表定位、条件、适用版本。未核对的内容保留在候选区。已核对内容可在本机聊天输入「查攻略 实验室入口钥匙」「利动人心技能有什么效果」。用「查旧攻略 厨房」单独查询历史资料。
- **库存与任务** 可选择本次允许读取的随身、仓库、任务与跟踪计划。点「只读跟随存档」读取本机唯一的主存档，有多个时手动选择。每 2 秒检查文件时间，游戏写盘后才刷新。可以按建议、来源或关键词筛选。返回同一游戏聊天问「哪些东西能卖」「智能手机能卖吗」「科学分析仪要留吗」。停止、退出或切换到其他游戏会清除临时数据。下次需重新开启。
- **已知限制** 随身来自 pre_raid.Inventory，已计入快捷栏，另列装备，不含武器内装填的子弹和容器内部物资。读取时间以游戏文件的最后写入时间为准。只读普通 JSON，不读取进程内存。使用 Mod 或其他构建时，数量和交易规则可能不同。本版不执行出售。
- **任务口径** 日常记录按目标总量统计，进度计数单列。剧情任务按活动、完成和阵营分开，后续只预留单项目标的最高数量。已放置目标不必重复准备。未知剧情、版本冲突、缺少权限时暂停出售估算。参见[剧情与物品](story.md)和[配方版本](recipes.md)。
- **建议量** 只对腕表、金手表、银手链、金打火机和智能手机这五个普通物品 ID 考虑仓库余量。先保护任务物品、装备和不可交易物，再从仓库量减去已识别目标总量和每种 2 件的经验缓冲，最低为 0。保留量是建议，不能代表全流程最小需求。基础价值与交易报价分别看待。
- **局内事件** 见 [Xunji Pickup](../ZeroBridge/Pickup.md)。单人游戏启用后会写入本机日志，关闭寻迹侧读取不会自动停用游戏插件。原先的 [Xunji Inventory](../ZeroBridge/Inventory.md) 仍可单独用于基地仓库的短时采样。

## 0.8.3 中获取局内提示

1. 在游戏模组菜单启用 Xunji Pickup，按游戏提示重新加载。先确认备份可用。开启后不要混用改动物品和任务规则的其他插件。
2. 寻迹里连接运行中的零希沃特窗口。在「权限」允许读取游戏状态，在「API 接入」选择「零希沃特只读日志」，启用全局状态输入及 API 输入通道。可保持远程分享关闭。
3. 在「库存与任务」选择随身、仓库和任务三项，点击「只读跟随存档」，核对当前槽位，再点「开启局内提示」。任何一项权限撤销都将停止监听。重新开游戏或切换窗口需重新连接。
4. 在单人基地按 Ctrl + Shift + F9。约 3 个游戏秒后查看扫描状态。游戏中途保存、换跟踪或变更任务时，重新扫描。旧配方只供查用途，实时跟踪才计入当前需求。输入「厨房2需要什么材料」「捡到GPS有什么用」「通往电厂的铁路要什么」即可查询。
5. 单人进入局内，获得物品后桌面浮层显示约 6 秒。全屏看不到时可改用游戏内 Ctrl + Shift + F10 简短提示。聊天可问「刚捡到的东西要留吗」。最近事件仅保留约 30 秒，中断时立即作废。库存整表仍按存档时间显示。事件支持新增物品，不能跟踪每次丢弃或消耗。

插件与桌面程序尚需游戏内联调。只有实际出现扫描成功和获得消息才表示联通。下列命令在项目目录用 .NET 10 与 Python 3.11+ 离线模拟单次获得，无需启用插件。须使用空报告目录，保管好个人数据。

```powershell
dotnet run --project tools/ZeroReplay -- packs/game-center/steam-1782120 "存档完整路径" "D:\寻迹个人报告"
python -B -X utf8 tools/ZeroKnowledge/pickup_preview.py "D:\寻迹个人报告" "D:\寻迹个人报告\模拟拾取.html"
python -B -X utf8 tools/ZeroKnowledge/report.py "D:\寻迹个人报告\inventory.json" "D:\寻迹个人报告\我的库存去留.html"
```

## 批量编译知识包

[枪械与流程](notes/bili.json) 来自[迴梦装备与技能](https://www.bilibili.com/video/BV11jSmY3Ep2/)和[PD421 全任务](https://www.bilibili.com/video/BV1ouDrY1ECx/)的视频画面抽样。原视频缺少可用公开字幕，未做完整音频转写。作者演示的原版本、时间戳和本机核对点记录在每条 locator。1.5.2 表示编者复核的适用范围，原作者并未据此背书。

[物品和图表](notes/chart.json) 包含原版静态表、[社区物品攻略](https://www.zero-sievert.wiki/items/zero-sievert-items)、[Venom 旧版去留表](https://steamcommunity.com/sharedfiles/filedetails/?id=3835821003)和模块图的可核实资料。旧版图表不用于计算当前版配方。随包附带的中文一图流为重新整理的说明。主游戏包原有 270 条详细参数另存，新增的基础索引覆盖 1,013 种物品，不把两个数字相加。

在项目根目录使用 Python 3.11 以上，无第三方依赖。第一行预检，第二行在版本及资料验证后生成新索引。输入支持 JSON 数组或带表头的 UTF-8 CSV / TSV。发布前应人工核实原文和版本。脚本不联网、不运行来源中的代码，也不会把个人数据写进游戏包。

```powershell
python -X utf8 tools/ZeroKnowledge/build.py tools/ZeroKnowledge/notes/chart.json tools/ZeroKnowledge/notes/bili.json
python -X utf8 tools/ZeroKnowledge/build.py --publish tools/ZeroKnowledge/notes/chart.json tools/ZeroKnowledge/notes/bili.json
```

新增表格文件时把路径附在两条命令末尾。用 --vm 指定游戏 VM 目录。只写入 packs/game-center/steam-1782120/field-guide.json。重新发布桌面程序后载入。原始网址是出处，不是自动下载入口。

| 字段 | 填写方式 |
|---|---|
| id, kind, title | 独立卡号，gun / route / chart / table，简短标题 |
| keywords, items | 检索词、可选物品 ID，表格中以竖线分隔 |
| answer, url, author, locator | 自己整理的结论、HTTPS 链接、作者、页码或分 P 与时间 |
| version, status | 复核版本及 reviewed / historical / candidate。其他版本的 reviewed 自动归入历史 |

## 生成个人快照报告

只在自己控制的本机空文件夹内运行。报告包含任务与库存，避免公开上传。桌面日常模式只在内存中使用存档数据，以下独立测试命令会额外保存脱离原存档的数量、任务和测试截图。指定 --watch-stock-test 时额外等候游戏的下次写入，最多 50 秒。

```powershell
.\GameAgent.Next.exe --self-test "D:\我的库存报告" --inventory-test "本机主存档的完整路径"
python -X utf8 tools/ZeroKnowledge/report.py "D:\我的库存报告\inventory.json" "D:\我的库存报告\库存去留.html"
```

第一行在桌面发布目录运行，第二行在项目根目录运行。需要打开图表时，把游戏包里的「仓库去留一图流.html」放在报告旁。
