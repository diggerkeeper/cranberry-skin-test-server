using Cranberry.Transport;
using Cranberry.Zone.Appearance;
using Cranberry.Zone.DevConsole;
using Cranberry.Zone.Match;

namespace Cranberry.Zone;

public sealed partial class ZoneService
{
    /// <summary>How long to wait for the inventory when it is not there yet.</summary>
    private const int WardrobeWeaponsDelayMs = 1500;

    /// <summary>
    /// /gear: what was chosen in the wardrobe's cells for axes, tools, bows and grenades (mods/weapons.json), each handed over
    /// like the console's /give, so capacity, slots and the draw follow the ordinary pickup. Only when it is asked for: a
    /// choice in the wardrobe says how a thing looks once it is found, a match starts with empty hands.
    /// </summary>
    private ConsoleReply ConsoleGear(SoeConnection connection, GatewaySessionState state)
    {
        if (state.Inventory is null) return ConsoleReply.Failed("no inventory yet; land first");
        uint[] items =
        [
            .. state.Wardrobe.WeaponSnapshot()
                .Where(entry => CranberrySkinMods.IsMoreWeaponCategory(entry.CategoryPrototypeId)
                    && (_economy is null || ReadAccountEconomy(state).Owns(entry.AccountItemId)))
                .Select(entry => CranberrySkinMods.MoreWeaponToGive(entry.RewardItemId))
                .Where(item => item != 0),
        ];
        if (items.Length == 0) return ConsoleReply.Failed("nothing is chosen in the wardrobe for axes, tools or throwables");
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
        Give(0, 0);
        return ConsoleReply.Did($"{items.Length} thing(s) from the wardrobe; what you carry already is left out");
    }
}
