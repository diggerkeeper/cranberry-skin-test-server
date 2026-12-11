# Cranberry Skin Test Server

[English](README.md) · **简体中文** · [Français](README.fr.md)

**面向 H1Z1 自定义皮肤创作、穿戴展示与实际游戏验证的本地测试环境。**

Cranberry Skin Test Server 是基于 [Mixcria 的 H1Z1 Pre-Season 5 / Cranberry](https://github.com/Mixcria/h1z1-pre-season-5-project) 独立维护的修改版服务端，目标客户端为 Combat Update 之前的 2017 年 8 月 H1Z1: King of the Kill。它也是 [H1Z1 Asset Studio](https://github.com/diggerkeeper/h1z1-asset-studio) 的本地游戏验证配套项目。

[Asset Studio](https://github.com/diggerkeeper/h1z1-asset-studio) · [皮肤部署指南](https://github.com/diggerkeeper/h1z1-asset-studio/blob/main/CRANBERRY.md) · [技术修改说明](MODIFICATIONS.md) · [玩家指南](PLAYER-GUIDE.txt)

## 项目理念

Blender 中显示正确的皮肤，并不一定能在原版游戏引擎中正确显示。客户端需要在衣柜和对局中正确解析模型、贴图、材质特效、物品编号及动态外观数据。

本项目提供隔离的本地环境，让创作者能够在自身角色、武器和测试人偶上检查这些效果，并切换不同的天气及光照条件。目标是建立艺术创作与真实游戏渲染之间可重复的验证闭环，而不是提供公共匹配服务或替代官方游戏。

| 组成部分 | 职责 |
| --- | --- |
| H1Z1 Asset Studio | 浏览原版资源，使用 Blender 编辑模型、贴图与特效，生成兼容资产和皮肤注册数据。 |
| Cranberry Skin Test Server | 加载自定义注册及外观数据，为本地账号提供皮肤，并提供游戏内测试工具。 |
| 兼容的 H1Z1 客户端 | 实际渲染游戏资产与特效，验证外观、佩戴位置、可见性与表现。 |

**工作流：** 原版资产 → Blender 编辑 → Asset Studio 导入与打包 → Cranberry 本地部署 → 游戏内检查 → 继续修改。

## 核心功能

- **自定义衣柜：** 根据生成的模组数据注册受支持的新皮肤和模型，使本地账号可使用自定义物品及原版衣柜内容。
- **对局内皮肤：** 在受支持物品穿戴或手持时保留自定义贴图别名；支持为携带的武器应用皮肤。模组物品在适用时继承基础物品的菜单和数据表关联。
- **材质与外观：** 加载生成的动态外观数据和材质特效，保留原始兼容性数据表。
- **角色展示：** 四个人偶分别从正面、左侧、右侧和背面展示当前穿搭，自动跟随玩家的服装、武器及持枪姿态变化。
- **测试人偶：** 生成使用预设装备或玩家当前穿搭的测试角色，包括受支持的自定义皮肤和武器皮肤。
- **环境控制：** 在本地会话中切换天空、云层、雨和雾；可以使用带云层的 2017 年 8 月天空作为初始预设。
- **本地游玩：** 上游启动器支持本地账号、衣柜、Solo/Duos/Fives 与管理员控制的对局测试。本地账号及存档独立于在线账号。
- **兼容性修复：** 修复 255 字节多包长度解析歧义所导致的拾取武器后断线问题，并支持在赛前等待区执行适用的游戏内控制台指令。

## 游戏内测试指令

以下为本地开发及展示工具，并非用于公共服务器的指令。可用性取决于控制台权限与当前游戏状态。

| 指令 | 用途 |
| --- | --- |
| `/skins [filter] [page]` | 浏览皮肤目录。 |
| `/wear <item>` | 穿戴指定物品或应用受支持的武器皮肤。 |
| `/wear off <item\|category>` | 移除指定装备。 |
| `/model [distance]` | 显示四个穿着玩家当前装备的展示人偶。 |
| `/model refresh` / `/model clear` | 刷新或清除展示人偶。 |
| `/dummies [count] [spread] [rank] [me]` | 创建本地测试目标；可选 `me` 复制玩家当前穿搭。 |
| `/dummies dress me\|kit` / `/dummies clear` | 更换测试人偶装备或清除人偶。 |
| `/sky clear\|cloudy\|rain\|fog\|vivid\|none\|<preset>\|list\|reset` | 切换或查看天空预设。 |
| `/startmatch` | 管理员启动本地对局。 |

实现细节见 [MODIFICATIONS.md](MODIFICATIONS.md)。并非所有指令都能在任意状态执行。

## 与 Asset Studio 集成

1. 配置兼容的 Cranberry Local 环境，并备份本地数据。
2. 在 Asset Studio 中选择原版游戏模型，在 Blender 中编辑受支持的几何结构、贴图或材质特效。
3. 将编辑后的资产或资源包导入 Asset Studio，确认模板，关闭游戏与服务端后构建 Cranberry 内容。
4. 启动兼容的修改版服务端与客户端，在衣柜、角色和本地对局中检查皮肤。
5. 返回 Blender 继续优化，并按需重新构建自定义内容。

服务端通过 `CRANBERRY_SKIN_MODS` 指定 `skins.json`，同一目录下包含 `models.json` 和 `appearance.bin`。这些文件及对应的客户端资源由 Asset Studio 生成。原始资源、生成的客户端覆盖包必须与已安装的客户端匹配。

设置 `CRANBERRY_SKY=Aug2017Clear` 可使用受支持的原版带云天空。详见[完整集成及回滚指南](https://github.com/diggerkeeper/h1z1-asset-studio/blob/main/CRANBERRY.md)和[资源包文档](https://github.com/diggerkeeper/h1z1-asset-studio/blob/main/docs/ASSET_PIPELINE.md)。

## 安装与本地游玩

上游 Cranberry Local 面向 Windows 10/11 x64。[上游 Releases](https://github.com/Mixcria/h1z1-pre-season-5-project/releases) 提供基础启动器和服务端，不一定包含本仓库的修改。

1. 解压完整兼容的启动器/服务端 ZIP，打开 `Cranberry.Launcher.exe`。
2. 创建本地账号，首个账号保留管理员选项。
3. 使用 **Install / repair** 获取匹配的客户端，也可以在设置中选择已有的兼容安装。上游指南估计客户端下载约为 14.6 GB。
4. 如需测试自定义皮肤，按照上述集成指南安装由本仓库构建的修改版服务端。
5. 点击 **Play**，游玩期间保持启动器开启。

本地账号、设置、存档与默认 Game 目录位于 `%LOCALAPPDATA%\CranberryCommunity`。当前本地预览仅监听本机回环地址，不支持局域网或公开联机。完成安装后可以离线游玩，下载及更新需要网络。

上游签名玩家发行包支持自动更新和启动回退；普通开发构建不自动更新。不要认为上游更新源包含本项目的修改。详见[玩家指南](PLAYER-GUIDE.txt)与[发布流程](RELEASING.md)。

## 构建与验证

需要 Windows 和 .NET 10 SDK。

```powershell
./Build-Local.ps1 -Output ./artifacts/Cranberry-Local -Zip
dotnet test ./server/Cranberry.slnx -c Release
```

源码版本为 `0.2.0-preview.2`，修改基于该预览版本之后的上游 `main` 提交 `6156161`。部署前应重新构建并测试；自动化检查和编译成功不能代替实际客户端验证。

相关文档：[技术修改](MODIFICATIONS.md) · [贡献指南](CONTRIBUTING.md) · [发布流程](RELEASING.md) · [自动更新](docs/AUTOMATIC-UPDATES.md) · [恢复指南](docs/RESTORATION.md)。

## 适用范围与限制

这是针对特定历史客户端、仍在开发中的本地测试环境。自定义皮肤依赖兼容的模型、材质绑定、贴图别名、格式和客户端资源。并不保证所有原版着色器、模型变体、远距离 LOD 或任意自定义皮肤均可正确显示；需要逐项在实际客户端验证。本项目不提供官方在线账号集成、公开匹配或全新的完整游戏客户端。

## 致谢与许可

原始 Cranberry 项目由 **Mixcria** 开发，© 2026，采用 [MIT 许可证](LICENSE)。本仓库保留上游历史，修改代码采用相同许可证。本项目与 Mixcria 或 H1Z1 不存在官方隶属或背书关系。

代码的 MIT 许可证并不代表对游戏客户端、地图、模型、贴图或外部兼容性数据拥有普遍授权。来源和再分发限制见[第三方声明](THIRD-PARTY-NOTICES.md)。请在拥有相应权利与许可时使用游戏资产。

上游游戏演示：[Gameplay 1](https://www.youtube.com/watch?v=qL_Sh2vITYw) · [Gameplay 2](https://www.youtube.com/watch?v=W2wlguQvdXQ)。
