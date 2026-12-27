# 零希沃特制作资料的编译与核查

日常使用时在游戏内追踪制作项目，在单人基地按 Ctrl + Shift + F9，根据[拾取与扫描说明](../ZeroBridge/Pickup.md)接收这一批追踪需求。材料按单项制作一次计数。若两个项目共用钉子，分别制作一次就应把两份需求相加。未选中的项目不会出现在原生追踪结果里。

## 来源和边界

本机 1.5.2 的 `ZS_vanilla/gamedata/upgrade_base_kit.json` 能确认建造套件 ID 与前置等级。存档的 `general.tracking.items` 保存跟踪开关，物料数量须从游戏接口 `ItemGetTracked` 核对。该接口的说明在安装目录 `Modding Documentation` 下的 `ItemGetTracked.html`，手册页头为 1.5.1、API 5。[1.5 更新说明](https://steamdb.info/patchnotes/26925037/)记录了基地建造界面改动。

这版历史索引含 96 个产物，涉及 71 种材料和 427 组用途。421 组有历史用量，6 组只有用途。各表按照单次制作或一批弹药统计，不能当作单发成本。以下资料均单独标注年代。

| 来源 | 收录范围 | 处理方式 |
|---|---|---|
| [Venom 的 1.4.13 物品表](https://steamcommunity.com/sharedfiles/filedetails/?id=3835821003) | 30 个基地升级、2 个套件、8 个其他配方 | 按套件 ID 汇总，未列明用量的关系以 0 表示未知 |
| [Fran 的医疗表](https://www.mejoress.com/zero-sievert-medication-guide/) | 12 个医疗配方 | 采用 2023 年资料，以物品效果核对针剂 ID |
| [Fran 的料理表](https://www.mejoress.com/zero-sievert-cooking-guide/) | 12 个料理配方 | 采用 2023 年资料，保留当时的用量 |
| [Gamer Digest 弹药表](https://gamerdigest.com/zero-sievert-switch-ammo-type/) | 32 个弹药配方 | 采用 2022 年资料，排除口径不明与未给成本的条目 |

`recipes.json` 的 version 表示目标游戏版本，条目的 verified 均为 false。历史用途可供检索，不能用于确定缺口、认定任务已交或自动决定出售。原版索引可匹配物品 ID 也不代表配方未变。不同难度、DLC 或其他模组的影响请看本局界面。

## 编译

在项目根目录运行以下命令。第二条更新包内的历史参考，第三条以合成样本检查截断、错序、同一原料多个用途和任务隔离。

```powershell
python -X utf8 tools/ZeroKnowledge/recipes.py
python -X utf8 tools/ZeroKnowledge/recipes.py --publish
python -B -X utf8 tools/ZeroKnowledge/recipes_tests.py -v
```

输入文件 [recipes.txt](recipes.txt) 使用本机物品 ID，按来源分组。每行第一个字段为目标 ID，其余字段形如 `spoon=10`。没有配方数时写 0，严禁以 0 作为本局不需要的依据。编译器会查重，拒绝缺失 ID 和非法数量。

## 比较一次本机采样

以下命令只读指定样本，结果显示在本机终端。两种模式均不能和 `--publish` 同时使用。请勿公开上传日志。

```powershell
python -X utf8 tools/ZeroKnowledge/recipes.py --scan .\sample.txt
python -X utf8 tools/ZeroKnowledge/recipes.py --compare .\sample.json
```

- 第一条接受同一次基地扫描从 scan 到 done 的连续 `XJPICK/1` 日志片段。截断、跨会话、局内拾取行与重复物料会被拒绝。请只选中单个完整扫描片段。
- 第二条接受按物料 ID 整理的 `ItemGetTracked` 数据。下例为合成数据，专门测试同一原料的两项制作关系。
- 只比较采样中实际出现的制作关系。未观察到的材料、其他存档与任务计数均不会改写历史表。日志无法证明写入者身份，采样结果仍须在工作台或建造界面确认。

```json
{"nail":[{"kind":"craft","makes":"base_kitchen_2","need":31},{"kind":"craft","makes":"base_ammo_4","need":100}]}
```
