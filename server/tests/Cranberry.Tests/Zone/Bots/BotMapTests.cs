using System.Diagnostics;
using System.Numerics;
using Cranberry.Zone.Bots;
using Cranberry.Zone.Loot;
using Cranberry.Zone.World.Doors;
using Xunit.Abstractions;

namespace Cranberry.Tests.Zone.Bots;

[Collection("bots")]
public sealed class BotMapTests(ITestOutputHelper output)
{
    private static readonly Lazy<(BotMap Map, BotStructures Built, AirdropTerrain Land)> World = new(() =>
    {
        var land = AirdropTerrain.LoadDefault();
        var built = BotStructures.Load(BotStructures.DefaultPath);
        return (new BotMap((x, z) => land.TryGetHeight(x, z, out float y) ? y : null, built, BotLand.Build(land).Height, Cranberry.Zone.World.Doors.Z2Doors.LoadDefault()), built, land);
    });

    [Fact]
    public void TilesAreForgottenWhileTheWorkerBuildsMore()
    {
        var map = new BotMap((_, _) => 0f, World.Value.Built);
        int most = 0;
        for (int n = 0; n < 1500; n++)
        {
            map.Warm(new(-3500 + n * 4.6f, 0, 100 + n % 7 * 300), 48);
            map.Floor(3500 - n * 4.6f, -900 + n % 5 * 210, 1);       // built in haste, on this thread
            most = Math.Max(most, map.TileCount);
        }
        Assert.InRange(most, 1000, 1700);
    }

    [Fact]
    public void EveryDoorwayCanBeWalkedThroughAndItsWallCannot()
    {
        var (map, built, _) = World.Value;
        var doors = Z2Doors.LoadDefault();
        int seen = 0, through = 0, walled = 0, routes = 0;
        for (int i = 0; i < doors.Count && seen < 400; i += 9)
        {
            var door = doors[i];
            if (MathF.Abs(door.X) > 4000 || MathF.Abs(door.Z) > 4000) continue;
            seen++;
            // The leaf hangs at one jamb; try the opening on either side and both ways through.
            Vector3 along = new(MathF.Cos(door.Yaw), 0, -MathF.Sin(door.Yaw)), across = new(MathF.Sin(door.Yaw), 0, MathF.Cos(door.Yaw));
            bool open = false;
            foreach (float side in new[] { -0.6f, 0f, 0.6f })
            {
                Vector3 mid = door.Position + along * side;
                if (map.Floor(mid.X + across.X, mid.Z + across.Z, mid.Y) is not float a || map.Floor(mid.X - across.X, mid.Z - across.Z, mid.Y) is not float b) continue;
                Vector3 from = new(mid.X + across.X, a, mid.Z + across.Z), to = new(mid.X - across.X, b, mid.Z - across.Z);
                if (!built.Blocks(from + Vector3.UnitY, to + Vector3.UnitY)) open = true;
                if (map.Path(from, to, 1500) is { } path && Vector3.Distance(path[^1], to) < 1.2f) { routes++; break; }
            }
            if (open) through++;
            if (built.Blocks(door.Position + along * 3 + across * 2 + Vector3.UnitY, door.Position + along * 3 - across * 2 + Vector3.UnitY)
                || built.Blocks(door.Position - along * 3 + across * 2 + Vector3.UnitY, door.Position - along * 3 - across * 2 + Vector3.UnitY)) walled++;
        }
        output.WriteLine($"doors {seen}, open {through}, walls beside {walled}, routes {routes}, tiles {map.TileCount}, placements {built.Count}");
        Assert.True(through > seen * 0.85, $"{through}/{seen} doorways are open");
        Assert.True(walled > seen * 0.8, $"{walled}/{seen} doors have a wall beside them");
        Assert.True(routes > seen * 0.8, $"{routes}/{seen} doorways can be walked");
    }

    [Fact]
    public void GroundLootIsReachableAndSightIsFast()
    {
        var (map, _, _) = World.Value;
        var loot = Z2LootSpawns.LoadDefault();
        int floors = 0, tried = 0;
        for (int i = 0; i < loot.Count; i += loot.Count / 500)
        {
            var p = loot[i].Position;
            if (MathF.Abs(p.X) > 4000 || MathF.Abs(p.Z) > 4000) continue;
            tried++;
            if (map.Floor(p.X, p.Z, p.Y) is not null) floors++;
        }
        long before = GC.GetTotalMemory(true);
        var again = BotStructures.Load(BotStructures.DefaultPath);
        output.WriteLine($"structures alone {(GC.GetTotalMemory(true) - before) / 1e6:0} MB"); GC.KeepAlive(again);
        var random = new Random(4);
        var rays = Enumerable.Range(0, 20000).Select(_ =>
        {
            var p = loot[random.Next(loot.Count)].Position + Vector3.UnitY * 1.5f;
            float a = random.NextSingle() * MathF.Tau, d = 20 + random.NextSingle() * 130;
            return (p, p + new Vector3(MathF.Sin(a) * d, 0, MathF.Cos(a) * d));
        }).ToArray();
        foreach (var (a, b) in rays.Take(500)) map.CanSee(a, b);
        var clock = Stopwatch.StartNew();
        int clear = rays.Count(r => map.CanSee(r.p, r.Item2));
        double each = clock.Elapsed.TotalMicroseconds / rays.Length;
        clock.Restart();
        int paths = 0;
        for (int i = 0; i < 100; i++)
        {
            var a = loot[random.Next(loot.Count)].Position; var near = new int[8];
            if (loot.QueryNearest(a, 30, near) > 7 && map.Path(a, loot[near[7]].Position) is not null) paths++;
        }
        output.WriteLine($"floor {floors}/{tried}; sight {each:0.0} us, clear {clear}/{rays.Length}; {paths} paths, {clock.Elapsed.TotalMilliseconds / 100:0.00} ms each with cold tiles; {GC.GetTotalMemory(true) / 1e6:0} MB");
        Assert.True(floors > tried * 0.9, $"{floors}/{tried}");
        Assert.True(each < 60, $"{each} us per sight line");
    }
}
