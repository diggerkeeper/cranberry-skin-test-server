<p align="center">
  <img src="docs/images/hero.webp" alt="Cranberry Skin Test Server" width="100%">
</p>

<p align="center"><a href="README.md">English</a> &nbsp;·&nbsp; <b>简体中文</b> &nbsp;·&nbsp; <a href="README.fr.md">Français</a></p>

<h2 align="center">从衣柜预览到实战，检查皮肤穿戴效果</h2>

<p align="center">在本机运行 Combat Update 前的 H1Z1: King of the Kill（2017 年 8 月版），对比衣柜、角色和局内的显示效果。</p>

<p align="center"><a href="https://github.com/diggerkeeper/cranberry-skin-test-server/releases/latest"><b>下载服务器</b></a> &nbsp; / &nbsp; <a href="https://github.com/diggerkeeper/h1z1-studio-hub/releases/latest">Studio Hub</a> &nbsp; / &nbsp; <a href="PLAYER-GUIDE.txt">玩家指南</a> &nbsp; / &nbsp; <a href="MODIFICATIONS.md">改动记录</a></p>

---

它基于 [Mixcria 的 Cranberry](https://github.com/Mixcria/h1z1-pre-season-5-project) 修改，是 [H1Z1 Asset Studio](https://github.com/diggerkeeper/h1z1-asset-studio-releases/blob/main/README.zh-CN.md) 的游戏内测试端：Studio 负责做皮肤，这个服务器负责加载，原版客户端负责画出来。

## 为什么需要它

在 Blender 里看着没问题的皮肤，进了游戏不一定对：客户端要找到正确的模型、贴图、材质特效、物品 ID 和外观数据。唯一可靠的检验就是游戏本身。这个服务器给你一个私密、可反复测试的地方：在自己的角色上、在展示模特上、在练习假人上，任何天气都行。

它是测试工具，不是公开的游戏服务。

## 功能

| | |
| --- | --- |
| **衣柜里有你的皮肤** | Asset Studio 生成的自定义皮肤和模型会出现在原版目录旁边，所有本地账号都拥有。 |
| **比赛中穿着、手持** | 物品穿在身上或拿在手里进入比赛时，自定义贴图不会丢；武器皮肤会套用到你捡起的武器上。 |
| **一键进游戏** | Asset Studio 的 **开始游戏** 按钮用本机所有者账号登录并直接启动游戏，跳过启动器登录。不用 Studio 时，`Start-Cranberry-FastPlay.cmd` 也能做到。 |
| **大厅秒退** | 在开赛前的大厅点退出，直接回到主菜单，不用等 10 秒倒计时。跳伞和比赛中仍保留倒计时。 |
| **快速开始** | 在主菜单、大厅或比赛里选一下，直接进入新的一局。毒圈、跳伞高度和地点都可以开关。 |
| **F8 面板** | 叠在游戏窗口上的菜单，用方向键操作：地点、皮肤、天气、机器人、载具等，不用输指令。 |
| **载具涂装** | 衣柜里每种载具都有自己的页面，包括 Asset Studio 做的涂装。选好的降落伞就是跳伞时用的那顶。 |
| **击杀框** | 显示每次击杀用的武器和它的皮肤，近战刀具也一样。 |
| **展示模特** | `/model` 在正面、左侧、右侧、背面摆出四个穿着你当前装扮的模特，你换装它们也跟着换。 |
| **练习假人** | `/dummies` 生成穿预设套装或穿你当前装扮（包括自定义皮肤）的靶子。 |
| **人机大逃杀** | 和最多 149 个机器人打完整的一局，单排、双排、五排都行：他们会搜东西、互相打、找掩体、开车，也穿皮肤。按 F8，选「人机大逃杀」。 |
| **随时换天气** | 游戏中切换天空、云、雨、雾；也可以每次都用 2017 年 8 月的天空开局。 |
| **本地游玩** | 本地账号，单排、双排、五排，管理员控制比赛。完全不影响你的线上账号。 |

## 测试指令

本地开发工具。能否使用取决于控制台权限和游戏状态。

| 指令 | 作用 |
| --- | --- |
| `/skins [筛选] [页码]` | 浏览皮肤目录。 |
| `/wear <物品>` | 穿上物品，或套用武器皮肤。 |
| `/wear off <物品\|分类>` | 脱下某件装备。 |
| `/model [距离]` · `/model refresh` · `/model clear` | 显示、刷新或移除四个展示模特。 |
| `/dummies [数量] [间距] [等级] [me]` | 生成练习靶子；加 `me` 让它们穿你的装扮。 |
| `/dummies dress me\|kit` · `/dummies clear` | 更换假人装扮，或移除假人。 |
| `/sky clear\|cloudy\|rain\|fog\|vivid\|none\|<预设>\|list\|reset` | 更换或查看天空。 |
| `/time dawn\|noon\|dusk\|night` · `/time 6:30` · `/time flow 60` | 设置一天中的时间，或让时间流动。 |
| `/startmatch` | 以管理员身份开始一局本地比赛。 |

## 快速开始

**配合 Asset Studio（推荐）。** 打开 Studio 的 **Cranberry** 页，按 **开始使用** 走：它会下载这个服务器、打开启动器让你安装对应客户端，并准备好资源库。之后每导入一个皮肤，点一下 **开始游戏** 就能看到。

**单独使用。**

1. 下载 [最新版本](https://github.com/diggerkeeper/cranberry-skin-test-server/releases/latest)，完整解压后运行 `Cranberry.Launcher.exe`（Windows 10/11 x64）。
2. 创建一个本地账号，第一个账号保持勾选管理员。
3. 点 **Install / Repair** 下载对应的客户端（约 14.6 GB），或者在设置里指向已有的兼容客户端。
4. 点 **Play**，游戏期间保持启动器开着。

账号、存档和默认游戏目录在 `%LOCALAPPDATA%\CranberryCommunity`。服务器只监听本机（不支持局域网或公网）。装好之后不联网也能玩。

**升级。** 关闭启动器和游戏，把新版本覆盖到你的 Cranberry Local 文件夹即可。账号和衣柜都会保留。

## 设置

启动启动器之前设置这些环境变量。

| 变量 | 默认 | 作用 |
| --- | --- | --- |
| `CRANBERRY_SKIN_MODS` | 由 Studio 设置 | 模组数据所在文件夹（`skins.json`、`models.json`、`appearance.bin`）。 |
| `CRANBERRY_SKY` | 上游天空 | `Aug2017Clear` 用正式服 8 月的天空和云开局。 |
| `CRANBERRY_WORN_EFFECTS` | 开 | `0` 关闭穿戴物品的材质特效（流动光效）；手持武器的特效不受影响。 |
| `CRANBERRY_LOBBY_EXIT_COUNTDOWN` | 关 | `1` 恢复开赛前大厅的 10 秒退出倒计时。 |
| `CRANBERRY_WARDROBE_RESTORE` | 开 | `0` 让角色穿初始装扮，而不是保存的衣柜搭配。 |

## 构建

需要 Windows 和 .NET 10 SDK。

```powershell
./Build-Local.ps1 -Output ./artifacts/Cranberry-Local -Zip
dotnet test ./server/Cranberry.slnx -c Release
```

基于上游 `0.2.0-preview.2`（提交 `6156161`）。测试通过不等于实际可玩：每个新构建都请在真实客户端里验证。参见 [技术改动](MODIFICATIONS.md) · [参与贡献](CONTRIBUTING.md) · [发布流程](RELEASING.md) · [自动更新](docs/AUTOMATIC-UPDATES.md) · [恢复](docs/RESTORATION.md)。

## 局限

这是针对一个历史客户端、仍在开发中的测试环境。自定义外观取决于兼容的模型、材质绑定、贴图格式和客户端文件。不保证完全还原所有着色器、所有模型变体和远处的 LOD。不提供官方账号接入、公开匹配，也不是新的游戏客户端。

## 致谢与许可

原版 Cranberry 由 **Mixcria** 开发，© 2026，采用 [MIT 许可证](LICENSE)。本仓库保留了上游历史，修改部分同样以 MIT 许可发布。本项目与 Mixcria 及 H1Z1 的权利人没有关联，也未获其认可。

MIT 许可只覆盖代码，不授予任何游戏客户端、地图、模型、贴图或其他游戏数据的权利，详见 [第三方声明](THIRD-PARTY-NOTICES.md)。请只在拥有相应权利的前提下使用游戏资源。
