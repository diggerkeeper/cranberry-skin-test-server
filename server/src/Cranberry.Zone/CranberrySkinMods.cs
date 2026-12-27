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
    /// <summary>The first body slot of the user's own (the client's own rows end at 110). A skin with Slot and Category
    /// is worn there beside everything else instead of in its base's place; both rows ship in the client's
    /// EquipmentSlotDefinitions, SkinItemSlot and SkinItemSlotItem tables (Asset Studio, body_slots.py).</summary>
    public const uint FirstOwnSlot = 120;

    private static bool HasOwnPlace(ModSkin mod) => mod.Slot is >= FirstOwnSlot and < 256 && mod.Category != 0;

    /// <summary>How players get a mod skin: "free" (every account owns it; also listed in the store),
    /// "crowns" or "skulls" (sold in the store for Price; owned once bought).</summary>
    public sealed record ModAcquire(string? Mode, uint Price);

    public sealed record ModSkin(uint Base, uint Reward, uint Account, string? Alias, string? Male = null, string? Female = null,
        uint Effect = 0, string? Name = null, ModAcquire? Acquire = null, uint NameId = 0, uint ImageSet = 0,
        uint Composite = 0, bool Library = false, uint Slot = 0, uint Category = 0,
        uint Ground = 0);
    public sealed record ModModel(uint Id, string File);

    /// <summary>A vehicle paint made in Asset Studio: one account item (cloned from the game paint
    /// <paramref name="Base"/>) that puts its own shader group on the vehicle. The client reads the same
    /// link from VehicleSkinMods.txt and the item's PARAM1; the group ships in mods/appearance.bin.
    /// On a vehicle of the user's own (<see cref="ModNewVehicle"/>) an item stands for a whole vehicle instead:
    /// <paramref name="Look"/> is the number of the one that is shown and driven, and there is no shader group.</summary>
    public sealed record ModVehicle(uint Vehicle, uint Base, uint Item, uint Shader, string? Name = null, uint NameId = 0, uint ImageSet = 0, uint Look = 0);

    /// <summary>A vehicle of the user's own made in Asset Studio (mods/new-vehicles.json): a model of its own with its own
    /// row in the client's Vehicles.txt (<paramref name="Id"/>), built like the game vehicle <paramref name="Base"/>.
    /// Move: its first MoveInfo row; Speed, Health, Fuel: percent of the base's; Share: percent of the base's places on
    /// the map that it takes. Lights, Boost, Damage (four stages), Horn: composite effects with their places on this model;
    /// Wreck: the model it turns into. 0 or missing: the base's. Silent: no horn at all. Doors: for each seat the place
    /// (x, y, z in the model's metres) where one gets in, and Reach how close one has to stand; missing: F takes the next
    /// free seat, as in the game. Air: its rows in the client's tables are those of free flight.</summary>
    public sealed record ModNewVehicle(uint Id, uint Base, uint ModelId, string File, string? Name = null, uint NameId = 0,
        uint Seats = 0, uint Move = 0, float Speed = 100f, float Health = 100f, float Fuel = 100f, float Share = 0f,
        uint Lights = 0, uint Boost = 0, uint[]? Damage = null, uint Wreck = 0, uint Horn = 0, bool Silent = false,
        float[][]? Doors = null, float Reach = 1.5f, bool Air = false);

    /// <summary>A thing of the game that is held in the hand and had no place in the wardrobe: an axe, a bat, a tool, a
    /// grenade (mods/weapons.json, written by Asset Studio beside the client's rows). <paramref name="Category"/>: the
    /// prototype of its wardrobe cell; <paramref name="Reward"/>: the item itself. Every account owns them; what is
    /// chosen is how one looks that is picked up, and /gear hands it over (ZoneService.WardrobeWeapons.cs). <paramref name="Held"/>: the
    /// client's own row only lets it lie in the bag; the built client has it as an item of the hatchet's class, and so has
    /// the server then.</summary>
    public sealed record ModWeapon(uint Category, uint Reward, uint Account, uint Slot, string Model, string? Name = null, uint NameId = 0, uint ImageSet = 0,
        bool Held = false);

    // Library: the skins of the Asset Library shown in Asset Studio (another game version), hundreds of them.
    // They are owned and worn like the others, but not listed in the store or the F8 panel.
    private static readonly ModSkin[] Mods = Load<ModSkin>(FilePath);

    public static readonly ModVehicle[] Vehicles =
        [.. Load<ModVehicle>(Path.Combine(Path.GetDirectoryName(FilePath) ?? ".", "vehicles.json"))
            .Where(v => v.Base != 0 && v.Item != 0
                && (v.Vehicle is 1 or 2 or 3 or 5 or 13 ? v.Shader != 0 : v.Vehicle > 100 && v.Look > 100))
            .DistinctBy(v => v.Item)];

    private static readonly Dictionary<uint, uint> LookByItem =
        Vehicles.Where(v => v.Look != 0).ToDictionary(v => v.Item, v => v.Look);

    /// <summary>The own vehicle an item of the vehicle page stands for, 0 for a paint.</summary>
    public static uint VehicleLookOf(uint item) => LookByItem.GetValueOrDefault(item);

    public static readonly ModWeapon[] MoreWeapons =
        [.. Load<ModWeapon>(Path.Combine(Path.GetDirectoryName(FilePath) ?? ".", "weapons.json"))
            .Where(w => w.Category != 0 && w.Reward != 0 && w.Account != 0 && !string.IsNullOrWhiteSpace(w.Model))
            .DistinctBy(w => w.Account).DistinctBy(w => w.Reward)];

    private static readonly HashSet<uint> MoreWeaponItems = [.. MoreWeapons.Select(w => w.Reward)];
    private static readonly HashSet<uint> MoreWeaponCategories = [.. MoreWeapons.Select(w => w.Category)];

    /// <summary>True for a wardrobe cell of <see cref="MoreWeapons"/>.</summary>
    public static bool IsMoreWeaponCategory(uint categoryPrototypeId) => MoreWeaponCategories.Contains(categoryPrototypeId);

    /// <summary>True for the bare item itself, as opposed to a skin made for it: choosing it says what to carry, not how
    /// another item of its cell looks.</summary>
    public static bool IsMoreWeapon(uint itemDefinitionId) => MoreWeaponItems.Contains(itemDefinitionId);

    private static readonly HashSet<uint> HeldItems = [.. MoreWeapons.Where(w => w.Held
        && w.Reward != Inventory.PlayerInventory.SurvivorBinocularsItemDefinitionId).Select(w => w.Reward)];      // key 5 is their own

    /// <summary>True for an item that takes a weapon key though its row in the client's own table does not say so.</summary>
    public static bool IsHeld(uint itemDefinitionId) => HeldItems.Contains(itemDefinitionId);

    /// <summary>The item to give for what was chosen in one of these cells, or 0: itself, or the one a skin was made for.</summary>
    public static uint MoreWeaponToGive(uint rewardItemId) =>
        MoreWeaponItems.Contains(rewardItemId) ? rewardItemId
        : TryGetBase(rewardItemId, out uint item) && MoreWeaponItems.Contains(item) ? item : 0;

    /// <summary>The game's weapons with these added, for the wardrobe and as bases of skins.</summary>
    public static IReadOnlyList<AugustSkinCatalogEntry> WithMoreWeapons(IReadOnlyList<AugustSkinCatalogEntry> generated)
    {
        var rewards = generated.Select(e => e.RewardItemId).ToHashSet();
        var accounts = generated.Select(e => e.AccountItemId).ToHashSet();
        return [.. generated, .. MoreWeapons.Where(w => !rewards.Contains(w.Reward) && !accounts.Contains(w.Account))
            .Select(w => new AugustSkinCatalogEntry(w.Category, w.Reward, w.Account, w.Slot, w.Model, w.Model, "Default"))];
    }

    public static readonly ModNewVehicle[] NewVehicles =
        [.. Load<ModNewVehicle>(Path.Combine(Path.GetDirectoryName(FilePath) ?? ".", "new-vehicles.json"))
            .Where(v => v.Id > 100 && v.Base is 1 or 2 or 3 or 5 && v.ModelId != 0 && !string.IsNullOrWhiteSpace(v.File))
            .DistinctBy(v => v.Id)];

    public static readonly ModModel[] Models =
        [.. Load<ModModel>(Path.Combine(Path.GetDirectoryName(FilePath) ?? ".", "models.json"))
            .Where(m => m.Id != 0 && !string.IsNullOrWhiteSpace(m.File))];

    private static readonly Dictionary<string, string> ModelNames =
        Models.GroupBy(m => m.File, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().File, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<uint, string> ModelFilesById =
        Models.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First().File);

    /// <summary>The file a mod mesh id (mods/models.json) names, or the empty string. The generated
    /// August model catalogue does not know these ids, so anything that reads a row's body from its
    /// model file has to look here as well.</summary>
    public static string ModelFileFor(uint modelId) =>
        ModelFilesById.TryGetValue(modelId, out string? file) ? file : string.Empty;

    /// <summary>True when a mod mesh of this name ships in the local override pack.</summary>
    public static bool ShipsModel(string fileName, out string canonical) =>
        ModelNames.TryGetValue(fileName, out canonical!);

    public static readonly HashSet<uint> AccountItemIds = [.. Mods.Select(m => m.Account), .. Vehicles.Select(v => v.Item), .. MoreWeapons.Select(w => w.Account)];

    /// <summary>Store bundle ids of mod skins: StoreBundleBase + account item id.</summary>
    public const uint StoreBundleBase = 70_000;

    private static string Mode(ModSkin mod) =>
        string.IsNullOrWhiteSpace(mod.Acquire?.Mode) ? "free" : mod.Acquire!.Mode!.Trim().ToLowerInvariant();

    private static readonly ModSkin[] Unique = [.. Mods.GroupBy(m => m.Account).Select(g => g.First())];

    private static readonly HashSet<uint> FreeAccounts =
        [.. Unique.Where(m => Mode(m) == "free").Select(m => m.Account), .. Vehicles.Select(v => v.Item), .. MoreWeapons.Select(w => w.Account)];

    /// <summary>True for a mod skin every account owns without buying it.</summary>
    public static bool OwnedByEveryone(uint accountItemId) => FreeAccounts.Contains(accountItemId);

    /// <summary>Every mod skin as an economy cosmetic, so it can be sold, granted and recognised as owned.</summary>
    public static IEnumerable<Economy.EconomySkin> CatalogSkins() => Unique.Select(m =>
        new Economy.EconomySkin(m.Account, m.Reward, string.IsNullOrWhiteSpace(m.Name) ? $"Studio skin {m.Reward}" : m.Name!,
            5u, 0, false, m.NameId, m.ImageSet))
        .Concat(Vehicles.Select(v => new Economy.EconomySkin(v.Item, v.Item,
            string.IsNullOrWhiteSpace(v.Name) ? $"Studio paint {v.Item}" : v.Name!, 5u, 0, false, v.NameId, v.ImageSet)))
        .Concat(MoreWeapons.Select(w => new Economy.EconomySkin(w.Account, w.Reward,
            string.IsNullOrWhiteSpace(w.Name) ? $"Weapon {w.Reward}" : w.Name!, 1u, 0, false, w.NameId, w.ImageSet)));

    /// <summary>The economy catalogue with the mod skins added (the release catalogue stays as it is).</summary>
    public static Economy.EconomyCatalog ExtendCatalog(Economy.EconomyCatalog source)
    {
        var extra = CatalogSkins().Where(s => !source.Skins.ContainsKey(s.AccountItemId)).ToArray();
        if (extra.Length == 0) return source;
        return new Economy.EconomyCatalog(source.Skins.Values.Concat(extra), source.Crates.Values,
            source.ScrapyardRewards, source.ScrapyardCost, source.ScrapyardProvenance);
    }

    /// <summary>Store listings: sold skins for Crowns (currency 4) or Skulls (5); free skins are listed
    /// too (as owned). A listing needs the client name text and icon the builder wrote (NameId, ImageSet).</summary>
    public static IEnumerable<Economy.EconomyPurchaseOffer> StoreOffers(Economy.EconomyCatalog catalog)
    {
        foreach (ModSkin mod in Unique)
        {
            if (mod.Library || mod.NameId == 0 || mod.ImageSet == 0 || !catalog.TryGetSkin(mod.Account, out var skin)) continue;
            uint price = Math.Max(1u, mod.Acquire?.Price ?? 0);
            (uint currency, uint amount) = Mode(mod) switch
            {
                "crowns" => (4u, price),
                "skulls" => (Economy.SkullStoreCatalog.CurrencyId, price),
                "free" => (Economy.SkullStoreCatalog.CurrencyId, 1u),   // shown as owned; never charged
                _ => (0u, 0u),
            };
            if (currency == 0) continue;
            yield return new(new(StoreBundleBase + mod.Account, skin.Name, currency, amount, mod.Account, 1,
                Economy.SkullStoreCatalog.CategoryId, mod.NameId, mod.ImageSet, 0));
        }
        foreach (ModWeapon weapon in MoreWeapons)       // shown as owned; never charged
        {
            if (weapon.NameId == 0 || weapon.ImageSet == 0 || !catalog.TryGetSkin(weapon.Account, out var skin)) continue;
            yield return new(new(StoreBundleBase + weapon.Account, skin.Name, Economy.SkullStoreCatalog.CurrencyId, 1u, weapon.Account, 1,
                Economy.SkullStoreCatalog.CategoryId, weapon.NameId, weapon.ImageSet, 0));
        }
    }

    /// <summary>"reward|name" for the F8 panel's skin list, newest first.</summary>
    public static IEnumerable<string> PanelRows() => Mods.Where(m => !m.Library).GroupBy(m => m.Reward).OrderByDescending(g => g.Key)
        .Select(g => $"{g.Key}|{(string.IsNullOrWhiteSpace(g.First().Name) ? $"Studio {g.Key}" : g.First().Name!.Trim().ReplaceLineEndings(" "))}")
        .Concat(MoreWeapons.Select(w => $"{w.Reward}|{(string.IsNullOrWhiteSpace(w.Name) ? $"Weapon {w.Reward}" : w.Name!.Trim().ReplaceLineEndings(" "))}"));

    /// <summary>"id|name" of the user's own vehicles for the F8 panel.</summary>
    public static IEnumerable<string> PanelVehicles() => NewVehicles.Select(v =>
        $"{v.Id}|{(string.IsNullOrWhiteSpace(v.Name) ? $"Studio {v.Id}" : v.Name!.Trim().ReplaceLineEndings(" "))}");

    private static readonly Dictionary<uint, string?> NameByReward =
        Mods.GroupBy(m => m.Reward).ToDictionary(g => g.Key, g => g.First().Name);

    public static bool IsMod(uint rewardItemId) => NameByReward.ContainsKey(rewardItemId);

    private static readonly Dictionary<uint, uint> BaseByReward =
        Mods.Select(m => (Item: m.Reward, m.Base)).Concat(Vehicles.Select(v => (v.Item, v.Base)))
            .GroupBy(m => m.Item).ToDictionary(g => g.Key, g => g.First().Base);

    /// <summary>
    /// The catalogue skin a mod skin was copied from. A skinned item is sent to the client under its
    /// skin's id, so a weapon skin's id must resolve to the base skin's datasheet rows (fire group,
    /// clip, ammo) - without them the gun gets no fire group and drawing it crashes the client.
    /// </summary>
    public static bool TryGetBase(uint rewardItemId, out uint baseRewardItemId) =>
        BaseByReward.TryGetValue(rewardItemId, out baseRewardItemId);

    private static readonly HashSet<uint> OwnMeshRewards =
        [.. Mods.Where(m => !string.IsNullOrEmpty(m.Male) || !string.IsNullOrEmpty(m.Female)).Select(m => m.Reward)];

    /// <summary>True for a mod skin that ships its own mesh instead of re-texturing the base one.</summary>
    public static bool HasOwnMesh(uint rewardItemId) => OwnMeshRewards.Contains(rewardItemId);

    private static readonly Dictionary<uint, uint> GroundByReward =
        Mods.Where(m => m.Ground != 0).GroupBy(m => m.Reward).ToDictionary(g => g.Key, g => g.First().Ground);

    /// <summary>The Models.txt id of a mod weapon skin lying on the ground (mods/skins.json "Ground"), or 0 for the game's.</summary>
    public static uint GroundModelFor(uint rewardItemId) => GroundByReward.GetValueOrDefault(rewardItemId);

    /// <summary>The wardrobe name a mod skin was built with (skins.json "Name"), if any.</summary>
    public static string? NameFor(uint rewardItemId) =>
        NameByReward.TryGetValue(rewardItemId, out string? name) && !string.IsNullOrWhiteSpace(name) ? name : null;

    private static readonly Dictionary<uint, uint> EffectByReward =
        Mods.Where(m => m.Effect != 0).GroupBy(m => m.Reward).ToDictionary(g => g.Key, g => g.First().Effect);

    /// <summary>Material effect (ActorModelMaterialDefinitions id) a mod skin composites, or 0.</summary>
    public static uint EffectFor(uint rewardItemId) => EffectByReward.GetValueOrDefault(rewardItemId);

    /// <summary>Particles of worn skins: the August client's own items whose effect its tables name
    /// (ClientItemDefinitions COMPOSITE_EFFECT_ID), and those of mod skins.</summary>
    private static readonly Dictionary<uint, uint> CompositeByReward =
        Mods.Where(m => m.Composite != 0).Select(m => (m.Reward, m.Composite))
            .Concat([
                (3439u, 5700u),     // Rainbow Unicorn Mask: sparkles
                (3440u, 5701u),     // Nightmare Mask: smoking eyes
                (3727u, 5669u),     // Red Infernal Demon Mask: glowing eyes
                (3862u, 5668u),     // Green Infernal Demon Mask
                (3900u, 5697u),     // Holiday Hoodie: lights
            ])
            .GroupBy(m => m.Item1).ToDictionary(g => g.Key, g => g.First().Item2);

    public static bool AnyComposites => CompositeByReward.Count != 0;

    /// <summary>The composite effect (particles) of a worn skin, or 0.</summary>
    public static uint CompositeFor(uint rewardItemId) => CompositeByReward.GetValueOrDefault(rewardItemId);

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
                EquipmentSlotId = HasOwnPlace(mod) && source.EquipmentSlotId != 0 ? mod.Slot : source.EquipmentSlotId,
                CategoryPrototypeId = HasOwnPlace(mod) && source.EquipmentSlotId != 0 ? mod.Category : source.CategoryPrototypeId,
                TextureAlias = string.IsNullOrEmpty(mod.Alias) ? source.TextureAlias : mod.Alias,
                MaleModelName = string.IsNullOrEmpty(mod.Male) ? source.MaleModelName : mod.Male,
                FemaleModelName = string.IsNullOrEmpty(mod.Female) ? (string.IsNullOrEmpty(mod.Male) ? source.FemaleModelName : mod.Male) : mod.Female,
            });
        }
        return list;
    }


    /// <summary>The menu's account-item list with every free mod skin added as one owned copy (sold ones
    /// are owned once bought, through the economy store).
    /// Without this the client never receives the account items and shows no wardrobe tiles.</summary>
    public static IReadOnlyList<Economy.OwnedAccountItem> WithModItems(IReadOnlyList<Economy.OwnedAccountItem> items)
    {
        if (Mods.Length == 0 && Vehicles.Length == 0 && MoreWeapons.Length == 0) return items;
        var have = items.Select(item => item.AccountItemId).ToHashSet();
        var list = new List<Economy.OwnedAccountItem>(items);
        foreach (ModSkin mod in Mods)
            if (OwnedByEveryone(mod.Account) && have.Add(mod.Account))
                list.Add(new Economy.OwnedAccountItem(SetSkinItemManager.CatalogInstanceBase + mod.Account,
                    mod.Account, mod.Reward, 1, "skin-mod", Scrappable: false));
        foreach (ModVehicle paint in Vehicles)
            if (have.Add(paint.Item))
                list.Add(new Economy.OwnedAccountItem(SetSkinItemManager.CatalogInstanceBase + paint.Item,
                    paint.Item, paint.Item, 1, "skin-mod", Scrappable: false));
        foreach (ModWeapon weapon in MoreWeapons)
            if (have.Add(weapon.Account))
                list.Add(new Economy.OwnedAccountItem(SetSkinItemManager.CatalogInstanceBase + weapon.Account,
                    weapon.Account, weapon.Reward, 1, "skin-mod", Scrappable: false));
        return list;
    }

    /// <summary>Owned instance ids with the mod skins' synthetic instances added.</summary>
    public static IReadOnlyDictionary<uint, ulong> WithModInstances(IReadOnlyDictionary<uint, ulong> owned)
    {
        if (Mods.Length == 0 && Vehicles.Length == 0 && MoreWeapons.Length == 0) return owned;
        var map = new Dictionary<uint, ulong>(owned);
        foreach (ModSkin mod in Mods)
            if (OwnedByEveryone(mod.Account)) map.TryAdd(mod.Account, SetSkinItemManager.CatalogInstanceBase + mod.Account);
        foreach (ModVehicle paint in Vehicles) map.TryAdd(paint.Item, SetSkinItemManager.CatalogInstanceBase + paint.Item);
        foreach (ModWeapon weapon in MoreWeapons) map.TryAdd(weapon.Account, SetSkinItemManager.CatalogInstanceBase + weapon.Account);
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
            return Merge(source, extra, out note);
        }
        catch (Exception error)
        {
            note = $"skin mod appearance ignored: {error.Message}";
            return source;
        }
    }

    internal static byte[] Merge(byte[] source, byte[] extra, out string note)
    {
        var a = Sections(source); var b = Sections(extra);
        if (b.TailLength != 0) throw new InvalidDataException("mod appearance has trailing bytes");
        // One item listed twice makes the whole table unusable, and then every skin in the game is white. A mod's
        // item replaces the release's entry of the same number; what a file lists twice counts once.
        byte[] modMaps = MapsWithout(extra, b, [], out HashSet<uint> modItems, out int modCount);
        byte[] maps = MapsWithout(source, a, modItems, out _, out int mapCount);
        using var o = new MemoryStream(source.Length + extra.Length);
        o.Write(source, 0, 2);
        void Count(int n) { Span<byte> c = stackalloc byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(c, (uint)n); o.Write(c); }
        Count(a.Rows + b.Rows); o.Write(source, a.RowsAt, a.RowsLen); o.Write(extra, b.RowsAt, b.RowsLen);
        Count(mapCount + modCount); o.Write(maps); o.Write(modMaps);
        Count(a.Params + b.Params); o.Write(source, a.ParamsAt, a.ParamsLen); o.Write(extra, b.ParamsAt, b.ParamsLen);
        o.Write(source, source.Length - a.TailLength, a.TailLength);
        note = $"skin mods: +{b.Rows} appearance rows, +{modCount} item maps, +{b.Params} shader values"
            + (a.Maps - mapCount + b.Maps - modCount is > 0 and int doubles ? $" ({doubles} item map(s) were there twice)" : "");
        return o.ToArray();
    }

    /// <summary>The item maps of a packet without those of the items in <paramref name="drop"/>, each item once.</summary>
    private static byte[] MapsWithout(byte[] p, Layout layout, HashSet<uint> drop, out HashSet<uint> items, out int count)
    {
        items = [];
        using var kept = new MemoryStream(layout.MapsLen);
        int at = layout.MapsAt;
        for (int i = 0; i < layout.Maps; i++)
        {
            uint item = BinaryPrimitives.ReadUInt32LittleEndian(p.AsSpan(at));
            int length = 8 + 4 * (int)BinaryPrimitives.ReadUInt32LittleEndian(p.AsSpan(at + 4));
            if (!drop.Contains(item) && items.Add(item)) kept.Write(p, at, length);
            at += length;
        }
        count = items.Count;
        return kept.ToArray();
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
