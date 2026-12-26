using Cranberry.Transport;
using Cranberry.Zone.Appearance;
using Cranberry.Zone.Match;

namespace Cranberry.Zone;

public sealed partial class ZoneService
{
    /// <summary>Long enough for the landing's own equipment packets to have gone out.</summary>
    private const int WardrobeWeaponsDelayMs = 1500;

    /// <summary>
    /// What was chosen in the wardrobe's cells for axes, tools, bows and grenades (mods/weapons.json) is carried into the
    /// match: each is handed over after the landing like the console's /give, so capacity, slots and the draw follow the
    /// ordinary pickup. What does not fit lies at the player's feet. Once per match.
    /// </summary>
    private void GiveWardrobeWeapons(SoeConnection connection, GatewaySessionState state)
    {
        if (CranberrySkinMods.MoreWeapons.Length == 0 || state.WardrobeWeaponsGiven == state.WorldGeneration) return;
        state.WardrobeWeaponsGiven = state.WorldGeneration;
        uint[] items =
        [
            .. state.Wardrobe.WeaponSnapshot()
                .Where(entry => CranberrySkinMods.IsMoreWeaponCategory(entry.CategoryPrototypeId)
                    && (_economy is null || ReadAccountEconomy(state).Owns(entry.AccountItemId)))
                .Select(entry => CranberrySkinMods.MoreWeaponToGive(entry.RewardItemId))
                .Where(item => item != 0),
        ];
        if (items.Length == 0) return;
        var generation = state.WorldGeneration;

        void Give(int at, int tries)
        {
            if (connection.Tag != state || state.WorldGeneration != generation || state.Match != MatchStep.InMatch
                || state.DeathSent) return;
            if (state.Inventory is null || state.Movement.Player?.Position is null)
            {
                if (tries < 20) Later(connection, WardrobeWeaponsDelayMs, () => Give(at, tries + 1));
                return;
            }
            // The binoculars are on key 5 from the start; what is there already is not given twice.
            if (state.Inventory.Items.Values.All(item => item.DefinitionId != items[at]))
            {
                var reply = ConsoleGive(connection, state, items[at], 1);
                _log.Info($"{connection} wardrobe weapon {items[at]}: {string.Join(" / ", reply.Lines)}");
            }
            if (at + 1 < items.Length) Later(connection, 250, () => Give(at + 1, 0));
        }
        Later(connection, WardrobeWeaponsDelayMs, () => Give(0, 0));
    }
}
