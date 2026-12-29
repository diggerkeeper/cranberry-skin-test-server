<p align="center">
  <img src="docs/images/hero.webp" alt="Cranberry Skin Test Server" width="100%">
</p>

<p align="center"><b>English</b> &nbsp;·&nbsp; <a href="README.zh-CN.md">简体中文</a> &nbsp;·&nbsp; <a href="README.fr.md">Français</a></p>

<h2 align="center">See how a skin looks in motion</h2>

<p align="center">Compare the wardrobe preview with what your character wears in a match. Test locally in H1Z1: King of the Kill, August 2017, before the Combat Update.</p>

<p align="center"><a href="https://github.com/diggerkeeper/cranberry-skin-test-server/releases/latest"><b>Download server</b></a> &nbsp; / &nbsp; <a href="https://github.com/diggerkeeper/h1z1-studio-hub/releases/latest">Studio Hub</a> &nbsp; / &nbsp; <a href="PLAYER-GUIDE.txt">Player guide</a> &nbsp; / &nbsp; <a href="MODIFICATIONS.md">Changes</a></p>

---

It is a modified version of [Mixcria's Cranberry](https://github.com/Mixcria/h1z1-pre-season-5-project) and the in-game half of [H1Z1 Asset Studio](https://github.com/diggerkeeper/h1z1-asset-studio-releases): Studio makes the skin, this server loads it, the original client draws it.

## Why

A skin that looks right in Blender can still look wrong in the game: the client has to find the right model, textures, material effect, item IDs and appearance data. The only reliable test is the game itself. This server gives you a private, repeatable place to run that test, on your own character, on mannequins and on practice dummies, in any weather.

It is a testing tool, not a public game service.

## Features

| | |
| --- | --- |
| **Your skins in the wardrobe** | Custom skins and meshes built by Asset Studio appear next to the original catalogue, owned by every local account. |
| **Worn and held in a match** | Custom textures stay on when items are worn or carried in a match; weapon skins apply to the weapons you pick up. |
| **One-click play** | Asset Studio's **Play** button signs in with the local owner account and starts the game, skipping the launcher login. `Start-Cranberry-FastPlay.cmd` does the same without Studio. |
| **Instant lobby exit** | Leaving the pre-match lobby takes you straight back to the main menu, with no 10-second countdown. The drop and the match keep it. |
| **Quick start** | From the menu, the lobby or a match, one choice puts you straight into a new match. Gas, drop height and place are switches. |
| **F8 panel** | A menu over the game window, steered with the arrow keys: places, skins, weather, bots, vehicles and more, without typing commands. |
| **Vehicle paints** | Every vehicle has its own page in the wardrobe, paints made in Asset Studio included. The parachute you choose is the one you drop with. |
| **Kill box** | Shows the weapon of every kill in the skin it wears, blades included. |
| **Showcase mannequins** | `/model` shows four copies of your outfit, front, left, right and back, and they follow every change you make. |
| **Practice dummies** | `/dummies` spawns targets in a preset kit or in your own outfit, custom skins included. |
| **Bot battle royale** | A whole match against up to 149 bots, Solo, Duos or Fives: they loot, fight each other, take cover, drive, and wear skins. F8, Bot battle royale. |
| **Weather on demand** | Switch sky, clouds, rain and fog during a session; start every session with the August 2017 sky if you like. |
| **Local play** | Local accounts, Solo, Duos and Fives, and administrator match control. Nothing touches your online account. |

## Test commands

Local development tools. Availability depends on your console permissions and the game state.

| Command | What it does |
| --- | --- |
| `/skins [filter] [page]` | Browse the skin catalogue. |
| `/wear <item>` | Wear an item or apply a weapon skin. |
| `/wear off <item\|category>` | Take something off. |
| `/model [distance]` · `/model refresh` · `/model clear` | Show, refresh or remove the four mannequins. |
| `/dummies [count] [spread] [rank] [me]` | Spawn practice targets; `me` dresses them in your outfit. |
| `/dummies dress me\|kit` · `/dummies clear` | Change the dummies' outfit or remove them. |
| `/sky clear\|cloudy\|rain\|fog\|vivid\|none\|<preset>\|list\|reset` | Change or inspect the sky. |
| `/time dawn\|noon\|dusk\|night` · `/time 6:30` · `/time flow 60` | Set the time of day, or let it run. |
| `/startmatch` | Start a local match as administrator. |

## Get started

**With Asset Studio (recommended).** Open Studio's **Cranberry** page and follow **Get started**: it downloads this server, opens the launcher so you can install the matching client, and sets up the asset library. After that, every skin you import is one **Play** away.

**On its own.**

1. Download the [latest release](https://github.com/diggerkeeper/cranberry-skin-test-server/releases/latest), extract the whole ZIP and run `Cranberry.Launcher.exe` (Windows 10/11 x64).
2. Create a local account. Keep the administrator option on for the first one.
3. Press **Install / Repair** to download the matching client (about 14.6 GB), or point Settings at a compatible install.
4. Press **Play** and leave the launcher open while you play.

Accounts, saves and the default game folder live in `%LOCALAPPDATA%\CranberryCommunity`. The server listens on this PC only (no LAN or public play). Once installed, it runs without Internet.

**Upgrading.** Close the launcher and the game, then copy the new release over your Cranberry Local folder. Your accounts and wardrobe are kept.

## Settings

Set these environment variables before starting the launcher.

| Variable | Default | Effect |
| --- | --- | --- |
| `CRANBERRY_SKIN_MODS` | set by Studio | Folder with the mod data (`skins.json`, `models.json`, `appearance.bin`). |
| `CRANBERRY_SKY` | upstream sky | `Aug2017Clear` starts with the retail August sky and clouds. |
| `CRANBERRY_WORN_EFFECTS` | on | `0` turns off material effects (flowing shimmer) on worn items; the held weapon keeps its effect. |
| `CRANBERRY_LOBBY_EXIT_COUNTDOWN` | off | `1` brings back the 10-second exit countdown in the pre-match lobby. |
| `CRANBERRY_WARDROBE_RESTORE` | on | `0` starts characters in the starter outfit instead of their saved wardrobe. |

## Build

Windows with the .NET 10 SDK.

```powershell
./Build-Local.ps1 -Output ./artifacts/Cranberry-Local -Zip
dotnet test ./server/Cranberry.slnx -c Release
```

Based on upstream `0.2.0-preview.2` (commit `6156161`). Passing tests are not a playtest: always check a fresh build in the real client. See [Technical changes](MODIFICATIONS.md) · [Contributing](CONTRIBUTING.md) · [Releasing](RELEASING.md) · [Automatic updates](docs/AUTOMATIC-UPDATES.md) · [Restoration](docs/RESTORATION.md).

## Limits

A work-in-progress test environment for one historical client. Custom cosmetics depend on compatible geometry, material bindings, texture formats and client files. Full shader parity, every model variant and distant LODs are not guaranteed. No official account integration, no public matchmaking, no new game client.

## Credits and licence

Original Cranberry by **Mixcria**, © 2026, under the [MIT License](LICENSE). This repository keeps the upstream history and releases its changes under the same licence. It is not affiliated with or endorsed by Mixcria or the owners of H1Z1.

The MIT licence covers the code only. It grants no rights to game clients, maps, models, textures or other game data: see [Third-party notices](THIRD-PARTY-NOTICES.md). Use game assets only where you have the rights to do so.
