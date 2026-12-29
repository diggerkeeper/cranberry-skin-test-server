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
- **Cars.** `drivers` of the bots take a parked car when the way is long, keep to the roads and go round wrecks. A squad mate gets into the player's car.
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
- Grenades in flight have no picture; the explosion does.
- The third-person animation network has no pick-up gesture; a looting bot crouches.
- The shares of silver, platinum and diamond are estimates; the known figures are noted in `bots.json`.
