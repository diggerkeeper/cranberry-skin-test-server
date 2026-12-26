using Cranberry.Protocol;
using Cranberry.Transport;
using Cranberry.Zone.DevConsole;
using Cranberry.Zone.Inventory;

namespace Cranberry.Zone;

public sealed partial class ZoneService
{
    private const int SkinsPerPage = 12;

    /// <summary>/wear: the same path as a GEAR click (ownership, category rules, save, redress).</summary>
    private ConsoleReply ConsoleWear(SoeConnection connection, GatewaySessionState state, string what, string mode)
    {
        if (!uint.TryParse(what, out uint id)) return ConsoleReply.Failed($"'{what}' is not an id; find one with /skins");
        var all = AugustSkinCatalog.Apparel.Concat(AugustSkinCatalog.Weapons).ToArray();
        AugustSkinCatalogEntry entry = all.FirstOrDefault(e => e.RewardItemId == id || e.AccountItemId == id);
        bool off = mode == "off";
        uint category = entry != default ? entry.CategoryPrototypeId
            : off && all.Any(e => e.CategoryPrototypeId == id) ? id : 0;
        if (category == 0) return ConsoleReply.Failed($"{id} is not a wardrobe skin (see /skins)");
        byte[] payload = new byte[SkinItemSelectionRequest.Length];
        payload[0] = ZoneOpcodes.ItemsBase;
        payload[1] = off ? SkinItemSelectionRequest.RequestUnsetSkinItem : SkinItemSelectionRequest.RequestSetSkinItem;
        BitConverter.TryWriteBytes(payload.AsSpan(14), category);
        BitConverter.TryWriteBytes(payload.AsSpan(18), off ? 0u : entry.RewardItemId);
        if (!off && state.Match != MatchStep.Menu && AugustSkinCatalog.Weapons.Any(w => w.CategoryPrototypeId == category))
            return ConsoleWearWeapon(connection, state, entry, category, payload);
        HandleSkinItemRequest(connection, state, payload);
        bool worn = state.Wardrobe.Snapshot().Any(e => e.RewardItemId == entry.RewardItemId);
        if (off) return ConsoleReply.Did($"category {category} back to its default");
        return worn
            ? ConsoleReply.Did($"wearing {SkinLabel(entry)}")
            : ConsoleReply.Failed($"the server refused {SkinLabel(entry)} - see the host log");
    }

    /// <summary>
    /// In a match a weapon skin goes on one gun, as the inventory's Skin action does: the gun in hand
    /// when it is of this kind, else the first one carried. The lobby /wear sets the default instead.
    /// </summary>
    private ConsoleReply ConsoleWearWeapon(SoeConnection connection, GatewaySessionState state,
        AugustSkinCatalogEntry entry, uint category, byte[] payload)
    {
        if (state.Inventory is not { } inventory)
            return ConsoleReply.Failed("no inventory yet; land first, or use /wear in the lobby to set the default");
        bool OfKind(InventoryItemInstance item) =>
            Appearance.AugustWornSkins.TryGetCategory(item.DefinitionId, out uint kind) && kind == category;
        InventoryItemInstance? target =
            inventory.EquipmentSlots.TryGetValue(BodySlots.RightHand, out var held) && OfKind(held) ? held
            : inventory.Items.Values.FirstOrDefault(OfKind);
        if (target is null && CranberrySkinMods.MoreWeaponToGive(entry.RewardItemId) is not 0 and uint item)
        {
            ConsoleReply given = ConsoleGive(connection, state, item, 1);
            if (!given.Ok || item == entry.RewardItemId) return given;
            target = inventory.Items.Values.FirstOrDefault(OfKind);
        }
        if (target is null)
            return ConsoleReply.Failed($"carry a weapon this skin fits first, or use /wear {entry.RewardItemId} in the lobby to make it your default");
        if (target.DisplayDefinitionId == entry.RewardItemId)
            return ConsoleReply.Did($"{SkinLabel(entry)} is already on that weapon");
        state.InventorySkinTargetItemGuid = target.Guid;
        state.InventorySkinTargetExpiresAtMs = Environment.TickCount64 + 5000;
        BitConverter.TryWriteBytes(payload.AsSpan(10), SetSkinItemManager.WeaponCollectionId);
        HandleSkinItemRequest(connection, state, payload);
        return target.DisplayDefinitionId == entry.RewardItemId
            ? ConsoleReply.Did($"{SkinLabel(entry)} on your weapon")
            : ConsoleReply.Failed($"the server refused {SkinLabel(entry)} on that weapon - see the host log; /wear {entry.RewardItemId} in the lobby sets it as the default");
    }

    private static string SkinLabel(AugustSkinCatalogEntry e)
    {
        string name = CranberrySkinMods.NameFor(e.RewardItemId)
            ?? System.IO.Path.GetFileNameWithoutExtension(e.MaleModelName).Replace("SurvivorMale_", "");
        return $"{e.RewardItemId} {name}";
    }

    /// <summary>/skins: mod skins first (they have names), then the generated catalogue by model.</summary>
    private static ConsoleReply ConsoleSkins(string filter, int page)
    {
        var rows = AugustSkinCatalog.Apparel.Concat(AugustSkinCatalog.Weapons)
            .OrderByDescending(e => CranberrySkinMods.IsMod(e.RewardItemId))
            .ThenBy(e => e.RewardItemId)
            .Select(e => (Entry: e, Text: SkinLabel(e) + "  slot " + e.EquipmentSlotId))
            .Where(r => filter.Length == 0 || r.Text.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (rows.Length == 0) return ConsoleReply.Failed($"no skin matches '{filter}'");
        int pages = (rows.Length + SkinsPerPage - 1) / SkinsPerPage;
        page = Math.Min(page, pages);
        var lines = rows.Skip((page - 1) * SkinsPerPage).Take(SkinsPerPage).Select(r => r.Text).ToList();
        lines.Add($"page {page}/{pages} ({rows.Length} skins) - /wear <id>, /skins {filter} {Math.Min(page + 1, pages)}".Replace("  ", " "));
        return ConsoleReply.Plain(lines);
    }
}
