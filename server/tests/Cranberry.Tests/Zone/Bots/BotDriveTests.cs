using System.Diagnostics;
using System.Numerics;
using Cranberry.Zone.Bots;
using Cranberry.Zone.Combat;
using Cranberry.Zone.Vehicles;
using Xunit.Abstractions;

namespace Cranberry.Tests.Zone.Bots;

[Collection("bots")]
public sealed class BotDriveTests(ITestOutputHelper output)
{
    private static BotMatchSimulation.World World => BotMatchSimulation.Shared.Value;

    [Fact]
    public void ParkedCarsStandOnTheGroundTheBotsKnow()
    {
        var off = new List<float>();
        foreach (ref readonly var pad in VehicleAnchorSet.LoadDefault().Anchors)
            if (World.Map.Floor(pad.Position.X, pad.Position.Z, pad.Position.Y) is float y) off.Add(pad.Position.Y - y);
        off.Sort();
        output.WriteLine($"{off.Count} pads, height over the floor {off[off.Count / 20]:0.00} {off[off.Count / 2]:0.00} {off[off.Count * 19 / 20]:0.00}");
        Assert.InRange(off[off.Count / 2], -0.3f, 0.6f);
    }

    [Fact]
    public void DriversFollowTheRoadsRoundWrecksAndArrive()
    {
        var pads = VehicleAnchorSet.LoadDefault().Anchors.ToArray().Where(p => World.Ground.ToRoad(p.Position.X, p.Position.Z) < BotGround.Verge).ToArray();
        output.WriteLine($"{pads.Length} pads near a road");
        var random = new BotRandom(3);
        int none = 0, arrived = 0, gaveUp = 0, through = 0, ticks = 0, onRoad = 0; double worst = 0, search = 0; var speeds = new List<float>(); var jumps = 0f;
        var stops = new List<string>();
        for (int n = 0; n < 60; n++)
        {
            var pad = pads[random.Range(pads.Length)];
            Vector3 wish = pad.Position + new Vector3(random.Between(-1500, 1500), 0, random.Between(-1500, 1500));
            if (World.Ground.NearestRoad(wish, 300) is not { } goal || BotGas.Flat(goal, pad.Position) < 250) { n--; continue; }
            var clock = Stopwatch.StartNew();
            var way = World.Ground.Route(pad.Position, goal, World.Map.Terrain, (a, b) => !World.Walls.Blocks(a, b, true, true));
            search += clock.Elapsed.TotalMilliseconds; worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds);
            if (way is null) none++;
            var garage = new BotMatchSimulation.Garage(1, 0);
            garage.Parked[5] = (pad.Position, pad.Yaw);
            var match = new BotRoyale(World.Map, new Nothing(), new(), 9) { Cars = garage, Ground4 = World.Ground, Walls = World.Walls, SearchInline = true };
            var bot = new RoyaleBot(new(1, "x", Cranberry.Zone.Match.RankedTier.Gold, 0.5f, BotStyle.Rusher, 0.6f, 0.5f, 0.5f, 400, 0.5f, 0.5f, 0.5f, 1, "fast"), new PracticeTarget(1, 1, pad.Position, new(0, 0, 0, 1), 10_000), 1, 4);
            match.Add(bot); match.Land(bot, 1000);
            bot.DriveTo = goal;
            Assert.True(match.Board(bot, new(5, pad.Position, pad.Yaw)));
            string why = "";
            Vector3 last = pad.Position; float total = 0; int t = 0;
            for (; bot.Ride is { } ride && t < 9000; t++)
            {
                match.Tick(1000 + t * 100, [], BotGas.None);
                if (ride.Speed < 0.5f && ride.Route is { } r) why = $"   at {ride.At}/{r.Count} next {r[ride.At]:0.0} here {ride.Position:0.0} yaw {ride.Yaw:0.0} aside {ride.Aside:0.0} blocked {ride.BlockedSince} " + string.Join(" ", new[] { -3f, -2, -1, 0, 1, 2, 3 }.Select(a => Clear(ride, a)));
                float step = BotGas.Flat(ride.Position, last); total += step;
                jumps = MathF.Max(jumps, MathF.Abs(ride.Position.Y - last.Y));
                if (!World.Map.CanSee(last + Vector3.UnitY, ride.Position + Vector3.UnitY)) through++;
                ticks++; if (World.Ground.Road(ride.Position.X, ride.Position.Z)) onRoad++;
                last = ride.Position;
            }
            goal = bot.DriveTo;
            if (BotGas.Flat(last, goal) < 25) { arrived++; speeds.Add(total / t * 10); }
            else { gaveUp++; stops.Add(why); stops.Add($"{last:0} of {goal:0} after {t / 10} s"); }
        }
        output.WriteLine($"no way {none}, arrived {arrived}, gave up {gaveUp}; {through} of {ticks} steps through something; {onRoad * 100 / ticks} % on the road; {speeds.Average():0.0} m/s; search {search / 60:0} ms, worst {worst:0}; biggest step up {jumps:0.00}");
        foreach (var s in stops) output.WriteLine(s);
        Assert.True(arrived > 2 * gaveUp + 4, "most arrive; the others walk on");
        Assert.True(through < ticks / 200);
    }

    private static string Clear(BotRide ride, float a)
    {
        for (float d = 1; d < 12; d++)
        {
            Vector3 way = new(MathF.Sin(ride.Yaw + a), 0, MathF.Cos(ride.Yaw + a)), from = ride.Position + new Vector3(0, 0.9f, 0);
            if (World.Walls.Blocks(from, from + way * d, true)) return $"w{d}";
            if (!World.Map.CanSee(from, from + way * d)) return $"t{d}";
        }
        return "-";
    }

    private sealed class Nothing : IBotLoot
    {
        public void Near(Vector3 at, float radius, List<BotLoot> into) { }
        public IReadOnlyList<(uint Item, uint Count)> Take(in BotLoot loot, Func<uint, bool>? wants = null) => [];
    }
}
