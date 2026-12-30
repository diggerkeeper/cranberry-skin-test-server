using Cranberry.Zone.Appearance;
using Cranberry.Zone.Combat;
using Cranberry.Zone.Economy;
using Cranberry.Zone.Inventory;

namespace Cranberry.Zone.Bots;

/// <summary>The clothes and gun skins a person owns, drawn once from his look number by the client's own rarity.</summary>
public sealed class BotLook
{
    private readonly CharacterVisuals _visuals;
    private readonly AugustDynamicAppearanceTable? _appearance;
    private readonly List<AugustSkinCatalogEntry> _clothes = [];
    private readonly Dictionary<uint, AugustSkinCatalogEntry> _guns = [];
    private readonly AugustSkinCatalogEntry? _helmet;

    public uint Gender => _visuals.Gender;

    private static readonly Lazy<Dictionary<uint, uint>> Rarity = new(() =>
    {
        var map = new Dictionary<uint, uint>();
        foreach (var skin in EconomyCatalogData.Create().Skins.Values) map[skin.RewardItemId] = skin.RarityId;
        return map;
    });

    public BotLook(BotPerson person, BotRules rules, AugustDynamicAppearanceTable? appearance)
    {
        var random = new BotRandom((ulong)person.Look * 7919);
        _appearance = appearance;
        uint gender = random.Chance(0.35f) ? 2u : 1u;
        uint[] heads = gender == 2 ? [3, 4, 6, 8] : [1, 2, 5, 7];
        uint head = heads[random.Range(heads.Length)];
        _visuals = CharacterVisuals.FromSelection(gender, head, head, head, 270);
        // Ranks above gold have had more crates to open.
        double lift = ((int)person.Tier - 3) * 0.12;
        // The ghillie suit is found in a match; nobody wears one in the lobby.
        foreach (uint slot in (ReadOnlySpan<uint>)[3, 4])
            if (random.Chance(0.93f) && Pick(AugustSkinCatalog.Apparel, e => e.EquipmentSlotId == slot && !e.MaleModelName.Contains("Ghillie", StringComparison.OrdinalIgnoreCase), rules, lift, ref random) is { } worn) _clothes.Add(worn);
        if (random.Chance(0.55f)) _helmet = Pick(AugustSkinCatalog.Apparel, e => e.EquipmentSlotId == 1 && AugustWorldEquipmentPolicy.IsHelmetModel(e.MaleModelName), rules, lift, ref random);
        foreach (uint gun in (ReadOnlySpan<uint>)[BotArm.Ar15, BotArm.Ak47, BotArm.Pump, BotArm.Hunting, BotArm.Magnum, BotArm.M1911, BotArm.M9])
            if (random.Chance(0.6f) && AugustWornSkins.TryGetCategory(gun, out uint category)
                && Pick(AugustSkinCatalog.Weapons, e => e.CategoryPrototypeId == category, rules, lift, ref random) is { } skin) _guns[gun] = skin;
    }

    private static AugustSkinCatalogEntry? Pick(IReadOnlyList<AugustSkinCatalogEntry> from, Func<AugustSkinCatalogEntry, bool> fits,
        BotRules rules, double lift, ref BotRandom random)
    {
        double sum = rules.Skins.Values.Sum(), roll = random.Unit() * sum;
        roll = Math.Clamp(roll + lift * sum * random.Unit(), 0, sum - 1e-6);
        uint rarity = 5;
        foreach (var (id, weight) in rules.Skins.OrderBy(s => s.Key)) { if (uint.TryParse(id, out uint r)) rarity = r; if ((roll -= weight) < 0) break; }
        // Nothing of that colour for this slot: the next plainer one.
        for (; rarity >= 5; rarity--)
        {
            var all = from.Where(e => fits(e) && e.MaleModelName.Length > 0 && Rarity.Value.GetValueOrDefault(e.RewardItemId) == rarity).ToArray();
            if (all.Length > 0) return all[random.Range(all.Length)];
        }
        return null;
    }

    private CharacterEquipmentAttachment Skin(AugustSkinCatalogEntry entry, uint slot)
    {
        uint group = _appearance?.ShaderGroupFor(entry.RewardItemId, Gender) ?? 0;
        return new(entry.ModelNameFor(Gender), slot, entry.TextureAlias, ShaderParameterGroupId: group,
            AppearanceIds: _appearance?.AppearanceRowsFor(entry.RewardItemId, Gender) ?? []);
    }

    private CharacterEquipmentAttachment? Item(uint item, uint slot)
    {
        string? sheet = InventoryItemFacts.TryGet(item, out var fact) ? fact.ModelName : null;
        if (!AugustWornVisuals.TryResolveMesh(item, Gender, sheet, out string model, out uint group))
        {
            model = AugustWornSkins.ModelForReward(item, Gender) ?? "";
            if (model.Length == 0) return null;
        }
        return new(model, slot, ShaderParameterGroupId: group != 0 ? group : _appearance?.ShaderGroupFor(item, Gender) ?? 0,
            AppearanceIds: _appearance?.AppearanceRowsFor(item, Gender) ?? []);
    }

    /// <summary>Everything visible on him right now.</summary>
    public IReadOnlyList<CharacterEquipmentAttachment> Dress(RoyaleBot bot)
    {
        var result = _visuals.StarterOutfit.Where(a => a.SlotId != 7).ToList();
        void Put(CharacterEquipmentAttachment? piece)
        {
            if (piece is null || string.IsNullOrEmpty(piece.ModelName)) return;
            result.RemoveAll(a => a.SlotId == piece.SlotId);
            result.Add(piece);
        }
        Put(new(_visuals.HeadModel, 15, ShaderParameterGroupId: _visuals.SkinToneId));
        Put(new(_visuals.HairModel, 27));
        foreach (var worn in _clothes) Put(Skin(worn, worn.EquipmentSlotId));
        if (bot.Shoes != 0) Put(Item(bot.Shoes, 5));
        if (bot.Backpack != 0) Put(Item(bot.Backpack, 10));
        if (bot.HasHelmet) Put(_helmet is { } own ? Skin(own, 1) : Item(bot.Body.HelmetItemId, 1));
        if (bot.HasArmour) Put(Item(bot.Body.BodyArmourItemId, 100));
        uint held = bot.Falling ? 0 : bot.Shown;
        Put(held == 0 ? new("Weapon_Empty.adr", 7) : _guns.TryGetValue(held, out var skin) ? Skin(skin, 7) : Item(held, 7) ?? new("Weapon_Empty.adr", 7));
        return [.. result.OrderBy(a => a.SlotId)];
    }

    /// <summary>What he wears on chest and legs: the plain piece and the skin over it.</summary>
    public IEnumerable<(uint Item, uint Skin)> Clothes => _clothes.Select(c => (c.CategoryPrototypeId, c.RewardItemId));

    public uint HelmetSkin => _helmet?.RewardItemId ?? 0;

    /// <summary>The item the kill feed draws: the gun with its skin.</summary>
    public uint FeedItem(uint item) => _guns.TryGetValue(item, out var skin) ? skin.RewardItemId : item;
}
