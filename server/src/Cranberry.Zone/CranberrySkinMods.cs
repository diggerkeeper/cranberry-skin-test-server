using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;

namespace Cranberry.Zone;

/// <summary>
/// Locally authored skins (H1Z1 Asset Studio). Each entry is a NEW reward item and account item
/// that copies wardrobe category, slot and meshes from an existing catalogue skin ("Base" = its
/// reward item id). The matching client rows (ClientItemDefinitions, AcctItemConversions) ship in
/// Game/Resources/Assets/Assets_256.pack and the appearance rows in runtime/Data/dynamicAppearance.bin.
/// File: CRANBERRY_SKIN_MODS, else %LOCALAPPDATA%/CranberryCommunity/mods/skins.json. Absent = no mods.
/// Every mod skin is owned by every account. A skin may name its own meshes (Male/Female), e.g. a
/// new mesh that ships in Assets_256.pack; those meshes and their Models.txt ids are listed in
/// mods/models.json ([{"Id":30001,"File":"SurvivorMale_X.adr"}]) so the asset and model guards accept them.
/// </summary>
public static class CranberrySkinMods
{
    public sealed record ModSkin(uint Base, uint Reward, uint Account, string? Alias, string? Male = null, string? Female = null, uint Effect = 0, string? Name = null);
    public sealed record ModModel(uint Id, string File);

    private static readonly ModSkin[] Mods = Load<ModSkin>(FilePath);

    public static readonly ModModel[] Models =
        [.. Load<ModModel>(Path.Combine(Path.GetDirectoryName(FilePath) ?? ".", "models.json"))
            .Where(m => m.Id != 0 && !string.IsNullOrWhiteSpace(m.File))];

    private static readonly Dictionary<string, string> ModelNames =
        Models.GroupBy(m => m.File, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().File, StringComparer.OrdinalIgnoreCase);

    /// <summary>True when a mod mesh of this name ships in the local override pack.</summary>
    public static bool ShipsModel(string fileName, out string canonical) =>
        ModelNames.TryGetValue(fileName, out canonical!);

    public static readonly HashSet<uint> AccountItemIds = [.. Mods.Select(m => m.Account)];

    private static readonly Dictionary<uint, string?> NameByReward =
        Mods.GroupBy(m => m.Reward).ToDictionary(g => g.Key, g => g.First().Name);

    public static bool IsMod(uint rewardItemId) => NameByReward.ContainsKey(rewardItemId);

    private static readonly Dictionary<uint, uint> BaseByReward =
        Mods.GroupBy(m => m.Reward).ToDictionary(g => g.Key, g => g.First().Base);

    /// <summary>
    /// The catalogue skin a mod skin was copied from. A skinned item is sent to the client under its
    /// skin's id, so a weapon skin's id must resolve to the base skin's datasheet rows (fire group,
    /// clip, ammo) - without them the gun gets no fire group and drawing it crashes the client.
    /// </summary>
    public static bool TryGetBase(uint rewardItemId, out uint baseRewardItemId) =>
        BaseByReward.TryGetValue(rewardItemId, out baseRewardItemId);

    /// <summary>The wardrobe name a mod skin was built with (skins.json "Name"), if any.</summary>
    public static string? NameFor(uint rewardItemId) =>
        NameByReward.TryGetValue(rewardItemId, out string? name) && !string.IsNullOrWhiteSpace(name) ? name : null;

    private static readonly Dictionary<uint, uint> EffectByReward =
        Mods.Where(m => m.Effect != 0).GroupBy(m => m.Reward).ToDictionary(g => g.Key, g => g.First().Effect);

    /// <summary>Material effect (ActorModelMaterialDefinitions id) a mod skin composites, or 0.</summary>
    public static uint EffectFor(uint rewardItemId) => EffectByReward.GetValueOrDefault(rewardItemId);

    public static string FilePath =>
        Environment.GetEnvironmentVariable("CRANBERRY_SKIN_MODS") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CranberryCommunity", "mods", "skins.json");

    private static T[] Load<T>(string path)
    {
        try
        {
            if (!File.Exists(path)) return [];
            var items = JsonSerializer.Deserialize<T[]>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
            return items is ModSkin[] skins
                ? (T[])(object)skins.Where(m => m.Base != 0 && m.Reward != 0 && m.Account != 0).ToArray()
                : items;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"skin mods ignored: {error.Message}");
            return [];
        }
    }

    public static IReadOnlyList<AugustSkinCatalogEntry> Extend(
        IReadOnlyList<AugustSkinCatalogEntry> generated,
        IReadOnlyList<AugustSkinCatalogEntry> all)
    {
        if (Mods.Length == 0) return generated;
        var known = new HashSet<uint>(all.Select(e => e.RewardItemId).Concat(all.Select(e => e.AccountItemId)));
        var list = new List<AugustSkinCatalogEntry>(generated);
        foreach (ModSkin mod in Mods)
        {
            var source = generated.FirstOrDefault(e => e.RewardItemId == mod.Base);
            if (source == default || known.Contains(mod.Reward) || known.Contains(mod.Account)) continue;
            known.Add(mod.Reward); known.Add(mod.Account);
            list.Add(source with
            {
                RewardItemId = mod.Reward,
                AccountItemId = mod.Account,
                TextureAlias = string.IsNullOrEmpty(mod.Alias) ? source.TextureAlias : mod.Alias,
                MaleModelName = string.IsNullOrEmpty(mod.Male) ? source.MaleModelName : mod.Male,
                FemaleModelName = string.IsNullOrEmpty(mod.Female) ? (string.IsNullOrEmpty(mod.Male) ? source.FemaleModelName : mod.Male) : mod.Female,
            });
        }
        return list;
    }


    /// <summary>The menu's account-item list with every mod skin added as one owned copy.
    /// Without this the client never receives the account items and shows no wardrobe tiles.</summary>
    public static IReadOnlyList<Economy.OwnedAccountItem> WithModItems(IReadOnlyList<Economy.OwnedAccountItem> items)
    {
        if (Mods.Length == 0) return items;
        var have = items.Select(item => item.AccountItemId).ToHashSet();
        var list = new List<Economy.OwnedAccountItem>(items);
        foreach (ModSkin mod in Mods)
            if (have.Add(mod.Account))
                list.Add(new Economy.OwnedAccountItem(SetSkinItemManager.CatalogInstanceBase + mod.Account,
                    mod.Account, mod.Reward, 1, "skin-mod", Scrappable: false));
        return list;
    }

    /// <summary>Owned instance ids with the mod skins' synthetic instances added.</summary>
    public static IReadOnlyDictionary<uint, ulong> WithModInstances(IReadOnlyDictionary<uint, ulong> owned)
    {
        if (Mods.Length == 0) return owned;
        var map = new Dictionary<uint, ulong>(owned);
        foreach (ModSkin mod in Mods) map.TryAdd(mod.Account, SetSkinItemManager.CatalogInstanceBase + mod.Account);
        return map;
    }

    /// <summary>
    /// Splices mods/appearance.bin (a zlib ReferenceData.DynamicAppearance packet holding only the
    /// mod skins' appearance rows, item maps and shader values) into the validated source packet,
    /// after its md5 check. The release's dynamicAppearance.bin stays byte-identical.
    /// </summary>
    public static byte[] MergeAppearance(byte[] source, out string note)
    {
        note = "";
        string path = Path.Combine(Path.GetDirectoryName(FilePath) ?? ".", "appearance.bin");
        if (!File.Exists(path)) return source;
        try
        {
            byte[] extra;
            using (var input = File.OpenRead(path))
            using (var z = new ZLibStream(input, CompressionMode.Decompress))
            using (var ms = new MemoryStream()) { z.CopyTo(ms); extra = ms.ToArray(); }
            var a = Sections(source); var b = Sections(extra);
            if (b.TailLength != 0) throw new InvalidDataException("mod appearance has trailing bytes");
            using var o = new MemoryStream(source.Length + extra.Length);
            o.Write(source, 0, 2);
            void Count(int n) { Span<byte> c = stackalloc byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(c, (uint)n); o.Write(c); }
            Count(a.Rows + b.Rows); o.Write(source, a.RowsAt, a.RowsLen); o.Write(extra, b.RowsAt, b.RowsLen);
            Count(a.Maps + b.Maps); o.Write(source, a.MapsAt, a.MapsLen); o.Write(extra, b.MapsAt, b.MapsLen);
            Count(a.Params + b.Params); o.Write(source, a.ParamsAt, a.ParamsLen); o.Write(extra, b.ParamsAt, b.ParamsLen);
            o.Write(source, source.Length - a.TailLength, a.TailLength);
            note = $"skin mods: +{b.Rows} appearance rows, +{b.Maps} item maps, +{b.Params} shader values";
            return o.ToArray();
        }
        catch (Exception error)
        {
            note = $"skin mod appearance ignored: {error.Message}";
            return source;
        }
    }

    private readonly record struct Layout(int Rows, int RowsAt, int RowsLen, int Maps, int MapsAt, int MapsLen,
        int Params, int ParamsAt, int ParamsLen, int TailLength);

    private static Layout Sections(byte[] p)
    {
        int at = 2;
        uint U() { uint v = BinaryPrimitives.ReadUInt32LittleEndian(p.AsSpan(at)); at += 4; return v; }
        int rows = (int)U(); int rowsAt = at; at += rows * 28;
        int maps = (int)U(); int mapsAt = at;
        for (int i = 0; i < maps; i++) { U(); int n = (int)U(); at += n * 4; }
        int mapsLen = at - mapsAt;
        int pars = (int)U(); int parsAt = at;
        for (int i = 0; i < pars; i++)
        {
            U();                            // group id
            int name = (int)U(); at += name;
            at += 16 + 4 + 1;               // x y z w, u32, bool
            int texture = (int)U(); at += texture;
            U();
        }
        return new Layout(rows, rowsAt, rows * 28, maps, mapsAt, mapsLen, pars, parsAt, at - parsAt, p.Length - at);
    }
}
