# Cranberry Skin Test Server

**English** · [简体中文](README.zh-CN.md) · [Français](README.fr.md)

**A local H1Z1 environment for creating, wearing and validating custom cosmetics in the actual game client.**

Cranberry Skin Test Server is an independently maintained modification of [Mixcria's H1Z1 Pre-Season 5 / Cranberry](https://github.com/Mixcria/h1z1-pre-season-5-project), targeting the August 2017 H1Z1: King of the Kill client, before the Combat Update. It is the local in-game testing counterpart of [H1Z1 Asset Studio](https://github.com/diggerkeeper/h1z1-asset-studio).

[Asset Studio](https://github.com/diggerkeeper/h1z1-asset-studio) · [Skin deployment guide](https://github.com/diggerkeeper/h1z1-asset-studio/blob/main/CRANBERRY.md) · [Technical modifications](MODIFICATIONS.md) · [Player guide](PLAYER-GUIDE.txt)

## Project concept

A cosmetic that looks correct in Blender is not necessarily correct in the original game engine. The client must resolve the intended model, textures, material effects, item identifiers and appearance data, both in the wardrobe and during a match.

This project provides an isolated local environment in which creators can inspect those results on their own character, weapons and test mannequins, under different weather and lighting conditions. The aim is a repeatable feedback loop between artistic creation and actual game rendering, not a public matchmaking service or a replacement for the official game.

| Component | Responsibility |
| --- | --- |
| H1Z1 Asset Studio | Browse original resources, edit models and textures with Blender, configure effects, generate compatible assets and skin registrations. |
| Cranberry Skin Test Server | Load custom registrations and appearance data, expose cosmetics to local accounts and provide in-game testing controls. |
| Compatible H1Z1 client | Render the actual game assets and effects; verify appearance, fitting, visibility and behavior. |

**Workflow:** original asset → Blender editing → Asset Studio import and packaging → Cranberry local deployment → in-game inspection → further editing.

## Main features

- **Custom wardrobe content:** register supported custom skins and meshes using generated mod data; make mod items available to local accounts alongside the original catalogue.
- **In-match cosmetic support:** preserve custom texture aliases when supported items are worn or held in a match, and apply weapon skins to carried weapons. Mod items use their base item's menu and datasheet associations where applicable.
- **Material appearance integration:** load generated appearance rows and material effects while preserving the original compatibility table.
- **Character showcase:** four mannequins display the current outfit from front, left, right and back. They follow changes to the player's clothing, weapon and stance.
- **Practice dummies:** spawn test characters using a predefined kit or the player's current outfit, including supported imported cosmetics and weapon skins.
- **Environment control:** change sky, clouds, rain and fog during a local session; an August 2017 sky with clouds can be selected as the startup preset.
- **Local play:** the upstream launcher supports local accounts, wardrobe access, Solo/Duos/Fives and administrator-controlled match testing. Accounts and saves remain separate from online accounts.
- **Compatibility fixes:** includes a transport parsing correction for an ambiguous 255-byte multi-packet length, addressing a disconnection observed during weapon pickups, and support for applicable in-world console commands in the pregame waiting area.

## In-game testing commands

These are local development and inspection tools, not commands for use on public game servers. Availability depends on console permissions and game state.

| Command | Purpose |
| --- | --- |
| `/skins [filter] [page]` | Browse the skin catalogue. |
| `/wear <item>` | Equip an item or apply a supported weapon skin. |
| `/wear off <item\|category>` | Remove selected equipment. |
| `/model [distance]` | Display four mannequins wearing the player's current outfit. |
| `/model refresh` / `/model clear` | Refresh or remove the showcase. |
| `/dummies [count] [spread] [rank] [me]` | Create local practice targets; the optional `me` copies the current outfit. |
| `/dummies dress me\|kit` / `/dummies clear` | Change the dummy outfit or remove the targets. |
| `/sky clear\|cloudy\|rain\|fog\|vivid\|none\|<preset>\|list\|reset` | Change or inspect the sky preset. |
| `/startmatch` | Start a local match as administrator. |

See [MODIFICATIONS.md](MODIFICATIONS.md) for the implementation details. Not every command is available in every state.

## Connecting Asset Studio

1. Configure a compatible Cranberry Local installation and back up its local data.
2. In Asset Studio, open an original game model in Blender and edit the supported geometry, textures or material effects.
3. Import the edited asset or package into Asset Studio, confirm its template and build for Cranberry with the game and server closed.
4. Start the compatible modified server and client. Inspect the skin in the wardrobe, on the character and in a local match.
5. Return to Blender to refine the result. Rebuild the custom content as required.

The server-side mod loader uses `CRANBERRY_SKIN_MODS` to locate `skins.json`, with `models.json` and `appearance.bin` beside it. Asset Studio generates these files and the corresponding client resources. The original game data and generated client overlays must match the installed client.

Set `CRANBERRY_SKY=Aug2017Clear` for the supported retail August sky with clouds. See the [complete integration and rollback guide](https://github.com/diggerkeeper/h1z1-asset-studio/blob/main/CRANBERRY.md) and [asset package documentation](https://github.com/diggerkeeper/h1z1-asset-studio/blob/main/docs/ASSET_PIPELINE.md).

## Installation and local play

The upstream Cranberry Local package targets Windows 10/11 x64. Its [upstream releases](https://github.com/Mixcria/h1z1-pre-season-5-project/releases) provide the baseline launcher/server, not necessarily this repository's modifications.

1. Extract the complete compatible launcher/server ZIP and open `Cranberry.Launcher.exe`.
2. Create a local account, keeping the administrator option enabled for the first account.
3. Use **Install / repair** to obtain the matching client, or select an existing compatible installation in Settings. The upstream guide estimates the download at approximately 14.6 GB.
4. For custom skin testing, install the modified server built from this repository according to the linked integration guide.
5. Click **Play** and keep the launcher open during the session.

Local accounts, settings, saves and the default Game directory are stored under `%LOCALAPPDATA%\CranberryCommunity`. The current local preview binds to loopback; LAN/public play is not supported. After complete installation, local play can work without Internet access; downloads and updates require connectivity.

Upstream signed player packages support automatic updates and startup rollback; ordinary developer builds do not auto-update. Do not assume the upstream update feed contains this project's modifications. See [Player guide](PLAYER-GUIDE.txt) and [Releasing](RELEASING.md).

## Build and verification

Requires Windows and the .NET 10 SDK.

```powershell
./Build-Local.ps1 -Output ./artifacts/Cranberry-Local -Zip
dotnet test ./server/Cranberry.slnx -c Release
```

The source version is `0.2.0-preview.2`, with modifications based on upstream `main` at commit `6156161` (after that preview). Build and test a fresh package before deployment. Automated checks and successful compilation do not replace a real-client playtest.

Useful references: [Technical changes](MODIFICATIONS.md) · [Contributing](CONTRIBUTING.md) · [Release process](RELEASING.md) · [Automatic updates](docs/AUTOMATIC-UPDATES.md) · [Restoration](docs/RESTORATION.md).

## Scope and limitations

This is a work-in-progress local testing environment for a specific historical client. Custom cosmetics depend on compatible geometry, material bindings, aliases, texture formats and client-side files. Full shader parity, all model variants, distant LODs and every possible cosmetic are not guaranteed. Verify each asset in the actual client. This project does not provide official online account integration, public matchmaking or a complete new game client.

## Credits and licensing

The original Cranberry project is by **Mixcria**, © 2026, licensed under the [MIT License](LICENSE); this repository retains the upstream history and licenses its modifications under the same license. It is not affiliated with or endorsed by Mixcria or H1Z1.

The MIT license for the code does not grant blanket rights to game clients, maps, models, textures or external compatibility data. See [Third-party notices](THIRD-PARTY-NOTICES.md) for provenance and redistribution limitations. Use game assets only with appropriate rights and permissions.

Upstream gameplay references: [Gameplay 1](https://www.youtube.com/watch?v=qL_Sh2vITYw) · [Gameplay 2](https://www.youtube.com/watch?v=W2wlguQvdXQ).
