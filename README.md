# AlbionHub 客户端

基于 [Statistics Analysis Tool](https://github.com/Triky313/AlbionOnline-StatisticsAnalysis)（作者 Triky313，GPL-3.0）修改的 Albion Online 工具。SAT 原有的功能都保留（伤害统计、交易追踪、地下城、采集、制作、公会、组队……），另外多了一个 **AlbionHub** 页：用游戏市场窗口里看到的挂单更新 [albionhub.cn](https://albionhub.cn) 上的价格；连接账号后，还能把价格留给自己用，并记录你自己的买卖。

原版 SAT 的说明见 [docs/README-SAT.md](docs/README-SAT.md)。

## 传什么

**没连接账号**（1.0.8 起）：只传市场挂单，匿名补进网站的公开价格，所有人可见。每条只有物品、品质、城市、卖单/买单、价格、数量和时间；不带挂单编号、角色、账号、电脑名，也不带安装编号。AlbionHub 页的「匿名共享集市价格」可以关掉。1.0.8 之前的版本，没连接账号时什么都不传。

**连接账号后**：

| 内容 | 来源 | 网站上谁看得到 |
| --- | --- | --- |
| 市场挂单：物品、品质、城市、卖单/买单、价格、数量 | 你在游戏里打开市场时的列表 | 「私人数据」开着：只有你；关掉：补进公开价格（不带你的名字）。开关和网站「我的 → 客户端」里的是同一个 |
| 你的买卖：卖单/买单成交或过期、直接买卖 | SAT 的交易追踪（交易邮件要在游戏里点开一次） | 只有你，记进投资账本 |
| 角色 id、角色名、公会名 | 游戏登录信息 | 只有你（区分你的角色） |
| 你的游戏数据：每小时的声望、银币等收益（按野外、地下城、阿瓦隆之路等内容汇总），地下城的类型、等阶、用时、收益和队伍人数，战斗中你自己的伤害和治疗，采集的物品和数量 | SAT 的统计，每 5 分钟一次 | 只有你：网站「我的数据」。程序里「上传我的游戏数据」可以关掉 |

不传：你在哪张图、坐标和走过的路（1.0.6 起，挂单和买卖只带市场所在的城市），阿瓦隆之路的名字和连接，挂单人的名字，聊天，别的玩家的名字和位置。只在亚服上传。断开账号时如果「私人数据」开着，匿名共享会自动关掉，直到你自己打开。上传地址固定为 albionhub.cn，令牌用 Windows 的 DPAPI 加密存在本机（`%LOCALAPPDATA%\AlbionHubClient\token.bin`），只能上传、不能读取账号里的数据。在网站「我的 → 客户端」或程序里点「断开」都能立刻作废令牌。

## 安装

1. 安装 [Npcap](https://npcap.com/)（默认选项；装过的跳过）。
2. 从 [albionhub.cn/client](https://albionhub.cn/client) 或 [Releases](../../releases) 下载 `AlbionHub-Client-vX.Y.Z-windows-x64.exe` 安装：装在当前用户下，不要管理员权限，自带 .NET 运行库。每个版本附 `SHA256SUMS.txt`。
3. 第一次打开按设置指南走，一般一直点「下一步」就行：中文 Windows 默认简体中文，游戏目录自动查找（没找到时手动选），启动数据服务器默认亚服，追踪模式用 NPCap。
4. 不连接账号也能用：在游戏里打开市场，看到的价格几秒后更新到网站。
5. 要用私人数据、投资账本和「我的数据」：**AlbionHub** 页 → 连接网站账号 → 浏览器里登录 albionhub.cn → 核对配对码 → 允许。
6. 自动更新：启动时和每 6 小时问一次 albionhub.cn，有新版就下载、核对 SHA-256、静默安装并重开。

不想装这个程序，也可以用官方的 Albion Data Client 加 `-p` 参数把数据传到网站，地址在网站「我的 → 客户端」里生成。

## 风险

本程序只读取网络包，不改游戏、不发包、不自动操作，和 Albion Data Project 客户端、SAT 是同一类。游戏条款字面上禁止截取游戏数据，官方对这类只读工具长期没有处罚，但不作保证。使用风险自负。

## 改动说明（GPL-3.0 第 5 条）

2026-12-17 起由 AlbionHub 修改，基于 SAT v10.1.0（上游提交 fbaae064）。

- 新代码全部在 `src/StatisticsAnalysisTool/AlbionHub/`。
- 上游文件只改了几行：
  - `StatisticsAnalysisTool.Network`：新增 `IPacketObserver`，`AlbionParser`/`ReceiverBuilder` 加旁听接口（在 SAT 自己的处理之前看到每个包，不改包）；`PhotonParser` 遇到加密包和加密的应答时通知。
  - `Network/NetworkManager.cs`：挂上 AlbionHub 的旁听。
  - `App.xaml.cs`：启动和关闭时启动、停止上传。
  - `ViewModels/FirstStartGuideViewModel.cs`、`Common/UserSettings/SettingsObject.cs`：首次启动的默认值（中文 Windows 用中文、亚服、自动查找游戏目录）。
  - `Trade/TradeController.cs`：新增 `TradesAdded` 事件。
  - `Common/ApiController.cs`：去掉"接受任何证书"，恢复 HTTPS 证书校验。
  - `Views/MainWindow.xaml`：AlbionHub 页、窗口标题。
  - 名称和图标：`AssemblyInfo.cs`、`SystemTrayService.cs`、`ShortcutController.cs`、`MainStyles.xaml`、项目文件里的图标。
  - `Common/AppDataPaths.cs`：数据目录改为 `%LOCALAPPDATA%\AlbionHubClient`，和装着的原版 SAT 分开。
  - 更新：关闭原版 SAT 的后台自动更新（否则会被"更新"回原版），改由 `AlbionHub/AlbionHubUpdater.cs` 从 albionhub.cn 自动更新；设置页的「检查更新」也走这里。
- 安装包 `.github/installers/albionhub-installer.iss` 用新的 AppId，不会覆盖原版 SAT。

## 编译

需要 .NET SDK 10.0.100 或更新（见 `src/global.json`）。

```
dotnet build src/StatisticsAnalysisTool.sln -c Debug -p:Platform=x64
dotnet test src/StatisticsAnalysisTool.UnitTests/StatisticsAnalysisTool.UnitTests.csproj -c Release -p:Platform=x64
```

发布：版本号写在 `AlbionHubApi.ModuleVersion`，推送同号的标签 `ah-vX.Y.Z`，GitHub Actions（`.github/workflows/albionhub-build.yml`）编译、测试、打包并建立 Release。

网站接口：`POST /api/client/device`、`POST /api/client/token`（设备码配对）、`GET /api/client/v1/me`、`GET /api/client/v1/config`、`POST /api/client/v1/public`（gzip JSON，没连接账号时的挂单，不带令牌）、`POST /api/client/v1/private`（「私人数据」开关）、`POST /api/client/v1/upload`（gzip JSON）、`POST /api/client/v1/stats`（gzip JSON，游戏数据）、`DELETE /api/client/v1/token`。

## 许可

GPL-3.0，与 SAT 相同，见 [LICENSE](LICENSE)。不提供任何担保。原作者 Triky313 保留其版权；AlbionHub 的改动同样按 GPL-3.0 发布。

---

**AlbionHub Client** is a modified [Statistics Analysis Tool](https://github.com/Triky313/AlbionOnline-StatisticsAnalysis) by Triky313 (GPL-3.0). It adds an AlbionHub tab that uploads the market orders you see in game to albionhub.cn: without an account anonymously to the public prices (since 1.0.8, with a switch), with an account also your own trades and your own play stats (Asia server only; since 1.0.6 never which map you are on; order owners' names are never read or sent). All SAT features are kept. Issues about this build belong here, not in the upstream SAT repository.
