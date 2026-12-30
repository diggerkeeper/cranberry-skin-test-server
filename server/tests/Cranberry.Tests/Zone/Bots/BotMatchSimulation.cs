using System.Diagnostics;
using System.Numerics;
using Cranberry.Zone;
using Cranberry.Zone.Bots;
using Cranberry.Zone.Combat;
using Cranberry.Zone.Gas;
using Cranberry.Zone.Loot;
using Cranberry.Zone.Match;
using Xunit.Abstractions;

namespace Cranberry.Tests.Zone.Bots;

/// <summary>Whole matches on the real map with the real loot, much faster than real time.</summary>
[Collection("bots")]
public sealed class BotMatchSimulation(ITestOutputHelper output)
{
    internal sealed record World(BotMap Map, Z2LootLayout Loot, Z2DropPois Places, BotGround Ground, BotStructures Walls);
    internal static readonly Lazy<World> Shared = new(() =>
    {
        var land = AirdropTerrain.LoadDefault();
        var walls = BotStructures.Load(BotStructures.DefaultPath);
        var ground = BotGround.Load(BotGround.DefaultPath);
        var map = new BotMap((x, z) => !land.TryGetHeight(x, z, out float y) ? null : ground.Water(x, z) is float level ? MathF.Max(y, level - BotLand.Draught) : y,
            walls, BotLand.Build(land, ground).Height, Cranberry.Zone.World.Doors.Z2Doors.LoadDefault());
        var spawns = Z2LootSpawns.LoadDefault();
        return new(map, Z2LootLayout.Build(spawns, LootTables.LoadDefault(), 77), Z2DropPois.Build(spawns, new DropOptions()), ground, walls);
    });

    internal static (BotRoyale Match, GasSchedule Gas, BotGroundLoot Loot) Begin(int count, ulong seed, string field = "normal", int squad = 1)
    {
        var world = Shared.Value;
        var rules = new BotRules();
        var loot = new BotGroundLoot(world.Loot, new());
        var match = new BotRoyale(world.Map, loot, rules, seed) { Squads = squad > 1, Cars = new Garage(seed), Ground4 = world.Ground, Walls = world.Walls, SearchInline = true };
        var roster = BotRoster.Read(File.ReadLines(Path.Combine(BotRules.Folder, BotRoster.FileName)), out _);
        var settings = new GasSettings();
        var people = BotRoster.Draw(roster, rules, field, count, seed);
        var who = Enumerable.Range(0, count).Select(i => new DropParticipant((ulong)i + 1, (ulong)(i / squad) + 1)).ToArray();
        var plan = PopulationMatchPlan.Create(world.Places, new DropOptions(), settings, true, seed, who, squad);
        for (int i = 0; i < count; i++)
        {
            Vector3 at = plan.Spawns.Players[(ulong)i + 1].Position;
            var bot = new RoyaleBot(people[i], new PracticeTarget((ulong)i + 1, (uint)i + 1, at, new(0, 0, 0, 1), 10_000), (ulong)(i / squad) + 1, seed * 1000 + (ulong)i) { Landing = at };
            match.Add(bot);
            match.Land(bot, 1000);
        }
        match.RollSniper();
        return (match, plan.Schedule, loot);
    }

    /// <summary>The match's parked cars, without packets.</summary>
    internal sealed class Garage : IBotCars
    {
        internal readonly Dictionary<ulong, (Vector3 At, float Yaw)> Parked = [];
        internal readonly Dictionary<ulong, ulong> Taken = [];
        public Garage(ulong seed, double chance = 0.8)
        {
            var random = new BotRandom(seed);
            foreach (ref readonly var pad in Cranberry.Zone.Vehicles.VehicleAnchorSet.LoadDefault().Anchors)
                if (random.Chance((float)chance)) Parked.Add((ulong)Parked.Count + 900_000, (pad.Position, pad.Yaw));
        }
        public BotCar? Near(Vector3 at, float radius) => Parked.Where(p => Vector3.Distance(p.Value.At, at) < radius).OrderBy(p => Vector3.Distance(p.Value.At, at))
            .Select(p => (BotCar?)new BotCar(p.Key, p.Value.At, p.Value.Yaw)).FirstOrDefault();
        public bool Enter(in BotCar car, RoyaleBot bot) { if (!Parked.Remove(car.Id)) return false; Taken[bot.Id] = car.Id; return true; }
        public void Leave(RoyaleBot bot) { if (Taken.Remove(bot.Id, out ulong car)) Parked[car] = (bot.Position, bot.Look); }
        public ulong Bring(Vector3 at, float yaw, ulong own)
        {
            if (Parked.Count == 0) return 0;
            ulong car = Parked.ContainsKey(own) ? own : Parked.MaxBy(p => Vector3.Distance(p.Value.At, at)).Key; Parked[car] = (at, yaw); return car;
        }
        public bool Drives(RoyaleBot bot) => Taken.ContainsKey(bot.Id);
    }

    internal static BotGas GasAt(GasSchedule gas, long clock)
    {
        var active = gas.ActiveCircleAt(clock);
        int phase = gas.PhaseIndexAt(clock);
        if (phase == 0) return new(active.Centre, active.Radius, active.Centre, active.Radius, 9999, 0, 0);
        var p = gas.Phase(phase);
        return new(active.Centre, active.Radius, p.Target.Centre, p.Target.Radius, Math.Max(0, (p.ShrinkStartAtMs - clock) / 1000f),
            gas.IsLethalAt(clock) ? (int)(gas.Settings.DamageForPhase(phase) * 1000 / gas.Settings.TickPeriodMs) : 0, phase);
    }

    [Theory]
    [InlineData(11ul, false)]
    [InlineData(12ul, true)]
    [InlineData(13ul, true)]
    public void AWholeMatch(ulong seed, bool followed)
    {
        var (match, gas, loot) = Begin(149, seed);
        var times = new List<double>();
        var curve = new List<string>();
        int awake = 0, awakeMax = 0, shots = 0, human = 0; long now = 1000;
        long end = gas.FinishedAtMs + 60_000;
        var follow = match.Bots[0];
        var stuck = new List<string>();
        match.Stuck = (b, to) => stuck.Add($"{b.Act} {b.Id} path {b.Path is not null} at {b.Position:0.0} to {to:0.0} floor {Shared.Value.Map.Floor(b.Position.X, b.Position.Z, b.Position.Y)}");
        for (; now < end && match.Alive > 1; now += 100)
        {
            // A spectator who hops from one living bot to the next keeps a full-detail circle busy all match long.
            if (followed && !follow.Body.IsAlive) follow = match.Bots.First(b => b.Body.IsAlive);
            var events = match.Tick(now, [], GasAt(gas, now), followed ? [follow.Position] : null);
            times.Add(match.LastTickMs);
            if (match.LastTickMs > 60) stuck.Add($"slow {now / 1000}s {match.LastTickMs:0} to ");
            shots += events.Count(e => e.Kind == BotEventKind.Shot);
            awake = match.Bots.Count(b => b.Awake && b.Body.IsAlive); awakeMax = Math.Max(awakeMax, awake);
            // The first gas starts to move about six minutes in: roughly half of them are left, and nearly all have the usual kit.
            if (now == 371_000)
            {
                Assert.InRange(match.Alive, 50, 100);
                var left = match.Bots.Where(b => b.Body.IsAlive).ToArray();
                Assert.True(left.Count(b => b.Guns[1].Any && b.Guns[0].Any) > left.Length * 0.9 && left.Count(b => b.Guns[0].Item == BotArm.Ak47) < left.Length * 0.35);
                Assert.True(left.Count(b => b.HasHelmet) > left.Length * 0.75 && left.Average(b => b.Helmets) > 0.6);
            }
            // Late in the match most people have a car, wherever the rings lie. Nothing is brought to where somebody looks.
            if (now == 1_081_000 && !followed)
                Assert.InRange(match.Bots.Count(b => b.Body.IsAlive && (b.Ride is not null || ((Garage)match.Cars!).Near(b.Position, 60) is not null)) / (float)match.Alive, 0.45f, 1);
            if (now % 60_000 == 1000)
            {
                var alive = match.Bots.Where(b => b.Body.IsAlive).ToArray();
                curve.Add($"{now / 60000}':{alive.Length} rifle {alive.Average(b => b.Guns[0].Any ? 100 : 0):0}% pump {alive.Average(b => b.Guns[1].Any ? 100 : 0):0}% helmet {alive.Average(b => b.HasHelmet ? 100 : 0):0}% vest {alive.Average(b => b.HasArmour ? 100 : 0):0}% spare {alive.Average(b => b.Helmets):0.0} AK {alive.Average(b => b.Guns[0].Item == BotArm.Ak47 ? 100 : 0):0}% third {alive.Average(b => b.Guns[2].Any ? 100 : 0):0}% driving {match.Bots.Count(b => b.Ride is not null)} byCar {alive.Count(b => ((Garage)match.Cars!).Near(b.Position, 60) is not null || b.Ride is not null)} awake {awake} phase {gas.PhaseIndexAt(now)}");
            }
        }
        times.Sort();
        foreach (var g in stuck.GroupBy(x => x.Split(' ')[0])) output.WriteLine($"stuck {g.Key}: {g.Count()}");
        foreach (var g in stuck.GroupBy(x => x[..Math.Min(x.Length, x.IndexOf(" to "))]).OrderByDescending(g => g.Count()).Take(9)) output.WriteLine($"{g.Count()} x {g.First()}");
        output.WriteLine(string.Join("\n", curve));
        output.WriteLine($"{match.Drives} drives by {match.Bots.Count(match.Driver)} drivers");
        output.WriteLine($"seed {seed}: over after {now / 60000.0:0.0} min of {gas.FinishedAtMs / 60000.0:0.0}, winner {string.Join(",", match.Bots.Where(b => b.Body.IsAlive).Select(b => $"{b.Person.Name} {b.Person.Tier} {b.Kills} kills"))}");
        output.WriteLine($"tick ms: median {times[times.Count / 2]:0.00}, 95% {times[times.Count * 95 / 100]:0.0}, 99% {times[times.Count * 99 / 100]:0.0}, max {times[^1]:0.0}; awake at most {awakeMax}, shots {shots}, unstick {match.Unstick}, loot {loot.Taken}, tiles {Shared.Value.Map.TileCount}");
        Assert.True(match.Alive <= 3, $"{match.Alive} still alive");
        Assert.InRange(now, 6 * 60_000, end);
    }

    /// <summary>Rank is worth something: over a few matches the good ones last longer and kill more, and still not always.</summary>
    [Fact]
    public void TheBetterRanksUsuallyLastLonger()
    {
        var places = new Dictionary<bool, List<int>> { [true] = [], [false] = [] };
        var kills = new Dictionary<bool, List<int>> { [true] = [], [false] = [] };
        for (ulong seed = 101; seed <= 103; seed++)
        {
            var (match, gas, _) = Begin(149, seed);
            var died = new Dictionary<ulong, int>(); int left = 149;
            for (long now = 1000; now < gas.FinishedAtMs + 60_000 && match.Alive > 1; now += 100)
            {
                match.Tick(now, [], GasAt(gas, now));
                foreach (var bot in match.Bots) if (!bot.Body.IsAlive && died.TryAdd(bot.Id, left)) left--;
            }
            foreach (var bot in match.Bots)
                if (bot.Person.Tier is RankedTier.Bronze or >= RankedTier.Platinum)
                { bool good = bot.Person.Tier != RankedTier.Bronze; places[good].Add(died.GetValueOrDefault(bot.Id, 1)); kills[good].Add(bot.Kills); }
        }
        output.WriteLine($"platinum and up: place {places[true].Average():0}, {kills[true].Average():0.0} kills; bronze: place {places[false].Average():0}, {kills[false].Average():0.0} kills");
        Assert.True(places[true].Average() + 8 < places[false].Average() && kills[true].Average() > kills[false].Average() * 1.6);
        Assert.Contains(places[true], p => p > 120);
    }

    /// <summary>The worst case: a town full of people round the player, all in full detail.</summary>
    [Fact]
    public void ACrowdedTownStaysCheap()
    {
        var world = Shared.Value;
        var town = world.Places.Places.OrderByDescending(p => p.AnchorNeighbours).First().Anchor;
        var match = new BotRoyale(world.Map, new BotGroundLoot(world.Loot, new()), new BotRules(), 3);
        var roster = BotRoster.Draw(BotRoster.Read(File.ReadLines(Path.Combine(BotRules.Folder, BotRoster.FileName)), out _), new BotRules(), "normal", 149, 3);
        var random = new BotRandom(9);
        for (int i = 0; i < 149; i++)
        {
            float a = random.Unit() * MathF.Tau, r = i < 60 ? 40 + random.Unit() * 260 : 600 + random.Unit() * 2500;
            Vector3 at = town + new Vector3(MathF.Sin(a) * r, 0, MathF.Cos(a) * r);
            var bot = new RoyaleBot(roster[i], new PracticeTarget((ulong)i + 1, (uint)i + 1, at, new(0, 0, 0, 1), 10_000), (ulong)i + 1, (ulong)i * 31) { Landing = at };
            match.Add(bot); match.Land(bot, 1000);
        }
        var times = new List<double>();
        for (long now = 1000; now < 181_000; now += 100)
        {
            match.Tick(now, [new(9999, 9999, town, default, false, false, false)], BotGas.None);
            if (now > 3000) times.Add(match.LastTickMs);
        }
        times.Sort();
        output.WriteLine($"60 bots in town, 3 minutes: median {times[times.Count / 2]:0.0} ms, 95% {times[times.Count * 95 / 100]:0.0}, 99% {times[times.Count * 99 / 100]:0.0}, max {times[^1]:0.0}; alive {match.Alive}, unstick {match.Unstick}");
        Assert.True(times[times.Count * 95 / 100] < 40, "the listener thread has 100 ms between ticks");
    }
}
