# PvE update 1 · review guide

Base c5ba4a8. Local development build only. VERSION unchanged.

## Change map

Paths below are relative to server/src/Cranberry.Zone unless noted.

- Combat/RetailBalance.cs and Combat/HitRule.cs apply the head bonus once, preserving the 17-pellet budget, 706 base damage and helmet state. In tests/Cranberry.Tests/Zone/Combat, ShootingArbitrationTests.cs checks the curve and HitFeedbackIntegrationTests.cs checks live and practice feedback.
- ZoneService.BotDemo.cs and ZoneService.Bots.cs manage a presentation-only actor with a scheduler identity check. See [bot-actions.md](bot-actions.md) for packet sources and missing actions.
- ZoneService.Spectate.cs selects targets. ZoneService.HostedAdministration.cs shares camera activation and interest position updates. ZoneService.cs, ZoneService.Peers.cs, ZoneService.Logout.cs and ZoneService.Endgame.cs manage lifecycle, including map changes, disconnection, victory and target deaths. ZoneService.Bots.cs also handles bot deaths and replication to eliminated viewers.
- DevConsole/Commands/BotCommands.cs, DevConsole/ConsoleContext.cs, DevConsole/ConsoleAccessPolicy.cs, DevConsole/ConsoleEngine.cs, ZoneService.Console.cs and ZoneService.Studio.cs route commands and restrict F8 input. The launcher changes are in launcher/src/Cranberry.Launcher/GamePanel.cs.
- Under server/tests/Cranberry.Tests/Zone, Combat/RegularSpectateTests.cs checks selection and cleanup, DevConsole/ClientAccessIntegrationTests.cs and DevConsole/CommandCatalogTests.cs check the player allowlist and catalog. HostedGames/HostedGameGatewayTests.cs passes the existing optional surface argument explicitly for reflection. Hosted authorization assertions are unchanged.

## Client checks still required

ClientRegistry1148.g.cs reserves spectate (0xfe71d25d). The client cannot be sent that AddWorldCommand. F8 submits spectate locally, translated to the registered /watchround command. Use /watchround next, prev, free or stop in chat. The server uses the existing E2/1 observer activation, UpdateLocation and streaming origin. The hosted admin roster is not exposed to regular users. No verified native camera-disable packet is available. Verify controller exit and free flight in the August client.

1. Land, run /bots demo, verify each action against its console label, then stop and change maps. Check removal and unchanged scores.
2. In a regular solo round, try to observe alive, then after death. Follow a moving player, a vehicle occupant and a bot. Check that actors, loot and vehicles stream near the target.
3. In duos, verify refusal of free camera with a living teammate. Eliminate a followed target, repeat with its killer disconnected, then with no survivors. Check return to the body, logout, another match and round victory.
4. Verify /hostgame admin and non-admin behavior separately. Check 5 vs 6 close pellets and helmet persistence in a live round.

## Validation

.NET 10.0.404, Release, single MSBuild node, separate bin/Update1 output to avoid a locked DLL. Final tree tested as a whole. Intermediate commits were not independently certified.
Local build passed (387 files). No game session run. The focused run passed 195/195. No added compiler warnings observed.
Full baseline 7,901 passed, 36 skipped, 79 failed. Updated 7,984 passed, 36 skipped, 7 failed. All 72 hosted reflection errors cleared. The following original failures remain outside the scope of update 1.

- Zone.Appearance.FullAppearanceTableTests.RepairsChangeOnlyCrownColourAndHoodieWildcardGenderWords
- Zone.Appearance.FullAppearanceTableTests.TheWholeTableIsTheCapturePlusTheEnvelopeAndNothingElse
- Zone.AugustDynamicAppearanceTableTests.ApplyingTheGeneratedOverridesRewritesExactlyTheOverriddenRowsAndGrowsThePayload
- Zone.AugustDynamicAppearanceTableTests.FilteredTableKeepsTheAcceptedShapeWithTheCrownColourRepair
- Zone.Combat.Wave9MeleeAndWieldTests.ALoadoutOccupantWithNoDatasheetRowIsSkipped
- Zone.DevConsole.ConsoleIntegrationTests.PvpKitAndAmmoGrantRealInventoryAndDropUsesTheGroundPath
- Zone.Vehicles.VehicleSkinMenuTests.UnsettingAtvPaintRestoresDefaultPaintAndClearsTheSavedSelection
