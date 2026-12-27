# 编写和分享攻略包

内置的[《星际拓荒》本体探索手册](../packs/outer-wilds.zh-CN.json)有 20 个解谜条目，直接打开 JSON 会看到答案。想自己解谜，可以先问「量子卫星怎么登陆？只给提示」。没有存档也可以用攻略。

## 做第一张卡

![攻略编辑器中的内置示例和自绘练习图](images/editor.png)

可以在工坊中导入发行包内的 `packs/example.gamepack`，体验一张虚构果园的示例卡。图中的参考区域仅用于演示编辑方法。不会将参考图片写入攻略包。

1. 在攻略编辑器填写包名、游戏、作者和版本。包 ID 和新卡片 ID 会自动生成。后续更新可沿用 ID，提高版本号。
2. 一张卡只讲一个问题。标题写出地点和目标，例如「果园 · 去树屋的路」。章节可以按区域或主线进度划分，观察线索记录当时能看到或听到什么。给同一问题准备几种问法，每行一种。关键词填有辨识度的名词或别名，每行一个，少用「怎么办」「进去」「游戏」。
3. 提示告诉玩家可以观察什么，答案写明顺序、前提和容易走错的地方。分开写，方便玩家控制剧透程度。
4. 可选择本地截图或使用打开编辑器时的游戏画面，在图上拖框。导出的只有归一化坐标 `[左, 上, 宽, 高]`，原点在画面左上，向右、向下为正，宽高必须大于零，边界不能越出画面。参考框仅表示作者标注的位置，视角变化或切换场景后没有自动配准保证。
5. 在「试问」里输入**没写进示例**的自然问法，再试一条无关问题。匹配错了，检查是否有过于宽泛的关键词。导出 `.gamepack` 之前，把测试用的空卡补齐或删除。选定文件只在本机保存，分享由你决定。

所有导出包采用 [CC BY-SA 4.0 署名—相同方式共享](https://creativecommons.org/licenses/by-sa/4.0/deed.zh-hans)。请使用自己有权分享的文字。改编别人的包时保留原作者署名、标注改动、附上来源和许可，并沿用该许可。请勿把私人信息、存档内容、截图编码或游戏原文抄进文字字段。

## 用 JSON 编辑

UTF-8 源文件示例。字段名区分大小写，不能添加任意字段。保存为 `example.json` 后，可在引用 `src/Guides` 的 .NET 项目里用 `GuideFiles.Write(GuideFiles.LoadJson("example.json"), "example.gamepack")` 打包。

```json
{
  "id": "orchard.zh-CN",
  "name": "果园散步手册",
  "game": "果园探险",
  "author": "示例作者",
  "version": "1.0.0",
  "entries": [
    {
      "id": "tree-house",
      "title": "果园 · 去树屋的路",
      "chapter": "初到果园",
      "clue": "老苹果树上有挂着风铃的小平台，树干正面看不到梯子。",
      "questions": ["树屋怎么上去", "树屋入口在哪", "怎么爬上老苹果树"],
      "hint": "绕着老苹果树走一圈，留意树干背面。",
      "answer": "走到老苹果树背面，沿钉在树干上的木板爬到树屋。",
      "keywords": ["树屋", "老苹果树"],
      "region": [0.2, 0.3, 0.1, 0.4]
    }
  ]
}
```

| 内容 | 约束 |
| --- | --- |
| 包 ID、卡片 ID、前置事实 ID | 1–80 个 ASCII 字母、数字、点、横线、下划线，首字符为字母或数字。包内卡片 ID 不区分大小写且须唯一 |
| version | 同 ID，最多 32 字符 |
| name、title | 各 1–120 字符 |
| chapter、clue | 两项都可省略。章节 1–80 字符，观察线索 1–500 字符，线索允许多行 |
| game、author | 各 1–80 字符 |
| entries | 1–1000 条，完整攻略 JSON 最多 2 MiB |
| questions、keywords | 问法 1–32 条，每条至多 200 字符。关键词 0–48 个，每个至多 64 字符 |
| hint、answer | 分别最多 1000、4000 字符，允许多行 |
| requiredFacts、region | 可省略。事实 ID 至多 32 个，参考框为 4 个有限数值 |

## 存档和检索

只有玩家显式选择文件后，才以只读方式打开该文件。读取器支持《星际拓荒》PC 版 `data.owsave` 的 JSON 布局，容量上限 8 MiB。[Steam 存档目录说明](https://steamdb.info/app/753640/ufs/)列出了默认位置。读取器检查顶层 `shipLogFactSaves` 的各项，保留键与 `id` 完全一致且整数 `revealOrder >= 0` 的事实 ID。已揭示但还未点开的日志也算。参考[玩家公开的格式片段](https://www.reddit.com/r/outerwilds/comments/1itksk4/)。

有非空事实集合时，只有满足全部 `requiredFacts` 的卡片才参与结果。例如 `"requiredFacts": ["S_SUNSTATION_X1"]`。没选择存档、读取失败、未知格式或未提取到事实时会回到普通检索，前置条件不生效。别把它当作严格的防剧透开关。内置包不强制前置事实。

每次加载只在内存里建立当前包的 SQLite FTS5 索引，索引章节与标题、观察线索、问法和关键词。中文使用相邻双字，其他字母和数字按词处理。结果分数在 0–1 之间，完全匹配规范化后的索引短语为 1，其他情况综合词覆盖率、最相近问法、独有词和关键词命中。分数表示文字相关度，不能证明答案正确或定位准确。空问题、超过 256 字符、缺乏有效线索或相关度过低时返回空列表。

## 交换格式和验证

`.gamepack` 是 ZIP，根目录严格限定为 `manifest.json` 与 `guide.json`。清单包括 `formatVersion: 1`、包的五个元数据字段、`license: "CC-BY-SA-4.0"` 和攻略原始字节的 SHA-256 小写十六进制摘要 `sha256`。读取时检查字段、容量、压缩比和摘要，拒绝额外成员、目录、链接、嵌套路径及超过 128 倍的压缩比。清单最多 8 KiB，整个 ZIP 最多 2 MiB 加 64 KiB。应用不解压文件到磁盘，不运行包内代码。摘要可发现内容损坏，无法认证作者身份。

想试做自己的攻略包，可以照着[五卡试做与反馈单](community-test.md)操作。开发者可在项目根目录运行 `dotnet test tests/Guides.Tests/Guides.Tests.csproj`。测试覆盖内置卡片、100 个额外问法、低相关度输入、存档筛选、往返导出与异常包。问法由项目作者编写，用于回归检查，不代表真实玩家准确率。

## 内置攻略核对资料

正文由 Game Agent Next contributors 独立撰写，按 CC BY-SA 4.0 授权。下列资料用于核对游戏事实，含剧透。

- 木炉星的[发射密码和相机](https://outerwilds.fandom.com/wiki/The_Village)，碎空星的[地下路径](https://outerwilds.fandom.com/wiki/Brittle_Hollow)、[白洞站](https://outerwilds.fandom.com/wiki/White_Hole_Station)和[黑洞熔炉](https://outerwilds.fandom.com/wiki/Black_Hole_Forge)。
- [深巨星洋流和核心](https://www.trueachievements.com/game/outer-wilds/walkthrough/8)、[量子试验之塔](https://outerwilds.fandom.com/wiki/Tower_of_Quantum_Trials)、[量子卫星和祭坛](https://wiki.biligame.com/outerwilds/量子卫星)。
- [湖床洞穴](https://wiki.biligame.com/outerwilds/湖床洞穴)、[高能实验室](https://wiki.biligame.com/outerwilds/高能实验室)、[太阳站](https://outerwilds.fandom.com/wiki/Sun_Station)、[灰烬双星计划](https://outerwilds.fandom.com/wiki/Ash_Twin_Project)与[闯入者](https://outerwilds.fandom.com/wiki/Interloper)。
- [黑棘星与费尔德斯巴](https://outerwilds.fandom.com/wiki/Dark_Bramble)、[逃生舱与挪麦飞船](https://outerwilds.fandom.com/wiki/The_Vessel)。
