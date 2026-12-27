# 零希沃特剧情物品表

在游戏项目根目录使用 Python 3.11 及以上版本。预检仅读游戏随附的本地化表和寻迹物品索引。发布命令仅替换游戏包中的 `story.json`。测试使用随包数据，在本机安装了默认路径的游戏时还会核对能否重新生成同样的文件。

```powershell
python -B -X utf8 tools/ZeroKnowledge/story.py
python -B -X utf8 tools/ZeroKnowledge/story.py --publish
python -B -X utf8 tools/ZeroKnowledge/story_tests.py -v
```

自定义路径时给前两条命令添加 `--vm "D:\SteamLibrary\steamapps\common\ZERO Sievert\VM"`。打包工具不读个人存档、不启动游戏、不联网、不安装 Mod。若本机中文表或物品索引版本与校对基准不同，预检会中止。改版后需要重新校对来源、物品 ID 和数量。

## 覆盖范围

1.5.2 版收录 87 条任务记录，含两个阵营各自的委托及其分支、郊外任务和两个 Underdogs 任务名称。43 条任务关联了 44 种本体物品，共 50 条用途。相同物品可出现在不同步骤。DLC 的幼犬品种和手提箱不在本体物品索引内，保留文字提示。没有材料列表的任务不代表不需要任何装备。

- `match=save` 的 32 条记录使用在存档或原版数据中核到的任务 ID。`match=locale` 的 55 条记录是按任务名等本地化标识整理的线索，可能与存档键不同。商场「新装备」用 `_ga` 与 `_cc` 区分装备箱。缺少可靠进度时应说明是可能的后续用途。不要承诺下个任务一定能接。
- 对照 `data.general.quest` 的活动记录，以及 `data.general["quest line"].completed` 中值为真的已完成记录。日常任务循环复用 ID，应另按当日生成目标判断。任务进度计数不等同于交付数量。
- `faction` 仅标识需要已加入某阵营的分支。所属阵营取 `data.general.factions.joined`。未入队时两个阵营的互斥需求不能直接相加。两方都有的扎科夫前哨站只收录一次。
- `count` 表示某一任务对应的总量或一次使用的数量。值为 0 时只看文字，不计入追加需求。可以重复使用的钥匙要先检查剩余次数。已经放在任务地点的定位器不用再准备一遍。`repeat` 表示重复委托，只需要考虑本轮。
- 举例来说，新军抵达的码头需要 GPS 定位器 1 个。加入绿军后，卡车和发电机分别要放 1 个，扎科夫前哨站再放 1 个。前后分几次用完，优先查看手上任务是否完成。深红公司的绿军前哨站与绿军本身的任务属于不同分支。
- 英文、中文语言表仍含旧版收集任务文本。只看到文字、缺乏当前任务线依据的任务不自动计入囤货量，如红蓝香烟、餐具和整顿装备。资料中未覆盖的剧情、奖励、任务分歧及 Mod 改动以当前游戏 PDA 为准。物品表没有记载用途不能单独作为出售依据。

## 来源与复核

主要依据是游戏 VM 随附的 `ZS_vanilla/languages/chinese_simplified/chinese_simplified.csv`。每条记录的「中文表编号」指 CSV 首列 Number，可在表格里直接搜索。物品 ID 对照 `ZS_vanilla/gamedata` 和 `field-guide.json`。部分任务键另与 `trader.json`、`roaming.json`、本机任务状态交叉核对。两个扩展任务可查游戏目录中的 `DLC/Underdogs/dlc.json` 的简体中文字符串。

伊戈尔的数量与森林、锯木厂目标交叉查阅了 [ZERO Sievert Wiki 的任务指南](https://www.zero-sievert.wiki/quests/zero-sievert-quests) 和 [伊戈尔任务演示的目标说明](https://www.youtube.com/watch?v=dicwY-_ISlU&t=180s)。U 盘、章节与阵营划分对照 [雷烈 v1.3.2 流程手册第 6、9 节](https://leilie.top/2026-09-14/Game-ZERO-Sievert)，同时检查本机任务文字。攻略无法证明所有任务在本版本均可触发，尤其是尚未绑定实际存档 ID 的任务。

## 更新步骤

先在本地游戏确认实际 ID、PDA 物品名与数量，再对照中文表及原版物品表。修改 `story.py` 对应的 `task`，把已核对的存档键填入 `key`。若只有本地化名，保留 `locale`。不同分支分行标注，交付、放置、持有和奖励需要区分。运行预检、发布和测试，再更新桌面程序随附的游戏包。
