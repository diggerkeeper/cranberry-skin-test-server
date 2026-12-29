using Cranberry.Zone.Combat;

namespace Cranberry.Zone.Bots;

public enum ArmKind { None, Melee, Bow, Pistol, Rifle, Shotgun, Sniper }

/// <summary>How a bot handles one weapon. Damage, magazine and timing come from the server's own tables.</summary>
public sealed record BotArm(uint Item, ArmKind Kind, float Range, float Kick, int Worth)
{
    public const uint Ar15 = 2425, Ak47 = 2229, Pump = 1374, Hunting = 1899, Magnum = 1718, M1911 = 2, M9 = 1997, R380 = 1991,
        Recurve = 1986, Crossbow = 2246, Machete = 83, Knife = 84;

    public uint Definition { get; } = RetailBalance.WeaponDefinitionIdFor(Item);
    public int Clip { get; } = Kind is ArmKind.None or ArmKind.Melee ? 0 : Kind == ArmKind.Bow ? 1 : Math.Max(1, RetailBalance.ClipSize(Item));
    public int RefireMs { get; } = Kind is ArmKind.None or ArmKind.Melee ? 900 : Math.Max(100, RetailBalance.RefireGateMs(Item, 40));
    public int ReloadMs { get; } = Math.Clamp(RetailBalance.ReloadTimeMs(Item), Kind == ArmKind.Shotgun ? 600 : 1200, 5000);
    public uint Ammo { get; } = Kind is ArmKind.None or ArmKind.Melee ? 0 : AmmoTypes.AmmoItemFor(Item);
    public bool ShellByShell => Kind == ArmKind.Shotgun;

    public static BotArm Fists { get; } = new(0, ArmKind.None, 1.8f, 0, 0);
    // Kick: degrees the muzzle climbs per shot before the shooter fights it down.
    private static readonly Dictionary<uint, BotArm> Known = new[]
    {
        new BotArm(Ar15, ArmKind.Rifle, 130, 0.62f, 100), new BotArm(Ak47, ArmKind.Rifle, 110, 0.85f, 94),
        new BotArm(Hunting, ArmKind.Sniper, 220, 2.5f, 110), new BotArm(Pump, ArmKind.Shotgun, 13, 2.2f, 80),
        new BotArm(Magnum, ArmKind.Pistol, 60, 1.8f, 55), new BotArm(M1911, ArmKind.Pistol, 40, 1.0f, 45),
        new BotArm(M9, ArmKind.Pistol, 40, 0.7f, 42), new BotArm(R380, ArmKind.Pistol, 35, 0.7f, 38),
        new BotArm(Recurve, ArmKind.Bow, 45, 0.4f, 30), new BotArm(Crossbow, ArmKind.Bow, 50, 0.4f, 33),
        new BotArm(Machete, ArmKind.Melee, 2.4f, 0, 15), new BotArm(Knife, ArmKind.Melee, 2.0f, 0, 12),
    }.ToDictionary(a => a.Item);

    /// <summary>The ground variant of the AR (10) is the same rifle as the one a survivor holds.</summary>
    public static uint Canonical(uint item) => item is 10 ? Ar15 : item;
    public static BotArm Of(uint item) => Known.GetValueOrDefault(Canonical(item), Fists);
}

public struct BotGun
{
    public uint Item;
    public int Magazine;
    public int Reserve;
    public readonly bool Any => Item != 0;
    public readonly bool Loaded => Item != 0 && (Magazine > 0 || BotArm.Of(Item).Kind == ArmKind.Melee);
    public readonly bool Usable => Item != 0 && (Magazine + Reserve > 0 || BotArm.Of(Item).Kind == ArmKind.Melee);
}
