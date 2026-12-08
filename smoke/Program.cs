using Cranberry.Zone;
using Cranberry.Zone.Appearance;

// Offline check of the skin-mod build against the real release table and the real mods folder.
string table = args.Length > 0 ? args[0] : "";
Console.WriteLine($"mods file: {CranberrySkinMods.FilePath} exists={File.Exists(CranberrySkinMods.FilePath)}");
Console.WriteLine($"apparel {AugustSkinCatalog.Apparel.Count}, weapons {AugustSkinCatalog.Weapons.Count}, mod accounts {CranberrySkinMods.AccountItemIds.Count}, mod models {CranberrySkinMods.Models.Length}");
foreach (var m in CranberrySkinMods.Models.Take(3))
    Console.WriteLine($"  model {m.Id} {m.File}: CanLoad={AugustModelCatalog.CanLoad(m.Id)} Ships={AugustAssetIndex.Ships(m.File)}");
bool ok = AugustDynamicAppearanceTable.TryLoad(table, out var t, out string status);
Console.WriteLine($"table ok={ok}: {status}");
if (t is not null)
{
    foreach (uint item in new uint[] { 20001, 20123, 20021, 20017, 2375 })
        Console.WriteLine($"  item {item}: rows [{string.Join(",", t.AppearanceRowsFor(item))}]");
}
var probe = AugustSkinCatalog.Apparel.FirstOrDefault(e => e.RewardItemId == 20123);
Console.WriteLine($"20123 -> {probe}");
Console.WriteLine($"ModelForReward(20123, male) = {AugustWornSkins.ModelForReward(20123, 1)}");
Console.WriteLine($"effect for 25000 = {AugustMaterialEffects.EffectIdFor(25000)}, 3720 = {AugustMaterialEffects.EffectIdFor(3720)}");
Console.WriteLine($"ModelForReward(25000, female) = {AugustWornSkins.ModelForReward(25000, 2)}");
var menu = CranberrySkinMods.WithModItems(Array.Empty<Cranberry.Zone.Economy.OwnedAccountItem>());
Console.WriteLine($"menu account items from mods: {menu.Count}, first {(menu.Count > 0 ? menu[0].AccountItemId : 0)}");
var reg = Cranberry.Zone.DevConsole.Commands.CommandCatalog.Build();
Console.WriteLine($"console registry built: wear={reg.ByName("wear")?.Name} skins={reg.ByName("skins")?.Name} skin={reg.ByName("skin")?.Name} mods={reg.ByName("mods")?.Name} {reg.Summary}");
