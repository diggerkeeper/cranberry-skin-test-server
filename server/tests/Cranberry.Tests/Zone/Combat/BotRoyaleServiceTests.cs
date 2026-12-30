using System.Collections;
using System.Numerics;
using System.Reflection;
using Cranberry.Transport;
using Cranberry.Zone;
using Cranberry.Zone.Bots;
using Cranberry.Zone.Combat;
using Cranberry.Zone.DevConsole;
using Cranberry.Zone.Loot;
using Cranberry.Zone.Match;
using Cranberry.Zone.Vehicles;

namespace Cranberry.Tests.Zone.Combat;

public sealed partial class LivePlayerCombatTests
{
    private static object RoyaleFor(Fixture f, ulong match = 1) =>
        ((IDictionary)typeof(ZoneService).GetField("_royales", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Service)!)[match]!;
    private static bool HasRoyale(Fixture f) =>
        ((IDictionary)typeof(ZoneService).GetField("_royales", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Service)!).Count > 0;

    private static object SharedMatch(Fixture f) =>
        ((IDictionary)typeof(ZoneService).GetField("_sharedLootMatches", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Service)!)[1ul]!;

    private static void Phase(SoeConnection c, string step)
    {
        var property = c.Tag!.GetType().GetProperty("Match")!;
        property.SetValue(c.Tag, Enum.Parse(property.PropertyType, step));
    }

    private static Fixture WithBots()
    {
        Assert.True(ZoneService.WarmBots().Wait(60_000));
        var f = new Fixture(new ZoneOptions { RoyaleBots = "normal" });
        f.Service.Post = _ => { };      // the test turns the crank itself
        return f;
    }

    private static void Step(Fixture f, object world, int ticks, int ms = 100)
    {
        for (int i = 0; i < ticks; i++) { f.Service.BotClockSkewMs += ms; Call(f.Service, "PumpRoyale", world); }
    }

    private static object OpenLobby(Fixture f, params SoeConnection[] players)
    {
        foreach (var c in players) { Phase(c, "Lobby"); f.Move(c, new(-233.83f, 506.36f, -4892.03f)); }
        Call(f.Service, "OpenRoyale", players[0], players[0].Tag);
        return RoyaleFor(f);
    }

    private static BotRoyale Drop(Fixture f, object world, params SoeConnection[] players)
    {
        Call(f.Service, "PreparePopulationPlan", players[0].Tag);
        Call(f.Service, "DropRoyale", players[0].Tag, 100f, new Vector3(0, 0, 0));
        foreach (var c in players) Phase(c, "InMatch");
        return Get<BotRoyale>(world, "Sim");
    }

    /// <summary>On the square people stand and walk on their feet, all over it, and nobody marches on the spot.</summary>
    [Fact]
    public void TheLobbyIsAliveAndNobodyMarchesOnTheSpot()
    {
        using var f = WithBots();
        var a = f.Add(1, default);
        var world = OpenLobby(f, a);
        var sim = Get<BotRoyale>(world, "Sim");
        var points = LobbySpawnPlanner.Points.ToArray();
        var start = sim.Bots.ToDictionary(b => b.Id, b => b.Position);
        var walked = sim.Bots.ToDictionary(b => b.Id, _ => 0f);
        var last = new Dictionary<ulong, Vector3>(start);
        int stuck = 0, moving = 0, beside = sim.Bots.Count(b => points.All(p => Vector2.Distance(new(p.X, p.Z), new(b.Position.X, b.Position.Z)) > 0.05f));
        for (int i = 0; i < 600; i++)
        {
            Step(f, world, 1);
            foreach (var b in sim.Bots)
            {
                Assert.True(!b.Airborne || b.JumpMs > 0, "in the air");
                float step = Vector2.Distance(new(b.Position.X, b.Position.Z), new(last[b.Id].X, last[b.Id].Z));
                Assert.True(step < 0.7f, $"a jump of {step:0.00} m");
                walked[b.Id] += step; last[b.Id] = b.Position;
                if (b.Speed > 0.5f) { moving++; if (step < 0.02f) stuck++; }
                Assert.True(points.Min(p => Vector2.Distance(new(p.X, p.Z), new(b.Position.X, b.Position.Z))) < 3.6f, "off the square");
            }
        }
        string seen = ($"{beside} of {sim.Bots.Count} start beside the points; on the move {moving / (sim.Bots.Count * 6)} % of the time, on the spot {stuck}; walked {walked.Values.Min():0} to {walked.Values.Max():0} m, median {walked.Values.Order().ElementAt(70):0}");
        Assert.True(beside > 100 && stuck < moving / 100, seen);
        Assert.InRange(moving / (sim.Bots.Count * 6), 25, 85);
        Assert.True(walked.Values.Count(w => w > 10) > 125, seen);
        Assert.All(sim.Bots, b => Assert.DoesNotContain(b.Body.Dressed ?? [], d => d.ModelName.Contains("Ghillie", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Nine minutes of a real match through the server itself, with a player who walks to where people are, then drives,
    /// then flies: no error, nobody near him left out, and a load a home connection does not notice.
    /// </summary>
    [Theory]
    [InlineData(MatchMode.Solo)]
    [InlineData(MatchMode.Fives)]
    public void AMatchRunsThroughTheServerWithoutErrorsOrFloods(MatchMode mode)
    {
        using var f = WithBots();
        var a = f.Add(1, default, mode: mode);
        var world = OpenLobby(f, a);
        Step(f, world, 50);
        Call(f.Service, "PreparePopulationPlan", a.Tag);
        Call(f.Service, "DropRoyale", a.Tag, 850f, new Vector3(0, 0, 0));
        Phase(a, "InMatch");
        var sim = Get<BotRoyale>(world, "Sim");
        Get<ConsoleSession>(a.Tag!, "DevConsole").Invulnerable = true;
        Vector3 at = sim.Bots[0].Landing;
        // The match clock runs here far ahead of the real one; the worker gets the seconds it has in the air.
        Thread.Sleep(6000);
        var targets = Get<SessionCombat>(a.Tag!, "Combat").Targets;
        var ticks = new List<double>(); var report = new List<string>(); var kinds = new Dictionary<string, (int N, long Bytes)>();
        long worst = 0; int unseen = 0; var watch = new System.Diagnostics.Stopwatch();
        for (int second = 0; second < 540; second++)
        {
            float pace = second < 300 ? 6 : second < 420 ? 25 : 90;
            f.Recorder.Sent.Clear(); f.Recorder.Routed.Clear();
            for (int n = 0; n < 10; n++)
            {
                var near = sim.Bots.Where(b => b.Body.IsAlive).MinBy(b => Vector3.Distance(b.Position, at) is var d && d < 15 ? 9999 : d);
                Vector3 to = pace < 80 && near is not null ? near.Position : at + new Vector3(MathF.Sin(second / 25f), 0, MathF.Cos(second / 25f)) * 100;
                Vector3 way = to - at with { Y = to.Y };
                if (way.Length() > 1) at += Vector3.Normalize(way) * pace * 0.1f;
                at.Y = to.Y + (pace > 80 ? 60 : 0);
                f.Move(a, at);
                watch.Restart(); Step(f, world, 1); if (n == 5 && pace < 80) Thread.Sleep(8); ticks.Add(watch.Elapsed.TotalMilliseconds);
                if (watch.ElapsedMilliseconds > 25) report.Add($"slow {second}.{n}s {watch.ElapsedMilliseconds} ms, simulation {sim.LastTickMs:0}, awake {sim.Bots.Count(b => b.Awake && b.Body.IsAlive)}, gc {GC.CollectionCount(2)}");
            }
            long bytes = f.Recorder.Sent.Sum(p => (long)p.Length);
            worst = Math.Max(worst, second > 5 ? bytes : 0);
            foreach (var p in f.Recorder.Sent)
            {
                string k = Convert.ToHexString(p.AsSpan(0, Math.Min(2, p.Length)));
                var old = kinds.GetValueOrDefault(k); kinds[k] = (old.N + 1, old.Bytes + p.Length);
            }
            if (second > 30 && pace < 80) unseen += sim.Bots.Count(b => b.Body.IsAlive && Vector3.Distance(b.Position, at) < 60 && targets.Find(b.Id) is null);
            if (second % 60 == 59) report.Add($"{second + 1}s alive {sim.Alive} awake {sim.Bots.Count(b => b.Awake && b.Body.IsAlive)} shown {targets.Count} {bytes / 1024.0:0} KB/s {f.Recorder.Sent.Count} packets");
        }
        var warned = ((System.Collections.IEnumerable)typeof(ZoneService).GetField("_royaleWarned", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Service)!).Cast<string>().ToArray();
        ticks.Sort();
        string all = string.Join("\n", report) + $"\nworst second {worst / 1024} KB, unseen within 60 m {unseen}, tick median {ticks[ticks.Count / 2]:0.0} 99% {ticks[ticks.Count * 99 / 100]:0.0} max {ticks[^1]:0} ms\n"
            + string.Join(" ", kinds.OrderByDescending(k => k.Value.Bytes).Take(10).Select(k => $"{k.Key}:{k.Value.N}x{k.Value.Bytes / k.Value.N}")) + "\n" + string.Join("\n", warned);
        Assert.True(warned.Length == 0, all);
        Assert.True(unseen < 60 && worst < 1_500_000, all);
    }

    /// <summary>Doors and loot wait for whoever races or flies past, and for nobody else.</summary>
    [Fact]
    public void OnlySomebodyFastIsRacing()
    {
        using var f = new Fixture(new ZoneOptions());
        var a = f.Add(1, default); Phase(a, "InMatch");
        long now = 1_000_000; float x = 0;
        bool Step(float metresPerSecond, int ms = 500) { now += ms; x += metresPerSecond * ms / 1000f; f.Move(a, new(x, 30, 0)); return (bool)Call(f.Service, "Racing", a.Tag, now)!; }
        Step(0);
        for (int i = 0; i < 4; i++) Assert.False(Step(6));
        for (int i = 0; i < 4; i++) Assert.False(Step(30));      // an ordinary car
        for (int i = 0; i < 4; i++) Assert.True(Step(90));
        Assert.False(Step(10));                                   // slowed down: the world is filled again
        Assert.False(Step(8000));                                 // a teleport
        Assert.False(Step(100, 6000));                            // a pause
    }

    [Fact]
    public void TheyDiveLikePlayersAndLandWithThem()
    {
        using var f = WithBots();
        var a = f.Add(1, default);
        var world = OpenLobby(f, a);
        Call(f.Service, "PreparePopulationPlan", a.Tag);
        Call(f.Service, "DropRoyale", a.Tag, 850f, new Vector3(0, 0, 0));
        Phase(a, "Dropping");
        var sim = Get<BotRoyale>(world, "Sim");
        Step(f, world, 80);                         // a slow loading screen: nobody has jumped yet
        Assert.All(sim.Bots, b => Assert.True(b.Position.Y > b.Landing.Y + 845));
        Phase(a, "InMatch");
        Step(f, world, 100);
        Assert.All(sim.Bots, b => Assert.True(b.Falling && b.Rise < -30 && b.Pitch < -0.7f, $"{b.Rise} {b.Pitch} {b.Speed}"));
        Step(f, world, 108);
        int down = sim.Bots.Count(b => !b.Falling);
        Step(f, world, 45);
        Assert.InRange(down, 10, sim.Bots.Count - 10);
        Assert.All(sim.Bots, b => Assert.False(b.Falling));
        Assert.All(sim.Bots, b => Assert.Equal(0, b.Pitch, 1));
    }

    [Fact]
    public void ALobbyFullOfBotsDropsLootsFightsAndIsWatched()
    {
        using var f = WithBots();
        var a = f.Add(1, default);
        var world = OpenLobby(f, a);
        var sim = Get<BotRoyale>(world, "Sim");
        Assert.Equal(150 - 8 - 1, sim.Bots.Count);
        Assert.Equal(142, (int)Call(f.Service, "AliveCount", a.Tag)!);
        f.Recorder.Routed.Clear();
        Step(f, world, 300);
        var targets = Get<SessionCombat>(a.Tag!, "Combat").Targets;
        Assert.InRange(targets.Count, 30, 60);
        Assert.Contains(f.Recorder.Routed, p => p.Packet.Length > 3 && p.Packet[1] == 0xf7 && p.Packet[2] == 3);      // somebody waves
        Assert.Contains(f.Recorder.Routed, p => p.Packet.Length > 1 && p.Packet[1] == 0xd5);

        Drop(f, world, a);
        Assert.Equal(149, sim.Bots.Count);
        Assert.Equal(0, targets.Count);        // the lobby world is gone from this client
        f.Move(a, sim.Bots[0].Landing);
        Get<ConsoleSession>(a.Tag!, "DevConsole").Invulnerable = true;
        Step(f, world, 250);
        Assert.All(sim.Bots, b => Assert.False(b.Falling));
        Assert.True(targets.Count > 0 && targets.Count <= 60);
        Get<ConsoleSession>(a.Tag!, "DevConsole").Invulnerable = true;      // he stands in the open and would be shot
        Step(f, world, 900);
        Get<ConsoleSession>(a.Tag!, "DevConsole").Invulnerable = false;
        Assert.False(Get<bool>(a.Tag!, "DeathSent"));
        Assert.True(sim.Bots.Count(b => b.Armed) > 100, $"a minute and a half in, only {sim.Bots.Count(b => b.Armed)} armed of {sim.Alive}: " + string.Join(" | ", sim.Bots.Take(12).Select(b => $"{b.Act} {b.Position:0} {b.Landing:0} {b.Awake} {b.Goal:0}")));
        Assert.False(Get<bool>(a.Tag!, "VictorySent"));

        // Shoot one that this client sees: helmet off, second headshot kills; feed, count, bag.
        var prey = sim.Bots.First(b => b.Body.IsAlive && targets.Find(b.Id) is not null);
        f.Move(a, prey.Position + new Vector3(3, 0, 0));
        int alive = sim.Alive;
        f.Recorder.Routed.Clear();
        for (uint n = 1; n <= 3 && prey.Body.IsAlive; n++)
        {
            f.Weapon(a, ShootingPacketBuilder.Fire(0x3100000000000001, 0, 0, 0, [n]), n * 1000);
            f.Weapon(a, ShootingPacketBuilder.HitReport(n, prey.Id, "HEAD"), n * 1000);
        }
        Assert.False(prey.Body.IsAlive);
        Assert.Equal(alive - 1, sim.Alive);
        Assert.Equal(sim.Alive + 1, (int)Call(f.Service, "AliveCount", a.Tag)!);
        // His bag holds the very guns he carried, and something to patch oneself up with.
        var bags = (System.Collections.IEnumerable)Get<object>(Get<object>(SharedMatch(f), "BodyBags"), "Values");
        var bag = bags.Cast<Cranberry.Zone.Loot.BodyBag>().MinBy(b => Vector3.Distance(b.Position, prey.Position))!;
        var held = bag.Items.Values.Select(i => bag.GameplayDefinitionFor(i.ItemGuid)).ToArray();
        Assert.All(prey.Guns.Where(g => g.Any), g => Assert.Contains(g.Item, held));
        Assert.Contains(2423u, held);
        Assert.Contains(f.Recorder.Routed, p => IsRetailKillFeed(p.Packet));
        Assert.Equal(1, Get<MatchScore>(a.Tag!, "Score").Kills);
        // Now one of them shoots back.
        var hunter = sim.Bots.First(b => b.Body.IsAlive);
        uint before = f.Health(a);
        Call(f.Service, "Tell", world, SharedMatch(f), new BotEvent(BotEventKind.HitHuman, hunter, default, 1, 2425, 0, 1, 20), Environment.TickCount64);
        Assert.Equal(before - 2500, f.Health(a));
        for (int i = 0; i < 6 && f.Health(a) > 0; i++)
            Call(f.Service, "Tell", world, SharedMatch(f), new BotEvent(BotEventKind.HitHuman, hunter, default, 1, 2425, 0, 1, 20), Environment.TickCount64);
        Assert.True(Get<bool>(a.Tag!, "DeathSent"));
        var watch = (ConsoleReply)Call(f.Service, "Spectate", a, a.Tag, "next", 0ul)!;
        Assert.True(watch.Ok, string.Join(" ", watch.Lines));
        ulong followed = Get<ulong>(a.Tag!, "HostedSpectateTarget");
        Assert.NotNull(sim.Find(followed));
        Step(f, world, 20);
        Assert.True(HasRoyale(f));             // the match goes on while he watches
        Assert.NotNull(targets.Find(followed));
    }

    [Fact]
    public void TheLastPlayerStandingWinsAndEmptySquadPlacesAreFilledWithBots()
    {
        using var f = WithBots();
        var a = f.Add(1, default, mode: MatchMode.Duos);
        var world = OpenLobby(f, a);
        var sim = Drop(f, world, a);
        ulong team = (ulong)Call(f.Service, "TeamGuid", a.Tag)!;
        var mate = Assert.Single(sim.Bots, b => b.Team == team);
        Step(f, world, 250);
        Assert.False(((ConsoleReply)Call(f.Service, "Spectate", a, a.Tag, "next", 0ul)!).Ok);     // alive: no peeking
        foreach (var bot in sim.Bots.Where(b => b.Team != team).ToArray())
        {
            Assert.False(Get<bool>(a.Tag!, "VictorySent"), $"{sim.Alive} alive, teams {sim.Bots.Where(b => b.Body.IsAlive).Select(b => b.Team).Distinct().Count()}, warned {string.Join(";", (IEnumerable<string>)typeof(ZoneService).GetField("_royaleWarned", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Service)!)}");
            bot.Body.Damage(10_000, 1);
            Call(f.Service, "RoyaleBotFell", world, SharedMatch(f), bot, 1ul, 2425u, false);
        }
        Assert.True(Get<bool>(a.Tag!, "VictorySent"));
        Assert.True(mate.Body.IsAlive);
    }

    [Fact]
    public void ABotDrivesARealCarAndAMateRidesAlong()
    {
        using var f = WithBots();
        var a = f.Add(1, default, mode: MatchMode.Duos);
        var world = OpenLobby(f, a);
        var sim = Drop(f, world, a);
        Get<ConsoleSession>(a.Tag!, "DevConsole").Invulnerable = true;
        ulong team = (ulong)Call(f.Service, "TeamGuid", a.Tag)!;
        var mate = Assert.Single(sim.Bots, b => b.Team == team);
        Step(f, world, 250);
        // The mate is on the squad list with a colour of his own.
        f.Recorder.Routed.Clear();
        Step(f, world, 12);
        Assert.Contains(f.Recorder.Routed, p => p.Packet.Length > 12 && p.Packet[1] == 0x13 && p.Packet[2] == 0x24 && BitConverter.ToUInt64(p.Packet, 4) == mate.Id);

        var fleet = (VehicleFleet)Call(f.Service, "EnsureVehicleFleet", a, a.Tag, true)!;
        SharedMatch(f).GetType().GetProperty("Fleet")!.SetValue(SharedMatch(f), fleet);
        var stream = Get<MatchVehicleStream>(a.Tag!, "StreamedVehicles");
        var ground = BotGround.Load(BotGround.DefaultPath);
        var cars = fleet.Vehicles.Where(v => v.Definition.BaseId is 1 or 2 or 3 && ground.ToRoad(v.Position.X, v.Position.Z) < 30).ToArray();
        var ride = cars[0];
        // The player takes a car, and his mate gets in with him.
        Assert.Equal(VehicleActionResult.Ok, fleet.TryEnter(ride.Guid, 1, 0, Environment.TickCount64 + 5000, out _, out _));
        mate.Body.Move(ride.Position + new Vector3(2, 0, 0), 0);
        f.Move(a, ride.Position);
        typeof(BotRoyale).GetField("_humans", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(sim,
            new BotHuman[] { new(1, team, ride.Position, default, false, true, false) });
        ride.LastInteractionMs = 0;
        Assert.True((bool)typeof(BotRoyale).GetMethod("GetIn", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(sim, [mate])!);
        Assert.True(ride.SeatOf(mate.Id) > 0);
        Step(f, world, 3);
        Assert.Equal(ride.Guid, mate.Guest);
        fleet.Evict(1);
        Step(f, world, 2);
        Assert.Equal(0ul, mate.Guest);
        Assert.True(ride.IsEmpty);

        string why = "";
        MatchVehicle? car = null; RoyaleBot driver = sim.Bots.First(b => b.Body.IsAlive && b != mate);
        foreach (var one in cars)
        {
            Vector3? goal = ground.NearestRoad(one.Position + new Vector3(500, 0, 300), 300) ?? ground.NearestRoad(one.Position - new Vector3(500, 0, 300), 300);
            if (goal is null || BotGas.Flat(goal.Value, one.Position) < 250) continue;
            driver.Body.Move(one.Position + new Vector3(2, 0, 0), 0);
            driver.DriveTo = goal.Value;
            f.Move(a, one.Position + new Vector3(12, 0, 0));
            stream.NoteSpawned(one.Guid, one.Position);
            Step(f, world, 10);
            driver.Body.Move(one.Position + new Vector3(2, 0, 0), 0);
            if (!driver.Body.IsAlive || !sim.Board(driver, new(one.Guid, one.Position, one.Yaw))) continue;
            Vector3 from = one.Position;
            f.Recorder.Routed.Clear();
            for (int i = 0; i < 40 && driver.Ride is { Route: null }; i++) { Step(f, world, 1); Thread.Sleep(50); }
            Step(f, world, 110);
            if (driver.Ride is not null && Vector3.Distance(from, one.Position) > 20) { car = one; break; }
            why += $" | {driver.Body.IsAlive} {driver.Act} ride {driver.Ride is not null} {Vector3.Distance(from, one.Position):0} {one.Definition.Name}";
            driver = sim.Bots.First(b => b.Body.IsAlive && b != mate && b.Ride is null);
        }
        Assert.True(car is not null, $"{cars.Length} cars, {sim.Alive} alive {why}");
        Assert.Equal(driver.Id, car!.DriverGuid);
        Assert.Contains(f.Recorder.Routed, p => p.Packet.Length > 1 && p.Packet[1] == 0x70);                 // he is shown at the wheel
        // Shot off the seat: the car stays, empty and nobody's.
        driver.Body.Damage(20_000, 1);
        Call(f.Service, "RoyaleBotFell", world, SharedMatch(f), driver, 1ul, 2425u, false);
        Assert.True(car.IsEmpty && car.OwnerGuid == 0 && car.CoastingOwnerGuid == 0);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(20)]
    public void RealPlayersTakeThePlacesOfBots(int players)
    {
        using var f = WithBots();
        var first = f.Add(1, default);
        var world = OpenLobby(f, first);
        var sim = Get<BotRoyale>(world, "Sim");
        var all = new List<SoeConnection> { first };
        for (int i = 2; i <= players; i++) { var c = f.Add((ulong)i, default); Phase(c, "Lobby"); f.Move(c, new(-233.83f + i, 506.36f, -4892.03f)); all.Add(c); }
        Step(f, world, 60);
        Drop(f, world, [.. all]);
        Assert.Equal(150 - players, sim.Bots.Count);
        Assert.Equal(150, (int)Call(f.Service, "AliveCount", first.Tag)!);
        Step(f, world, 30);
        Assert.Equal(sim.Bots.Count, sim.Bots.Select(b => b.Id).Distinct().Count());
        // Everybody is shown bots of the one shared field.
        foreach (var c in all) Assert.All(Get<SessionCombat>(c.Tag!, "Combat").Targets.All, t => Assert.NotNull(sim.Find(t.WorldGuid)));
        Assert.Empty((IEnumerable<string>)typeof(ZoneService).GetField("_royaleWarned", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Service)!);
    }

    [Fact]
    public void WithoutTheSwitchNothingChangesAndAnEmptyMatchCloses()
    {
        using (var plain = new Fixture())
        {
            plain.Service.Post = _ => { };
            var c = plain.Add(1, default);
            Phase(c, "Lobby");
            Call(plain.Service, "OpenRoyale", c, c.Tag);
            Assert.False(HasRoyale(plain));
            Assert.Equal(1, (int)Call(plain.Service, "AliveCount", c.Tag)!);
        }
        using var f = WithBots();
        var a = f.Add(1, default);
        var world = OpenLobby(f, a);
        Drop(f, world, a);
        Step(f, world, 5);
        a.Disconnect(); f.Service.OnDisconnected(a, DisconnectCause.ServerRequested);
        Step(f, world, 2);
        Assert.False(HasRoyale(f));
    }
}
