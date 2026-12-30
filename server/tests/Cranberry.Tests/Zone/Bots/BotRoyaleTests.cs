using System.Diagnostics;
using System.Numerics;
using Cranberry.Zone.Bots;
using Cranberry.Zone.Combat;
using Cranberry.Zone.Loot;
using Cranberry.Zone.Match;
using Xunit.Abstractions;

namespace Cranberry.Tests.Zone.Bots;

[Collection("bots")]
public sealed class BotRoyaleTests(ITestOutputHelper output)
{
    /// <summary>A flat field with optional walls.</summary>
    internal sealed class Field(params (float X, float Z0, float Z1)[] walls) : IBotMap
    {
        public float? Terrain(float x, float z) => 0;
        public float? Floor(float x, float z, float y) => 0;
        private bool Hit(Vector3 a, Vector3 b)
        {
            foreach (var (x, z0, z1) in walls)
            {
                if ((a.X - x) * (b.X - x) > 0 || a.X == b.X) continue;
                float z = a.Z + (b.Z - a.Z) * (x - a.X) / (b.X - a.X);
                if (z >= z0 && z <= z1) return true;
            }
            return false;
        }
        public bool CanSee(Vector3 from, Vector3 to) => !Hit(from, to);
        public bool CanWalk(Vector3 from, Vector3 to, out Vector3 reached) { bool ok = !Hit(from, to); reached = ok ? to with { Y = 0 } : from; return ok; }
        public List<Vector3>? Path(Vector3 from, Vector3 to, int budget = 6000) => [to];
    }

    internal sealed class Floor : IBotLoot
    {
        public readonly Dictionary<object, BotLoot> Items = [];
        public void Put(uint item, uint count, Vector3 at) { object key = new(); Items[key] = new(key, item, count, at); }
        public void Near(Vector3 at, float radius, List<BotLoot> into) => into.AddRange(Items.Values.Where(i => Vector3.Distance(i.At, at) < radius));
        public IReadOnlyList<(uint, uint)> Take(in BotLoot loot, Func<uint, bool>? wants = null) => Items.Remove(loot.Key) ? [(loot.Item, loot.Count)] : [];
    }

    internal static BotPerson Man(int id, float skill, BotStyle style = BotStyle.Steady, float bold = 0.7f, RankedTier tier = RankedTier.Gold) =>
        new(id, "Bot" + id, tier, skill, style, bold, 0.5f, 0.5f, (int)(1150 - skill * 740), 0.3f + skill * 0.6f, skill, skill, id * 37, "runner");

    internal static RoyaleBot Make(ulong id, Vector3 at, float skill, ulong team = 0, bool armed = true, BotStyle style = BotStyle.Steady, float bold = 0.7f)
    {
        var bot = new RoyaleBot(Man((int)id, skill, style, bold), new PracticeTarget(id, (uint)id, at, new(0, 0, 0, 1), 10_000), team == 0 ? id : team, id * 977) { Landing = at };
        return bot;
    }

    private static void Arm(BotRoyale match, RoyaleBot bot, uint gun = 2425)
    {
        match.Stow(bot, gun, 1); match.Stow(bot, BotArm.Of(gun).Ammo, 120);
    }

    /// <summary>One bot against a player who stands, or steps from side to side.</summary>
    private static (int Shots, int Hits, long First) Duel(float skill, float distance, bool dodge, uint seed, int seconds = 12)
    {
        var match = new BotRoyale(new Field(), new Floor(), new(), seed);
        var bot = Make(seed, new(0, 0, 0), skill);
        match.Add(bot); match.Land(bot, 1000); Arm(match, bot);
        int shots = 0, hits = 0; long first = 0;
        Vector3 at = new(0, 0, distance);
        float side = 1;
        for (long now = 1000; now < 1000 + seconds * 1000; now += 100)
        {
            Vector3 v = default;
            if (dodge) { if (now % 700 == 0) side = -side; v = new(side * 4.3f, 0, 0); at += v * 0.1f; }
            foreach (var e in match.Tick(now, [new(9, 99, at, v, false, false, true)], BotGas.None))
            {
                if (e.Kind == BotEventKind.Shot) { shots++; if (first == 0) first = now; }
                if (e.Kind == BotEventKind.HitHuman) hits++;
            }
        }
        return (shots, hits, first);
    }

    [Fact]
    public void AGrenadeIsTakenOutThrownOnceAndTheGunComesBack()
    {
        var match = new BotRoyale(new Field(), new Floor(), new(), 5);
        var bot = Make(1, default, 0.6f);
        match.Add(bot); match.Land(bot, 1000); Arm(match, bot); match.Stow(bot, 65, 3);
        match.Tick(1000, [], BotGas.None);
        uint gun = bot.Held;
        bot.LastSeen = new(0, 0, 20);
        typeof(BotRoyale).GetMethod("Throw", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(match, [bot]);
        Assert.Equal(65u, bot.Shown); Assert.Equal(gun, bot.Held);
        var seen = new List<(long At, BotEventKind Kind, uint Item, int Step)>();
        for (long now = 1050; now < 8000; now += 50)
            foreach (var e in match.Tick(now, [], BotGas.None, [new(5, 0, 5)]))
                if (e.Kind is BotEventKind.Throw or BotEventKind.Explode || e.Kind == BotEventKind.Swap && !bot.Throwing) seen.Add((now, e.Kind, e.Item, e.Head));
        output.WriteLine(string.Join("; ", seen));
        Assert.Equal([0, 1], seen.Where(e => e.Kind == BotEventKind.Throw).Select(e => e.Step));
        long back = seen.First(e => e.Kind == BotEventKind.Throw).At, gone = seen.Last(e => e.Kind == BotEventKind.Throw).At;
        Assert.InRange(gone - back, 700, 900);
        Assert.Equal(gun, seen.First(e => e.Kind == BotEventKind.Swap).Item);
        Assert.Single(seen, e => e.Kind == BotEventKind.Explode);
        Assert.Equal(2, bot.Frags);
        Assert.Equal(gun, bot.Shown);
    }

    [Fact]
    public void AimFollowsSkillAndASideStepHelps()
    {
        float Rate(float skill, float distance, bool dodge)
        {
            int shots = 0, hits = 0;
            for (uint s = 1; s <= 200; s++) { var r = Duel(skill, distance, dodge, s * 7); shots += r.Shots; hits += r.Hits; }
            Assert.True(shots > 60, $"{shots} shots at skill {skill}");
            return hits / (float)shots;
        }
        float novice = Rate(0.12f, 35, false), gold = Rate(0.45f, 35, false), royal = Rate(0.95f, 35, false);
        float noviceDodge = Rate(0.12f, 35, true), goldDodge = Rate(0.45f, 35, true), royalDodge = Rate(0.95f, 35, true);
        output.WriteLine($"35 m still: {novice:P0} {gold:P0} {royal:P0}; side-stepping: {noviceDodge:P0} {goldDodge:P0} {royalDodge:P0}; far 90 m gold {Rate(0.45f, 90, false):P0}");
        Assert.True(novice < gold && gold < royal);
        Assert.True(noviceDodge < novice * 0.7f && goldDodge < gold * 0.75f && royalDodge < royal);
        Assert.InRange(gold, 0.1f, 0.6f);
        Assert.True(royalDodge < 0.75f);
    }

    /// <summary>The share of hits in the head grows with skill step by step, without a rank from which on it is all heads.</summary>
    [Fact]
    public void BetterPeopleGoForTheHeadMoreOften()
    {
        float Share(float skill)
        {
            int hits = 0, heads = 0;
            for (uint seed = 1; seed <= 250; seed++)
            {
                var match = new BotRoyale(new Field(), new Floor(), new(), seed * 13);
                var bot = Make(seed, default, skill, style: (BotStyle)(seed % 12));
                match.Add(bot); match.Land(bot, 1000); Arm(match, bot);
                for (long now = 1000; now < 13_000; now += 100)
                    foreach (var e in match.Tick(now, [new(9999, 9999, new(MathF.Sin(now / 500f) * 2, 0, 15), default, false, false, true)], BotGas.None))
                        if (e.Kind == BotEventKind.HitHuman) { hits++; if (e.Head > 0) heads++; }
            }
            return heads / (float)hits;
        }
        float[] share = [Share(0.1f), Share(0.35f), Share(0.6f), Share(0.95f)];
        output.WriteLine(string.Join(" ", share.Select(s => $"{s:P0}")));
        Assert.True(share[0] < share[2] && share[1] < share[3] && share[2] < share[3] + 0.03f);
        Assert.InRange(share[1], 0.03f, 0.18f);
        Assert.True(share[2] < share[1] * 4);
    }

    [Fact]
    public void FiveBotsNeverFireTogetherAndOnlyTwoAtOnce()
    {
        var match = new BotRoyale(new Field(), new Floor(), new(), 5);
        for (ulong i = 1; i <= 5; i++)
        { var bot = Make(i, new(i * 6 - 18f, 0, 0), 0.45f, team: 7); match.Add(bot); match.Land(bot, 1000); Arm(match, bot); }
        var firsts = new Dictionary<ulong, long>(); var looks = new Dictionary<ulong, float>();
        var recent = new List<(long At, ulong Bot)>();
        for (long now = 1000; now < 40_000; now += 100)
        {
            foreach (var e in match.Tick(now, [new(9, 99, new(0, 0, 40), default, false, false, true)], BotGas.None))
                if (e.Kind == BotEventKind.Shot) { firsts.TryAdd(e.Bot.Id, now); recent.Add((now, e.Bot.Id)); }
            recent.RemoveAll(r => r.At < now - 1000);
            foreach (var bot in match.Bots)
            {
                if (looks.TryGetValue(bot.Id, out float was)) Assert.InRange(MathF.Abs(MathF.IEEERemainder(bot.Look - was, MathF.Tau)), 0, 0.5f);
                looks[bot.Id] = bot.Look;
            }
            Assert.True(recent.Select(r => r.Bot).Distinct().Count() <= 3, "more than two (and one hand-over) within a second");
        }
        output.WriteLine("first shots: " + string.Join(" ", firsts.OrderBy(f => f.Value).Select(f => f.Value - 1000)));
        Assert.True(firsts.Count >= 2);
        Assert.True(firsts.Values.Min() >= 1000 + 500, "nobody shoots before he had time to see and react");
        Assert.Equal(firsts.Count, firsts.Values.Distinct().Count());
    }

    /// <summary>Shots come standing or at the walk behind the sights; the trigger goes down before them and up after them.</summary>
    [Theory]
    [InlineData(2425u)]
    [InlineData(2229u)]
    public void NobodyShootsOnTheRunAndEveryTriggerIsLetGo(uint gun)
    {
        int shots = 0, pulls = 0, moved = 0, most = 0;
        for (uint seed = 1; seed <= 60; seed++)
        {
            var match = new BotRoyale(new Field(), new Floor(), new(), seed);
            var bot = Make(seed, default, (seed % 10) / 10f, style: (BotStyle)(seed % 4));
            match.Add(bot); match.Land(bot, 1000); Arm(match, bot, gun);
            bool down = false; int inPull = 0;
            for (long now = 1000; now < 21_000; now += 100)
            {
                foreach (var e in match.Tick(now, [new(9999, 99, new(MathF.Sin(now / 900f) * 6, 0, 28), default, false, false, true)], BotGas.None))
                {
                    if (e.Kind == BotEventKind.Trigger) { Assert.False(down); down = true; pulls++; inPull = 0; }
                    if (e.Kind == BotEventKind.Release) { Assert.True(down); down = false; }
                    if (e.Kind != BotEventKind.Shot) continue;
                    Assert.True(down, "a shot without the trigger");
                    Assert.True(bot.Speed <= 2.6f && !bot.Airborne && !bot.Sprinting, $"a shot at {bot.Speed:0.0} m/s");
                    shots++; most = Math.Max(most, ++inPull); if (bot.Speed > 0.3f) moved++;
                }
            }
        }
        output.WriteLine($"{gun}: {shots} shots, {pulls} pulls, up to {most} in one, {moved} at the aimed walk");
        Assert.True(shots > 300 && moved > 10);
        Assert.True(gun == BotArm.Ak47 || most == 1);
    }

    /// <summary>The AK is tapped like the AR; close by some hold it down and mostly miss.</summary>
    [Fact]
    public void TheAkIsTappedAndSeldomSprayed()
    {
        foreach (float far in new[] { 9f, 20f, 60f })
        {
            int taps = 0, sprays = 0, tapShots = 0, tapHits = 0, sprayShots = 0, sprayHits = 0;
            for (uint seed = 1; seed <= 120; seed++)
            {
                var match = new BotRoyale(new Field(), new Floor(), new(), seed);
                var bot = Make(seed, default, (seed % 10) / 10f, style: (BotStyle)(seed % 4));
                match.Add(bot); match.Land(bot, 1000); Arm(match, bot, BotArm.Ak47); bot.Guns[1] = default;
                int pull = 0, hits = 0;
                for (long now = 1000; now < 21_000; now += 100)
                    foreach (var e in match.Tick(now, [new(9999, 99, bot.Position + new Vector3(0, 0, far), default, false, false, true)], BotGas.None))
                    {
                        if (e.Kind == BotEventKind.Trigger) pull = hits = 0;
                        if (e.Kind == BotEventKind.Shot) { pull++; if (e.Head + e.Body > 0) hits++; }
                        if (e.Kind != BotEventKind.Release || pull == 0) continue;
                        if (pull == 1) { taps++; tapShots++; tapHits += hits; } else { sprays++; sprayShots += pull; sprayHits += hits; }
                        pull = 0;
                    }
            }
            output.WriteLine($"{far} m: {taps} taps hit {tapHits * 100 / Math.Max(1, tapShots)} %, {sprays} sprays of {sprayShots / (float)Math.Max(1, sprays):0.0} hit {sprayHits * 100 / Math.Max(1, sprayShots)} %");
            Assert.True(taps > 200);
            if (far > 25) Assert.Equal(0, sprays);
            else { Assert.InRange(sprays, 20, taps / 4); Assert.True(sprayHits * tapShots < tapHits * sprayShots * 0.8f); }
        }
    }

    /// <summary>Hit in the back on his way somewhere, he does something about it, and not everybody the same.</summary>
    [Fact]
    public void AHitChangesWhatHeDoes()
    {
        int kept = 0; var did = new Dictionary<string, int>();
        for (uint seed = 1; seed <= 200; seed++)
        {
            var match = new BotRoyale(new Field(), new Floor(), new(), seed);
            var bot = Make(seed, default, (seed % 10) / 10f, bold: (seed % 7) / 7f);
            match.Add(bot); match.Land(bot, 1000); Arm(match, bot);
            BotHuman[] far = [new(9999, 99, new(0, 0, -120), default, false, false, true)];
            long now = 1000;
            for (; now < 5000; now += 100) match.Tick(now, far, BotGas.None);
            float way = bot.Heading; Vector3 behind = bot.Position - new Vector3(MathF.Sin(way), 0, MathF.Cos(way)) * 60;
            Vector3 straight = bot.Position + new Vector3(MathF.Sin(way), 0, MathF.Cos(way)) * 100;
            bot.Body.Damage(2500, now); match.Hurt(bot, 9999, behind, now);
            var acts = new HashSet<BotAct>(); float swerve = 0;
            for (long end = now + 2500; now < end; now += 100)
            {
                match.Tick(now, [new(9999, 99, behind, default, false, false, true)], BotGas.None);
                acts.Add(bot.Act);
                if (bot.Speed > 1) swerve = MathF.Max(swerve, MathF.Abs(MathF.IEEERemainder(bot.Heading - MathF.Atan2(straight.X - bot.Position.X, straight.Z - bot.Position.Z), MathF.Tau)));
            }
            bool turned = MathF.Abs(MathF.IEEERemainder(bot.Look - way, MathF.Tau)) > 1.6f;
            if (swerve < 0.5f && !turned) kept++;
            string what = acts.Contains(BotAct.Fight) ? "back" : acts.Contains(BotAct.Cover) ? "cover" : acts.Contains(BotAct.Flee) ? "flee" : "other";
            did[what] = did.GetValueOrDefault(what) + 1;
        }
        output.WriteLine($"ran on regardless {kept} of 200; " + string.Join(" ", did.Select(d => $"{d.Key} {d.Value}")));
        Assert.True(kept < 20);
        Assert.True(did.GetValueOrDefault("back") > 40 && did.Count >= 3);
    }

    [Fact]
    public void WallsStopEyesBulletsAndFeet()
    {
        var match = new BotRoyale(new Field((20, -3000, 3000)), new Floor(), new(), 5);
        var bot = Make(3, new(0, 0, 0), 0.9f, style: BotStyle.Rusher, bold: 1);
        match.Add(bot); match.Land(bot, 1000); Arm(match, bot);
        for (long now = 1000; now < 60_000; now += 100)
        {
            var events = match.Tick(now, [new(9, 99, new(30, 0, 0), new(5, 0, 0), false, false, true)], BotGas.None);
            Assert.DoesNotContain(events, e => e.Kind is BotEventKind.Shot);
            Assert.True(bot.Position.X < 20.01f, "walked through the wall");
        }
    }

    [Fact]
    public void AnUnarmedBotTakesTheGunFirstAndArmsUp()
    {
        var floor = new Floor();
        foreach (var (item, n, at) in new (uint, uint, Vector3)[] { (10, 1, new(8, 0, 3)), (1429, 30, new(9, 0, 3)), (1429, 30, new(9, 0, 4)), (1374, 1, new(-5, 0, 6)),
            (1511, 12, new(-5, 0, 7)), (2168, 1, new(3, 0, -7)), (2121, 1, new(0, 0, 9)), (2424, 1, new(4, 0, 9)), (134, 1, new(5, 0, 5)),
            (2215, 1, new(-3, 0, -3)), (2206, 1, new(-6, 0, -3)), (2207, 1, new(-7, 0, -3)), (2169, 1, new(2, 0, -9)), (2170, 1, new(1, 0, -9)), (2171, 1, new(1, 0, -8)), (2172, 1, new(0, 0, -8)) })
            floor.Put(item, n, at);
        var match = new BotRoyale(new Field(), floor, new(), 5);
        var bot = Make(6, default, 0.6f);
        match.Add(bot); match.Land(bot, 1000);
        uint first = 0;
        for (long now = 1000; now < 120_000; now += 100)
        {
            match.Tick(now, [new(9, 99, new(0, 0, 390), default, false, false, false)], BotGas.None);
            if (first == 0 && bot.Held != 0) first = bot.Held;
        }
        output.WriteLine($"guns {string.Join(",", bot.Guns.Select(g => $"{g.Item}:{g.Magazine}+{g.Reserve}"))}, helmet {bot.HasHelmet}+{bot.Helmets}, armour {bot.Body.BodyArmourItemId}, pack {bot.Backpack}, shoes {bot.Shoes}, tape {bot.Tape} cloth {bot.Composite} scrap {bot.Scrap}, left {floor.Items.Count}");
        Assert.Equal(BotArm.Ar15, first);
        Assert.True(bot.Guns[0].Any && bot.Guns[1].Any && bot.HasHelmet && bot.Backpack != 0 && bot.Shoes == 2215);
        Assert.Equal(2204u, bot.Body.BodyArmourItemId);      // made from the spare shoes and helmets
    }

    [Fact]
    public void TheSniperIsAnIndependentRoll()
    {
        int with = 0, streak = 0, longest = 0;
        for (ulong seed = 1; seed <= 4000; seed++)
        {
            var match = new BotRoyale(new Field(), new Floor(), new(), seed);
            for (ulong i = 1; i <= 3; i++) match.Add(Make(i, default, 0.5f));
            match.RollSniper();
            if (match.Sniper != 0) { with++; streak = 0; } else longest = Math.Max(longest, ++streak);
        }
        Assert.InRange(with / 4000f, 0.26f, 0.31f);
        Assert.True(longest > 8, "long dry spells happen, nothing is guaranteed");
    }

    [Fact]
    public void RosterHasSixHundredPeopleAndTheAskedRanks()
    {
        var roster = BotRoster.Read(File.ReadLines(Path.Combine(BotRules.Folder, BotRoster.FileName)), out int skipped);
        Assert.Equal((600, 0), (roster.Count, skipped));
        var rules = BotRules.Load(Path.Combine(BotRules.Folder, "bots.json"), out var problem);
        Assert.Null(problem);
        var field = BotRoster.Draw(roster, rules, "normal", 149, 7);
        Assert.Equal(149, field.Select(f => f.Name).Distinct().Count());
        Assert.Equal(new[] { 27, 36, 45, 25, 13, 3 }, new[] { RankedTier.Bronze, RankedTier.Silver, RankedTier.Gold, RankedTier.Platinum, RankedTier.Diamond, RankedTier.Royalty }
            .Select(t => field.Count(f => f.Tier == t)));
        Assert.Equal(149, BotRoster.Draw(roster, rules, "novice", 149, 8).Count);
        Assert.Equal(1, BotRoster.Read(["head", "1,A,Gold,50,Steady,1,2,3,900,5,6,7,8,any", "2,B,Wood,50,Steady,1,2,3,900,5,6,7,8,any"], out int bad).Count);
        Assert.Equal(1, bad);
    }
}
