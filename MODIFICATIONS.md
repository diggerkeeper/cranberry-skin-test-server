# Modifications to Cranberry

Base: Mixcria/h1z1-pre-season-5-project `main` @ `6156161`. All changes are in the zone server (`server/src`) plus a small `smoke/` check program.

## Local skin mods
- `CranberrySkinMods.cs` (new): reads `CRANBERRY_SKIN_MODS` (a `skins.json`, with `models.json` and `appearance.bin` beside it) and adds new reward/account items, new model ids and their appearance rows to the August catalogues.
- `AugustSkinCatalog.g.cs`, `AugustAssetIndex.g.cs`, `AugustModelCatalog.g.cs`, `AugustDynamicAppearanceTable.cs`, `AugustMaterialEffects.cs`, `Economy/AccountEconomyModels.cs`, `AccountItemPackets.cs`, `ZoneService.cs`: mod items appear in the wardrobe, are owned, have names/effects, and their appearance rows are merged after the table checksum check.
- `Appearance/AugustWornSkins.cs`, `Appearance/AugustWornVisuals.cs`, `ZoneService.cs`: a mod skin keeps its own texture alias when worn or held in a match (stock skins still send "Default").

## Mod skins in the store
- `skins.json` entries may carry `Acquire` (`{"Mode": "free" | "crowns" | "skulls", "Price": n}`), `NameId` and
  `ImageSet` (the client name text and icon the builder wrote). Free skins stay owned by every account and are
  listed in the store as owned; crowns/skulls skins are sold there (bundle 70000 + account item id, store
  category 13) and owned once bought (`CranberrySkinMods.StoreOffers`, `ExtendCatalog`).
- `Economy/EconomyCatalog.cs`: the default catalogue includes the mod skins; `EconomyPurchaseService.cs`: their
  offers are added, a cosmetic sold for Crowns is granted directly (no crate consumed), and buying a cosmetic
  the account already owns (or every account owns) is refused.

## Console commands
- `/wear <item>` / `/wear off <item|category>` and `/skins [filter] [page]` (`SkinCommands.cs`, `ZoneService.ConsoleSkins.cs`).
- `/dummies [count] [spread] [rank] [me]` / `/dummies dress me|kit` / `/dummies clear`: scatter full-kit practice dummies in front of the player; `me` dresses them in the caller's current outfit (wardrobe, imported skins, weapon skin) (`DummyCommands.cs`, `Combat/PracticeTarget.cs`, `Combat/PracticeTargetKit.cs`).
- `/model [distance]` / `/model refresh` / `/model clear`: four mannequins in a row in front of the player (front, left, right and back view) with the player's own body, wearing exactly his current dress and nothing else, holding his gun in his weapon stance; dress, gun and stance changes follow automatically (`ModelCommands.cs`, `ZoneService.Mannequins.cs`).
- `/wear <weapon skin>` in a match puts the skin on the weapon in hand (or the first one carried), as the inventory's Skin action does (`ZoneService.ConsoleSkins.cs`).
- `/sky clear|cloudy|rain|fog|vivid|none|<preset>|list|reset`: switch clouds, fog and rain live for everyone (`SkyCommands.cs`).
- `/time` (owner) shows the server sky clock. Set and freeze UTC with `/time 6:30` or `/time dawn|noon|dusk|night` (06/12/18/22). `/time flow 60` advances one game minute per second, `/time freeze` stops it and `/time reset` restores frozen noon. Updates go to connected players and future zone handshakes until restart. If the client keeps its first sun angle, re-enter the zone on the same server.
- Wiring: `DevConsole/ConsoleContext.cs`, `DevConsole/Commands/CommandCatalog.cs`, `ZoneService.Console.cs`.

## Transport fix
- `Cranberry.Transport/SoeConnection.cs`: the August client writes a 255-byte multi-packet sub-packet length as a single `FF` byte; it was read as the varint escape, which misaligned the packet and dropped the session (seen right after weapon pickups). Both readings are now tried and the one that consumes the packet exactly is kept.

## Keep me signed in (launcher)
- The sign-in page has **Keep me signed in on this PC** (on by default). After a password sign-in the launcher asks `/api/remember` for a 180-day device token and keeps it encrypted with Windows DPAPI for the current Windows user, next to its settings (`<settings>.json.signin`, tied to the server URL). The password is never stored.
- On start, once the server is up, it signs in with `/api/login/remembered`. An expired or revoked token clears the file and asks for the password again.
- `Start-Cranberry-FastPlay.cmd` (`CRANBERRY_LOCAL_FAST_PLAY=1`): after the remembered sign-in the launcher presses Play itself and minimises (it has to stay open for the encrypted game connection and voice).
- Fast play needs no password on the host PC: the launcher starts minimised and signs the local owner account in through `/api/login/owner` with the owner code from `launcher-host.json` (this Windows user's data folder; the endpoint answers loopback callers only). It falls back to the remembered token, and shows the window only when a sign-in needs the user. Asset Studio's Play button starts it this way.
- A remembered token is now forgotten only when the server refuses it (401); a busy, rate-limited or restarting server keeps it for the next start (it used to be cleared by any error).
- Leaving the pre-match lobby ("Waiting for players") is immediate: Exit goes straight back to the main menu, without the 10 s cast (`CRANBERRY_LOBBY_EXIT_COUNTDOWN=1` restores it). The drop and the match keep the countdown.
- Vehicles from Asset Studio have headlights, horn, boost flames, damage smoke and a wreck of their own (`new-vehicles.json`: Lights, Horn, Boost, Damage, Wreck; without them those of the base vehicle).
- A client that never finishes loading its own character on the way into a match gets its clothes sent again, twice at most (`ZoneService.DressStuckClient`).
- Worn skins carry their material effect (on by default; `CRANBERRY_WORN_EFFECTS=0` turns it off): the wardrobe, Gear editor previews and pickup attachments send `effectId` like the held weapon does. It was off for a day because the character vanished in testing; that was the skull-mask skins' LOD alias rows (fixed in Studio 0.49.102), not the effects.
- Worn skin effects show on arrival in the pre-match lobby: once the inventory exists, a worn item with a material effect gets it on its slot (the wardrobe attachment a bootstrapped item keeps had none) and through the same per-slot 94/02 update a pickup sends, after an effect-free full dress as the baseline. Before, the effect appeared only after dropping the item and picking it up again (`ZoneService.RefreshWornEffects`).
- Studio mesh skins on female characters: appearance rows whose model is a Studio mesh (mods/models.json ids) are now ordered for the wearer's body like the August ones. Before, the male row came first, a female character got the male mesh and the client dropped her whole model (`AugustDynamicAppearanceTable.BakedGenderOfRow`, `CranberrySkinMods.ModelFileFor`).
- Server: `SocialStore.Remember.cs` keeps only SHA-256 digests in `state/launcher/remembered.json` (at most 8 per account). Changing the password revokes them all for that account; Sign out revokes this PC's (`/api/remember/forget`).
- Files: `launcher/src/Cranberry.Launcher/RememberedSignIn.cs`, `MainForm.cs`, `MainForm.Layout.cs`, `MainForm.LocalHost.cs`, both `Contracts.cs` (`RememberToken`), `LauncherHost.cs`, `SocialStore.cs`; tests `RememberSignInTests.cs`.

## Configuration
- `CRANBERRY_SKIN_MODS=<path to skins.json>` enables the skin mods.
- `CRANBERRY_SKY=Aug2017Clear` starts with the retail August 2017 sky including clouds (upstream default is cloudless).
- `CRANBERRY_TIME_HOUR` sets the initial UTC hour (0..23). Omit it to keep the preset hour, normally 12.
- `CRANBERRY_TIME_FLOW` sets game seconds per real second (positive, e.g. 60, or 0 for frozen). Defaults to 0. Match timers are independent.
- A weapon skin with its own Studio mesh is drawn with that mesh when it applies to a picked-up weapon. Before, only its appearance rows were swapped in, so a looted combat knife with a custom knife selected stayed the stock mesh, untextured white (`ZoneService.BuildActiveHandAttachment`, `CranberrySkinMods.HasOwnMesh`).
- A dropped weapon skin lies on the ground as the weapon it skins instead of a burlap bag (`DroppedItemCatalogue.TryGet`).

## Local testing (skin.15)
- Skinned melee weapons swing again: a Studio skin's id was missing from the ability manager, so the client had no ability to animate (`AbilityPackets`). A slot-1 weapon with its own ability no longer stands behind the hardcoded machete entry.
- F8 panel rewritten (`launcher/.../GamePanel.cs`): a multi-level menu drawn over the game window, steered with the arrow keys. It never takes the focus. The server answers it with `reply`, `state`, `places` and `skins` files (`ZoneService.Studio.cs`).
- The managed local edition opens matches without gas, 60 m above the parking spot nearest a random town's loot; gas, height and place are switches in the panel and are kept in `state/wardrobe/local-play.json` (`ZoneService.LocalPlay.cs`). "Quick start" goes from menu, lobby or match straight into a new match.
- Emotes can be put on the F keys from Appearance > Emotes and are kept per character (`EmoteLoadout`, `ZoneService.HandleEmoteSelection`; request ac/36).
- Menu vehicle previews carry the same draw distance as cars on the map. The panel can repaint the nearest car.
- Returning from a match to the lobby re-places the character once it has loaded, against the invisible-character bug; the panel has the same reset as a button.

## Local testing (skin.16)
- Quick start from the main menu no longer hangs on the loading screen. Zoning a client that never pressed PLAY left it in its menu state; the panel now asks for PLAY and starts the match by itself once the lobby is up, and gives the client 2.5 s on its feet before the drop (`ZoneService.LocalPlay.cs`).
- Bots move the way they face, at the speeds a player has (run 4.3, sprint 6.03, aimed 1.5 m/s). They used to slide sideways while facing the player, so the client's prediction and the next record disagreed ten times a second and the body flickered. They raise the rifle (`Character.WeaponStance` 2) 0.7 s before firing (`CombatBot.cs`, `BotMovement.cs`).
- The vehicle page can be opened for every vehicle: the client builds its category column from the selected skins only, so a vehicle without a choice is now listed with its first owned paint (`ZoneService.VehicleSkins.cs`). The chosen parachute is the one you drop with.
- Vehicle paints made in Asset Studio: `mods/vehicles.json` (`CranberrySkinMods.Vehicles`, `VehicleSkinCatalog.All`).
- Game language: the launcher passes the language in `%LOCALAPPDATA%/CranberryCommunity/game-language.txt` to the client when its text files are installed (`GameProcess.GameLocale`).

## Kill box shows the blade (skin.17)
- A melee kill of a player sends the held weapon in the kill feed, in the skin it wears; before, the box had no
  picture (`ZoneService.Scoring.cs`). Bots killed with a skinned blade show the skin instead of the plain weapon.
  The skin travels with the hit: `MeleeArm.Handle` / `ResolveTriggerSwing` take the displayed item, as shots do.

## Alt look (experimental; off at every start since skin.20)
- F8 > Skin testing (also under Player): "Alt look: stay still" keeps the character's pose while Alt is held, "Alt look: no angle limit" lets
  the camera go all the way round. Both change the third-person controller of the running game in memory (`AltLook.cs`, `GamePanel.cs`).
- The August client checks that part of its own code and ends itself some minutes after it differs: every crash dump with a switch on
  stops at the same place. skin.18 kept the switch and skin.19 turned it on by itself; since skin.20 both are off at every start, are
  not saved (`alt-look.txt` is no longer read), and say so when they are turned on.

## Worn particle effects and library skins (skin.21)
- `ZoneService.WornComposites.cs` (new): items with a composite effect (mist, smoke, fire, rainbow, glowing eyes) show it on whoever
  wears them. The client does not start these by itself, so the server sends `AddEffectTagCompositeEffect` in the menu, the lobby
  and the match, for the player and for players that come into view, and `RemoveEffectTagCompositeEffect` when the item comes off.
  On by default; `CRANBERRY_WORN_PARTICLES=0` turns it off.
- Five masks of the August client have such an effect without anything having played it before: 3439, 3440, 3727, 3862, 3900.
- `skins.json` entries may carry `Composite` (the effect's id) and `Library: true` (a skin of the Asset Library shown in Asset
  Studio, up to several hundred): owned and worn like the others, but not listed in the store or the F8 panel.

## One wrong entry no longer turns every skin white (skin.22)
- `CranberrySkinMods.Merge`: an item that `mods/appearance.bin` and the release's `dynamicAppearance.bin` both list is taken from the
  mod, once. Such an item (Asset Studio 0.49.129 wrote about 660 of them for the skins of a newer game's library) made the server drop
  the whole table before: every skin of the game was white or grey and some characters stood there naked.
- If the merged table is still not usable, the server now takes the release's own table and leaves the mods' part out, instead of
  falling back to the starter palette. The first lines of the log say so.

## Worn particles sit on the body (skin.22)
- The client puts a body together anew after every dress packet. Effects that were started before that hung beside the head, did not
  move with it or were not seen until something was picked up a few times. They are now put on again 0.9 s and 4 s after the last dress
  (`ZoneService.WornComposites.cs`), for the wearer and for everybody who sees them, and the same time after a player comes into view.
- Dummies in the player's clothes (`/dummies ... me`, `/dummies dress me`) and `/model` mannequins show the particles too.

## Vehicles of one's own (skin.23)
- H1Z1 Asset Studio writes `mods/new-vehicles.json`: vehicles with a model of their own, each with its own id (101 and up) and row in the
  client's `Vehicles.txt`, built like one of the game's (`Base`). They join the roster (`VehicleRoster.With`), are spawned by `/car <id>` or
  `/car <name>` and from F8 > Vehicles, and can take a share of their base's places on the map (`Share`, off by default).
- On the wire they have their own id and model. Engine, lights, horn, turbo, trunk, wreck and damage effects are the base's
  (`VehicleDefinition.BaseId`). Health and tank are a percentage of the base's.
- Without the file nothing changes: the roster, the parking plan and every packet are as before.
- skin.24: the F8 panel may send `car <id>`. In skin.23 its rows for own vehicles did nothing at all, as the list of allowed commands knew only the
  game's four; a refused row now says so in the panel and the log.

## Clouds that do not stand in rows (skin.23)
- `/sky clear`, `cloudy`, `rain`, `fog` and `vivid` (also in the F8 panel) mix more cloud channels in two layers whose pictures repeat at
  frequencies that never line up. `/sky retail` and the full preset names are the August 2017 skies as they were. The default stays the cloudless sky.

## Textures the client does not have (skin.25)
- The captured appearance table names 317 textures no August pack holds. The client never finishes an actor one of them belongs to and holds up everything
  the character wears: naked in the menu, gone in a match (seen with the Blue and Black Hoodie, 2376). `AugustAbsentTextures` puts a neutral texture there
  and switches the layer off. The base Magnum, M9 and Nautilus were repaired like this before, one by one. Paints of vehicles are left as they are.

## Bringing a faded-out character back (skin.25)
- "My character is invisible" in the F8 panel, and the return to the lobby, also stand doors around the player for 1.2 seconds. They push the camera up to
  the character and let it go, which is what makes the client show it again. Only that client is told of them.

## Twitch and Pro Gamer hoodies in their colours (skin.25)
- The capture tints both through one channel of their picture, so the first is grey and the white of the second light blue. Their shader groups (1568,
  1573) now show the picture as it is, like group 1572 does, which is what the game's own icons show.

## One flame for the boost of an own vehicle (skin.26)
- The driver's client draws the boost of the vehicle an own one is laid on by itself (`ClientEffects.txt`, Turbo). The server takes that one away again, so
  only the flame at the pipes set in Asset Studio is left.

## Places on the body of one's own (skin.27)
- A skin in `mods/skins.json` may name a body slot of its own (`Slot`, 120 to 255) and a wardrobe page (`Category`, its prototype item): wings, a shoulder
  piece, a tail. It is then worn there beside everything else instead of in its base's place (`CranberrySkinMods.Extend`). H1Z1 Asset Studio writes both
  and the matching rows of the client's `EquipmentSlotDefinitions`, `SkinItemSlot`, `SkinItemSlotItem` and `FirstPersonSlots` tables.
- Without such skins nothing changes. A slot below 120 is ignored.

## Axes, tools, bows and grenades in the wardrobe (skin.28)
- `mods/weapons.json` (written by H1Z1 Asset Studio beside the client's rows) lists things of the game that are held in the hand and had no place in the
  wardrobe: 43 items in 30 cells. They join `AugustSkinCatalog.Weapons`, every account owns them, the store shows them as owned, and skins may use them as `Base`.
- What is chosen in those cells is handed to the player 1.5 s after the landing, like `/give` (`ZoneService.WardrobeWeapons.cs`): what does not fit lies at the
  player's feet. `/wear` with one of them in a match gives it as well.
- Items marked `Held` (flashlight, binoculars, handcuffs, medical and food) count as the hatchet's item class, so they take a weapon key.
- `MeleeArm`: hatchets, axes, katanas and the spear hit like blades; bats, pipes, the branch, guitar, hammer, wrench and torches like blunt weapons.
- The two appearance rows of the crossbow (2246) that name a model the August client lacks are left out.
- Without `weapons.json` only the last two points change anything.

## Weapon skins on the back, on the ground and on others (skin.28)
- `AugustWornSkins.TryResolve`: a skin with a mesh of its own may change a looted weapon's shape, so a new gun is on the back at once and not only after
  it was dropped and picked up; `AugustWornVisuals` finds the mesh of a gun that was given by its skin's id.
- `ApplyActiveHandVisual` uses the same fallback as the draw sequence (`TryResolveSkinMesh`): other players and the `/model` bodies hold such a gun too.
- `mods/skins.json` "Ground": the Models.txt id of the skin lying on the ground, used when it is dropped or spawned (`DroppedItemCatalogue`).
- `/ammo` and `/drop hand` take the weapon the inventory has in the hand; they only knew the starter weapon. The F8 menu has .308 rounds, arrows, and the
  weapons of the wardrobe.

## Wardrobe choices, throwables, hoods (skin.29)
- `AugustWardrobe.cs`: the added cells accept what is chosen in them, although the client names category 83 for all of them; before, nothing chosen there was ever handed over. `CranberrySkinMods.cs`: the binoculars are not handed over again, they have key 5 to themselves. `ZoneService.WardrobeWeapons.cs`: what is already carried is not given twice.
- `Weapons/AugustThrowables.cs`, `ZoneService.Throwables.cs`, `Combat/*`: the brick and the road flare are thrown like the grenades, with the client's own projectile, model and effects. The brick hits once and stays on the ground, the flare burns for a minute. The next throwable in the bag goes on key 4 after a throw (`RefillThrowableKey`), and one equipped from the bag replaces what is on that key (`Inventory/ItemVerbs.cs`).
- `Inventory/DroppedItemCatalogue.cs`: tools, axes and other hand weapons lie on the ground as their own model.
- `AugustDynamicAppearanceTable.cs`, `ZoneService.cs`: a hood goes up or down by the mesh of each row, so parkas and the skins based on them change their model as hoodies do. `/hood` (also in the F8 menu) does it without the inventory. A hood stays down while a hat or helmet is worn.

## Throws and weather (skin.30)
- `rulings/throwables.json` (`ThrowWindupMs` 400 -> 765): a throwable leaves the hand when the arm comes forward, as in the captured modes with the grenades' own timings; it used to fly while the arm was still going back.
- `ZoneService.Throwables.cs`: after the last one of a kind the empty hand waits 0.9 s (`ThrowFollowThroughMs`), so the throw is not cut off. Asset Studio gives the brick and the flare the grenades' stance in the client files.
- `mods/vehicles.json` may hold paints for the police car, and entries with `Look` for vehicles of one's own: those have a page of their own among the vehicles of the main menu, where one of several looks is chosen. A look is an own vehicle itself; the preview and `/car <id>` take the chosen one (`VehicleSkinState.LookFor`, `ZoneService.VehicleSkins.cs`).
- `ZoneService.WardrobeWeapons.cs`: a match starts with empty hands again. The axes, tools and throwables chosen in the wardrobe are no longer handed over on landing; `/gear` (also in the F8 menu) does it when it is wanted. What is found still takes the chosen look.
- `ZoneService.VehicleRighting.cs`: F on an overturned car sets it upright on the spot at once, without the streamed roll, which did not always end on the wheels; a car on its side on a slope counts too.
- `ZoneService.VehicleDoors.cs`: a vehicle of one's own may have places to get in (`Doors`, `Reach` of `mods/new-vehicles.json`): F takes the seat whose place one stands at, facing the vehicle; elsewhere it does nothing.
- `Air` of `mods/new-vehicles.json` (experimental): its rows in the client's tables are those of the client's own free flight, so its poses may be faster and a roll in the air does no damage.
- `Environment/EnvironmentPresets.cs` (`Scattered`, the short names of `/sky` and the F8 menu): fog no longer turns the ground black, and rain and cloudy have clear air instead of fog.

## The F8 menu's hood and gear rows (skin.31)
- `ZoneService.Studio.cs` (`PanelLine`): "Hood up / down" and "Hand over wardrobe gear" were in the menu but not in the list of what the menu may send, so they did nothing. `LocalPanelTests` now compares every row of the menu with that list.

## Bot battle royale (skin.32)
- `Bots/*` (new), `ZoneService.BotRoyale.cs`, `ZoneService.BotCars.cs`: a local match filled to 150 with bots, from the lobby to the last man, in Solo, Duos and Fives. See `server/docs/bot-royale.md`.
- `Data/Bots/*`: numbers, invented people, and two coarse maps (what is solid; roads and water) made by `tools/world/bot_structures.py` and `tools/world/bot_ground.py`.
- `Combat/BotMovement.cs`, `Movement/MovementPosture.cs`: the movement record's velocity fields and the jump bit are used the way the client reads them. The plain `/bots` profit as well: they turn at the speed of a hand on a mouse, side-step while facing the enemy, and no longer see, shoot or walk through walls.
- `Combat/RetailBalance.cs`, `Combat/HitRule.cs`: a shotgun hit to the head counts more close up, 2.7 times to 8 m and nothing extra from 13 m.
- `ZoneService.Spectate.cs`: after death `/watchround next|prev|free|stop`, also in the F8 menu.
- `ZoneService.BotDemo.cs`: `/bots demo` shows the actions one by one.
- `Cranberry.Launcher.Service/BotVoices.cs`, `Voice/VoiceRouter.cs`: bots speak the owner's own WAV clips over proximity voice.
- `ZoneService.VehicleExplosions.cs`, `Teams.cs`, `TeamKills.cs`, `LocalPlay.cs`, `Studio.cs`: bots in wrecks, in squads, on the kill list and in the panel.

## Bot fixes (skin.33)
- `tools/world/bot_structures.py`, `Data/Bots/z2-structures.bin`, `Bots/BotStructures.cs`: floors, pavements and raised roads are known, so bots no longer sink into them; bots keep a shoulder's width off walls.
- `Bots/BotRoyale.Body.cs`, `ZoneService.BotRoyale.cs`, `ZoneService.Bots.cs`: trigger down and up are separate, which stops the AK stutter; shots only standing or at the aimed walk.
- `ZoneService.BotRoyale.cs`: death bags match what the bot carried and always hold bandages; bots dive at a player's speed; the lobby crowd walks freely; no ghillie suits in it.
- `Cranberry.Launcher/GamePanel.cs`: F8 in exclusive full screen takes the game to its window with its own Alt+Enter while the menu is open, and back afterwards.
- `Bots/BotRoyale*.cs`: reactions to a hit, to long fights and to passing cars; side steps look for free ground and cover; nobody stands in anybody else; the field halves by the first gas; shotguns and ARs for nearly everybody; cars late in the match. See `server/docs/bot-royale.md`.
- `ZoneService.Endgame.cs`: "Only N remain" at 100, 50, 25, 10, 5, 3 and 2 in matches with bots, the counter always.
- `ZoneService.cs`, `ZoneService.WorldStreaming.cs`, `ZoneService.Doors.cs`: above 38 m/s no new doors and loot are built. A flight over a town created and destroyed thousands of doors a minute and slowed the game down.
- `Loot/LootStreamOptions.cs`, `ZoneService.cs`: [F] works from 4.5 m (was 3), the server accepts 6 m (was 4), and several pick-ups in a row share one refresh of the client's list.
- `Inventory/InventorySlots.g.cs`, `SurvivorSlots.cs`, `InventoryAutoAssign.cs`, `ItemVerbs.cs`, `ZoneService.Throwables.cs`, `tools/data/gen-inventory-slots.py` (`survivor_loadout.py` removed): throwables use the slots the August client has. The server had put them in a loadout slot 9 that exists only in a repacked client, so a grenade vanished when it was picked up and had no key. One is ready on key 3, the others are in the bag; a third gun sends it there too; after a throw the next one takes the same key. Key 4 is fists, as in the client.
- `Bots/BotRoyale*.cs`, `BotLook.cs`: a bot shows the grenade in its hand and throws with a wind-up, one at a time.
- `Bots/BotMap.cs`, `ZoneService.BotRoyale.cs`: floor tiles are built ahead by a worker (forgetting old ones is safe while it adds some) and the bot code is warmed up at the start; near bots replace far ones when a client sees sixty.
- `Bots/BotRoyale.Drive.cs`: a driver picks another place when no road leads to the first one or it is a long way round, tries longer to get past an obstacle, and cars no road leads away from are left alone. In 60 test drives 47 arrive (was 34). From the second ring on everybody who drives keeps a car of his own that comes after him where nobody looks, so late in the match most have one, also where a ring has no road; a car a player drove last is never moved.
- `Bots/BotTally.cs`: every bot match ends with a tally in the log: shots, hits and deaths between bots and players by distance, and slow steps. Lines for single ground objects are on `CRANBERRY_LOG_LEVEL=Trace` only.
- `Bots/BotRoyale.Body.cs`: everybody goes for the head now and then, the better the more often (it was all or nothing at one skill); between two bots nobody sees, being the better one counts for more, so ranks show in places and kills.
