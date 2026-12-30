# Bot battle royale / 人机大逃杀

A local match of 150 people. Everybody who is not a real player is a bot, from the lobby to the last man.

## Starting it

F8 → **Bot battle royale** → normal or novice, then PLAY. The lobby fills up, the countdown runs, everybody drops.
The same from the panel's own lines: `play royale normal`, `play royale novice`, `play bots off`.
A dedicated server uses `CRANBERRY_ROYALE_BOTS=normal|novice`; it is off by default.

## The files

| File | What |
| --- | --- |
| `Data/Bots/bots.json` | Every number: ranks, sniper chance, skins, drivers, voice volume, sight, budget. Edit and restart; a broken file falls back to the built-in values. |
| `Data/Bots/bot-roster.csv` | 600 invented people with a rank and a character each. Opens in Excel. |
| `Data/Bots/z2-structures.bin` | Which 0.25 m columns hold something solid, made by `tools/world/bot_structures.py`. |
| `Data/Bots/z2-ground.bin` | Roads and water on a 4 m grid, made by `tools/world/bot_ground.py`. |
| `bot-voices/` in the data folder | The owner's own WAV clips; see the README.txt the server writes there. Nothing is shipped. |

## How it is built

`Bots/BotRoyale*.cs` is the simulation. It knows no packets and no sessions; the same seed, map and calls give the same match.
`ZoneService.BotRoyale.cs` and `ZoneService.BotCars.cs` lend it the match and turn its events into packets, on the listener thread.
Bots within 400 m of a player or a spectator's camera run in full detail; the others move, loot and fight by the clock.

- **Senses.** Sight is a cone, a distance and a clear line past walls, closed doors, smoke and terrain. Shots, steps and cars are heard as a direction with an error.
- **Aim.** A bullet goes where the bot really points. Lag, sway, recoil and nerves decide that; no dice are thrown, so a side step makes it miss.
- **Turning.** `MouseTurn` gives every turn a run-up, a top speed (150 to 280 degrees a second by skill in a fight) and a braking end.
- **Fairness.** At most two shoot at one player at a time (`maxAttackersPerPlayer`), and they take turns.
- **Shooting.** Only on the ground, standing, crouched or at the walk behind the sights (run speed times 0.35). A change of place is a run without shots.
- **Rifles.** The AK is tapped like the AR. Within 25 m some people hold it down, mostly when they panic, and mostly miss. Beyond 45 m both rifles fire one to three single shots and pause.
- **The trigger.** `Trigger` goes out at the first shot of a string and `Release` after the last one, as a player's client reports them. Start and stop in one instant cut an automatic rifle's loop and the AK stuttered.
- **The drop.** Everybody starts when the first player is through the loading screen and dives at 36 to 48 m/s; a player looking down makes about 44.
- **The lobby.** Bots stand and walk anywhere between the spawn points. They are `Falling` for the simulation only; `Airborne` is what the client is told.
- **The bag.** Guns and helmet with their skins, what is left of the ammunition, always bandages, often a kit, some odds and ends. A bot that searches a bag takes what it needs and leaves the rest.
- **Floors.** `z2-structures.bin` also holds floors, pavements and raised roads. Without them bots stood on the terrain below and looked sunk in. Their blocks carry flag 2: no obstacle to a car.
- **What they carry.** One to two minutes after landing `Outfit` gives everybody what a player has by then: a shotgun, an AR (one in six swears by the AK), a helmet, one or two spare ones, tape, bandages, often a third weapon. Never within 60 m of a real player.
- **How many are left.** `Crowded` compares the living with a curve that halves the field when the first gas starts to move, another number every match. While too many are left, distant bots go and look for each other. Fights a player can see are never decided this way.
- **Hit.** `Startle`: turn and shoot back, zigzag, run for cover or lose his head, by character and luck, for two to four seconds. The old plan is dropped.
- **Noise.** `Remember` keeps the places where shots keep falling. The longer a fight lasts, the farther away people come from; hunters nearly always, hiders hardly ever. A closer noise, such as a car that comes past, takes over from a target out of sight.
- **No waiting.** The 16 m floor tiles are built by a worker ahead of need (`BotMap.Warm`): landing places during the dive, and the ground under bots about to wake. `Rehearse` runs a few seconds of a match in the background so the first landing does not wait for the compiler. Before, everybody landing at once held the server for more than a second.
- **Sixty at most.** Somebody close by takes the place of the farthest one a client sees.
- **Cars.** `drivers` is the share in the first minutes; it rises to nearly everybody with the rings. They keep to the roads and go round wrecks. Where there is no road, `Arrive` puts an idle car from far away beside somebody nobody can see. Matches with bots fill four in five parking places. A squad mate gets into the player's car.
- **Squads.** Empty places in Duos and Fives are bots of the same squad: on the list, on the map, they follow, call out enemies and never hurt their own.
- **Real players.** Bots = 150 − real players, with 8 lobby places kept free. The listeners stay on loopback; opening them needs its own review.

## What the client does with a remote body

Read out of H1Z1.exe 0.0.118.208059, the August client. The names are the client's own.

| Field of the movement record | Meaning | Where |
| --- | --- | --- |
| 0x20 orientation | the way the body faces | 142339720 |
| 0x04, 0x08, 0x10 | velocity as yaw and pitch relative to that facing, and its length | 1423395e0 |
| 0x200 lookInfo | where the head looks | 1423391e0 |
| 0x100, 0x400, 0x800 | angularVelocity, inputHeading, inputSpeed | 1423391e0 |
| flag bit 4 | jumping: posts the animation message "Jump", drives State_Jumping | 140c553c5, 140c76640 |
| flag bit 5 | falling | 140c553c5 |
| flag bit 10 | on the ground; when it returns, "Land" is posted | 140c77000 |
| Character.WeaponStance 2 | State_Ironsights | 140c83f80 |

A side step is therefore facing plus an angle in 0x04. Sent as a turned orientation the whole body whips round at every change of direction.

## Limits

- Trees and boulders are inside the compressed terrain chunks and are not known: a bot may see or walk through one. Roads carry none.
- A bot takes the grenade out, winds up for 765 ms and lets go, with the packets the viewers of a throwing player get. The grenade in flight has no picture; the explosion does.
- The third-person animation network has no pick-up gesture; a looting bot crouches.
- The shares of silver, platinum and diamond are estimates; the known figures are noted in `bots.json`.
