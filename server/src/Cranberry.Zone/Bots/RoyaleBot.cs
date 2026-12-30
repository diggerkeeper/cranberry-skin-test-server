using System.Numerics;
using Cranberry.Zone.Combat;
using Cranberry.Zone.Movement;

namespace Cranberry.Zone.Bots;

public enum BotAct { Idle, Loot, Fight, Cover, Heal, Flee, Search, Gas, Roam, Camp, Throw, Craft, Follow, Drive }

/// <summary>What one bot carries, knows and does. Only <see cref="BotRoyale"/> changes it.</summary>
/// <summary>Turn and shoot back, zigzag, make for cover, or lose his head.</summary>
internal enum BotShock { None, Back, Dodge, Cover, Panic }

public sealed class RoyaleBot
{
    public RoyaleBot(BotPerson person, PracticeTarget body, ulong team, ulong seed)
    {
        Person = person; Body = body; Team = team;
        Random = new(seed);
        StyleShift = Random.Unit();
    }

    public BotPerson Person { get; }
    public PracticeTarget Body { get; }
    public ulong Id => Body.WorldGuid;
    public ulong Team { get; internal set; }
    public BotRandom Random;
    public float StyleShift { get; }

    // body
    public Vector3 Position => Body.Position;
    public Vector3 Velocity { get; internal set; }
    /// <summary>The way the feet go; <see cref="Look"/> is the way the body faces and the gun points.</summary>
    public float Heading { get; internal set; }
    public float Look { get; internal set; }
    public float Pitch { get; internal set; }
    public float Speed { get; internal set; }
    public bool Crouched { get; internal set; }
    /// <summary>Off the ground for the eye. In the lobby he is Falling for the simulation only and stands on his feet.</summary>
    public bool Airborne => JumpMs > 0 || Falling && Sink < 0 || Ledge is not null;
    /// <summary>Down from a roof: from, to and how much of it is done.</summary>
    internal (Vector3 From, Vector3 To, float Done)? Ledge;
    internal int Cornered;
    public bool Falling { get; internal set; }
    /// <summary>A jump lasts 700 ms: up for the first half.</summary>
    public bool Rising => JumpMs > 350;
    /// <summary>Metres a second upwards, of a 0.9 m jump.</summary>
    public float Rise => Falling ? Sink : JumpMs > 0 ? 3.6f / 0.7f * (JumpMs / 350 - 1) : 0;
    /// <summary>Under the canopy: metres a second, downwards negative.</summary>
    internal float Sink;
    internal MouseTurn Mouse;
    internal ulong ShownGun;
    /// <summary>The car he drives, or null on foot.</summary>
    public BotRide? Ride { get; internal set; }
    /// <summary>The car of a real player he sits in as a passenger, or 0.</summary>
    public ulong Guest { get; internal set; }
    internal long NextWord;
    internal long OutfitAt;
    /// <summary>The noise of a fight he is on his way to.</summary>
    internal Vector3? Lure;
    internal long LureUntil, NextLure;
    /// <summary>What a hit does to him for the next seconds, whatever he was about to do.</summary>
    internal BotShock Shock;
    internal long ShockUntil, ShockTurn;
    internal float ShockYaw;
    internal bool Outfitted;
    internal long NextBring;
    internal ulong OwnCar;
    internal long NextDrive, CarUntil, HitByCar;
    internal Vector3 DriveTo;
    internal BotCar? Car;
    /// <summary>Character.WeaponStance: 0 lowered (a sprint), 1 ready, 2 down the sights.</summary>
    public uint Stance { get; internal set; } = 1;
    internal float JumpMs;
    internal float FloorY;
    public bool Sprinting => Speed > 5.2f;
    public float Eyes => Crouched ? 1.05f : 1.6f;
    public float Height => Crouched ? 1.25f : 1.8f;
    public Vector3 Eye => Position + new Vector3(0, Eyes, 0);

    // gear: 0 long gun, 1 shotgun, 2 side arm, bow or blade
    public readonly BotGun[] Guns = new BotGun[3];
    public int Hand { get; internal set; } = 2;
    public uint Held => Guns[Hand].Item;
    /// <summary>What the others see in his hand: the grenade for as long as he is throwing it.</summary>
    public uint Shown => Throwing ? 65 : Held;
    public bool Throwing => Busy >= 5;
    public BotArm Arm => BotArm.Of(Held);
    public uint Backpack { get; internal set; }
    public bool MilitaryPack { get; internal set; }
    public uint Shoes { get; internal set; }
    public FootwearTier ShoeTier => Footwear.TierFor(Shoes);
    public int Helmets { get; internal set; }        // spare ones, in the pack
    public uint SpareHelmet { get; internal set; }
    public int Kits { get; internal set; }
    public int Bandages { get; internal set; }
    public int Frags { get; internal set; }
    public int Smokes { get; internal set; }
    public int Tape { get; internal set; }
    public int Composite { get; internal set; }
    public int Scrap { get; internal set; }
    public bool HasHelmet => Body.HelmetItemId != 0 && Body.Armour.HelmetIntact;
    public bool HasArmour => Body.BodyArmourItemId != 0 && Body.Armour.BodyAbsorbsLeft > 0;
    public int Kills { get; internal set; }

    // mind
    public BotAct Act { get; internal set; }
    public Vector3? Goal { get; internal set; }
    public ulong Target { get; internal set; }
    public bool TargetVisible { get; internal set; }
    public Vector3 LastSeen { get; internal set; }
    public long LastSeenMs { get; internal set; }
    public bool Awake { get; internal set; }          // full detail
    internal long AwakeUntil, NextThink, NextLook, ReadyToShoot, NextShot, BusyUntil, UnderFireMs, NextGesture, StuckSince, SpottedMs, ActSince, NextGrenade, DownedAt, NextGlance, SightsUntil;
    internal float Glance, Rest;
    internal int Busy;                                // 0 none, 1 reload, 2 heal, 3 pickup, 4 craft, 5 takes a grenade out, 6 winds up, 7 arm comes down
    internal readonly Dictionary<ulong, float> Awareness = [];
    internal ulong HitBy;
    internal Vector3 HitFrom;
    internal long HeadUntil;
    internal bool HeadNow;
    internal float Kick, AimYaw, AimPitch, DriftYaw, DriftPitch;
    internal int Burst, String;
    /// <summary>He holds the AK down for this string instead of tapping it.</summary>
    internal bool Spray;
    /// <summary>The finger is on the trigger: an automatic rifle keeps firing on every screen until it is let go.</summary>
    internal bool Pulled;
    internal long PulledUntil;
    /// <summary>This leg is for getting away, not for shooting.</summary>
    internal bool RunLeg;
    internal float Side = 1, SlideSide = 1;
    internal long LegUntil;
    internal List<Vector3>? Path;
    internal int PathAt;
    internal Vector3 PathGoal, StuckAt;
    internal int StuckCount, Lost, Detours;
    internal Vector3? Detour;
    internal long DetourUntil;
    internal BotLoot? Wanted;
    internal readonly Dictionary<object, long> Ignored = [];
    internal float HealLeft;
    internal float Bleed;
    internal long NextSecond;
    internal double Debt;                              // abstract time not simulated yet
    public Vector3 Landing { get; internal set; }

    /// <summary>0..1; anger, fear and being shot at pull it down, calm people less.</summary>
    internal float Calm(long now)
    {
        float hurt = 1 - Body.Health / (float)Body.MaxHealth;
        float fire = now - UnderFireMs < 2500 && UnderFireMs != 0 ? 1 : 0;
        return Math.Clamp(1 - (1 - Person.Nerves) * (0.35f + 0.55f * fire + 0.35f * hurt), 0.05f, 1);
    }

    public int BestGun(float distance)
    {
        int best = 2; float worth = -1;
        for (int i = 0; i < 3; i++)
        {
            if (!Guns[i].Usable) continue;
            var arm = BotArm.Of(Guns[i].Item);
            float value = arm.Kind switch
            {
                ArmKind.Shotgun => distance < 9 ? 130 : distance < 14 ? 85 : 3,
                ArmKind.Sniper => distance > 55 ? 125 : 40,
                ArmKind.Melee => distance < 3 ? 40 : 2,
                _ => arm.Worth * (distance > arm.Range ? 0.4f : 1),
            };
            if (Guns[i].Magazine == 0 && arm.Clip > 0) value *= 0.55f;
            if (value > worth) { worth = value; best = i; }
        }
        return best;
    }

    public bool Armed => Guns.Any(g => g.Usable && BotArm.Of(g.Item).Kind > ArmKind.Melee);
    public float GearScore => Guns.Max(g => g.Usable ? BotArm.Of(g.Item).Worth : 0) / 100f + (HasHelmet ? 0.5f : 0) + (HasArmour ? 0.4f : 0);
}

/// <summary>Something on the floor. <paramref name="Key"/> is the host's own handle.</summary>
public readonly record struct BotLoot(object Key, uint Item, uint Count, Vector3 At, bool Bag = false);

public interface IBotLoot
{
    void Near(Vector3 at, float radius, List<BotLoot> into);
    /// <summary>Takes it for good, or returns nothing when somebody was faster. A bag gives its whole content.</summary>
    /// <param name="wants">What to take out of a bag; the rest stays in it.</param>
    IReadOnlyList<(uint Item, uint Count)> Take(in BotLoot loot, Func<uint, bool>? wants = null);
}

/// <summary>A real player as the bots meet him.</summary>
public readonly record struct BotHuman(ulong Id, ulong Team, Vector3 Position, Vector3 Velocity, bool Crouched, bool InVehicle,
    bool Vulnerable, float ShoeNoise = 1);

/// <summary>The ring now, the ring it is heading for, and when it starts to move.</summary>
public readonly record struct BotGas(Vector3 Centre, float Radius, Vector3 NextCentre, float NextRadius, float SecondsLeft, int DamagePerSecond, int Phase)
{
    public static BotGas None { get; } = new(default, float.MaxValue, default, float.MaxValue, float.MaxValue, 0, 0);
    public bool Outside(Vector3 at) => Flat(at, Centre) > Radius;
    public static float Flat(Vector3 a, Vector3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
}

public enum BotEventKind { Shot, Swap, Dress, Reload, ReloadEnd, Heal, HealEnd, Emote, EmoteEnd, Throw, Explode, Smoke, Pickup, Died, HitHuman, Stance, Door, Say, Trigger, Release }

/// <summary>Something others can see or feel. Shots: At is the aim point. Throw: Head 0 the arm goes back, 1 it leaves the hand. HitHuman: Head and Body pellets landed on Other.</summary>
public readonly record struct BotEvent(BotEventKind Kind, RoyaleBot Bot, Vector3 At = default, ulong Other = 0, uint Item = 0,
    int Head = 0, int Body = 0, float Distance = 0, string Text = "");
