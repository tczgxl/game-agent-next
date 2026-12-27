# 英雄联盟 · 本地对局摘要示例

这是一个可选的开发示例，用来演示第二款游戏怎样适配寻迹的 `/v1/state`。它仅请求 Riot 的本机 `/liveclientdata/gamestats`，把地图、模式与对局秒数传给寻迹。手动启动，独立运行，不需要注册寻迹账号。不会读取聊天、玩家名单、账户凭据、客户端私有接口或游戏内存，也不操作游戏。

1. 准备 Windows 和 Node.js 22 或更高版本。在 [Riot 官方文档](https://developer.riotgames.com/docs/lol#game-client-api) 的 Game Client API 一节下载 [Riot 根证书](https://static.developer.riotgames.com/docs/lol/riotgames.pem)。将其存放在代码库外，仅供本示例验证 HTTPS，不改系统证书设置。
2. 在项目根目录先运行 `node tools/LeagueSummary/bridge.cjs --self-test`。这一步使用合成数据，不连接游戏。
3. 进入单个真实对局后，运行以下命令，把路径换成证书所在位置。

```powershell
node tools/LeagueSummary/bridge.cjs "D:\certs\riotgames.pem" 38746
```

4. 在寻迹将「英雄联盟」的目标进程配置为 `League of Legends`，绑定本次对局窗口。打开全局状态输入和该游戏的读取权限，在 API 接入选择本机端口 38746。可关闭外部模型及分享。独立大厅进程 `LeagueClientUx` 不提供这份对局摘要。
5. 按 Ctrl+C 停止。应用重启或进入另一局后重新绑定。若证书、地图字段、进程或时效不匹配，请检查日志提示并停止使用旧数据。

接口仅监听 127.0.0.1。进程名与时间检查用于减少串用，无法证明本机服务的身份。相同进程的不同玩法仍需另做校验。示例不支持云顶之弈。分发接入 Riot 服务的产品前，请核对 [Riot 开发者政策](https://developer.riotgames.com/policies/general) 及相关产品要求。项目独立开发，未经 Riot Games 赞助或认可。
