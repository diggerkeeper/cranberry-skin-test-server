using Cranberry.Protocol;
using Cranberry.Transport;
using Cranberry.Zone.DevConsole;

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
        HandleSkinItemRequest(connection, state, payload);
        bool worn = state.Wardrobe.Snapshot().Any(e => e.RewardItemId == entry.RewardItemId);
        if (off) return ConsoleReply.Did($"category {category} back to its default");
        return worn
            ? ConsoleReply.Did($"wearing {SkinLabel(entry)}")
            : ConsoleReply.Failed($"the server refused {SkinLabel(entry)} - see the host log");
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
