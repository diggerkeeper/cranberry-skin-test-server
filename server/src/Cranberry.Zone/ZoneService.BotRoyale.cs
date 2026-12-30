using System.Numerics;
using Cranberry.Protocol;
using Cranberry.Transport;
using Cranberry.Zone.Bots;
using Cranberry.Zone.Combat;
using Cranberry.Zone.DevConsole;
using Cranberry.Zone.Emotes;
using Cranberry.Zone.Gas;
using Cranberry.Zone.Loot;
using Cranberry.Zone.Match;
using Cranberry.Zone.Vehicles;
using Cranberry.Zone.World;
using Cranberry.Zone.World.Doors;

namespace Cranberry.Zone;

/// <summary>
/// The bot battle royale: fills a match up to 150 with bots from the lobby to the last man. The mind is
/// in <see cref="BotRoyale"/>; this file lends it the match and shows its people to the clients.
/// Everything runs on the listener thread; only the immutable map data is loaded on another one.
/// </summary>
public sealed partial class ZoneService
{
    private sealed class Royale(ulong match, string field, BotRoyale sim)
    {
        public ulong Match { get; } = match;
        public string Field { get; } = field;
        public BotRoyale Sim { get; } = sim;
        public Dictionary<ulong, BotLook> Looks { get; } = [];
        public Dictionary<GatewaySessionState, HashSet<ulong>> Seen { get; } = [];
        public Dictionary<ulong, (Vector3 From, long Start, long Land)> Falls { get; } = [];
        public Dictionary<ulong, Stroller> Lobby { get; } = [];
        public bool Dropped { get; set; }
        public int Turn { get; set; }
        public long EmptySince { get; set; }
        public double WorstTickMs { get; set; }
        /// <summary>The whole step: thinking, showing and telling.</summary>
        public double WorstStepMs { get; set; }
        public int SlowSteps { get; set; }
        public BotTally Tally { get; } = new();
        public Dictionary<ulong, ulong> Chutes { get; } = [];
        public bool Jumped { get; set; }
        public long DropAt { get; set; }
        /// <summary>Who sits in which car on whose screen.</summary>
        public Dictionary<GatewaySessionState, Dictionary<ulong, ulong>> Riders { get; } = [];
    }

    /// <summary>What one bot does while the lobby waits.</summary>
    private sealed class Stroller { public float Face, Then, Ground, Pace; public long FaceAt, GestureAt; public uint Slot; public int Point; public long Next; public readonly Queue<(int Point, Vector3 At)> Way = new(); public bool Walks => Way.Count > 0; public uint Emote; public long EmoteEnd; public ulong Partner; }

    /// <summary>Lets a test play a match faster than the wall clock.</summary>
    internal long BotClockSkewMs { get; set; }
    private long BotNow => Environment.TickCount64 + BotClockSkewMs;

    private const int RoyaleSpawnsPerTick = 5;
    private readonly Dictionary<ulong, Royale> _royales = [];
    private readonly List<BotHuman> _royaleHumans = [];
    private readonly List<Vector3> _royaleCameras = [];
    private readonly HashSet<string> _royaleWarned = [];

    // ---- shared data -----------------------------------------------------------------------------

    private sealed record RoyaleData(BotLand Land, BotStructures Built, Z2Doors Doors, BotRules Rules, BotGround Ground, List<BotPerson> Roster);

    private static readonly Lazy<Task<RoyaleData>> RoyaleDataTask = new(() => Task.Run(() =>
    {
        var rules = BotRules.Load(Path.Combine(BotRules.Folder, "bots.json"), out _);
        var roster = BotRoster.Read(File.ReadLines(Path.Combine(BotRules.Folder, BotRoster.FileName)), out _);
        // A terrain reader of its own: the shared one keeps what the airdrops need inflated.
        var ground = Bots.BotGround.Load(Bots.BotGround.DefaultPath);
        var data = new RoyaleData(BotLand.Build(AirdropTerrain.LoadDefault(), ground), BotStructures.Load(BotStructures.DefaultPath), Z2Doors.LoadDefault(), rules, ground, roster);
        _ = Task.Run(() => Rehearse(data));       // the lobby does not wait for it
        return data;
    }));

    /// <summary>
    /// Some seconds of a match with nobody in it, in the background while the server starts. The first landing and the
    /// first fight of a match otherwise wait a tenth of a second for the code to be compiled.
    /// </summary>
    private static void Rehearse(RoyaleData data)
    {
        if (data.Roster.Count == 0) return;
        try
        {
            var layout = new BotGroundLoot(Z2LootLayout.Build(Z2LootSpawns.LoadDefault(), LootTables.LoadDefault(), 1), new SharedLootClaims());
            var sim = new BotRoyale(MapOf(data), layout, data.Rules, 1) { Ground4 = data.Ground, Walls = data.Built };
            var people = BotRoster.Draw(data.Roster, data.Rules, "normal", 24, 1);
            Vector3 town = new(232, 33.6f, -44);
            for (int i = 0; i < people.Count; i++)
            {
                Vector3 at = town + new Vector3(i % 6 * 14, 0, i / 6 * 14);
                if (data.Land.Height(at.X, at.Z) is float y) at.Y = y;
                var bot = new RoyaleBot(people[i], new PracticeTarget((ulong)i + 1, (uint)i + 1, at, new(0, 0, 0, 1), RetailBalance.FullHealthUnits), (ulong)i + 1, (ulong)i + 1) { Landing = at };
                bot.Guns[0] = new() { Item = i % 2 == 0 ? BotArm.Ar15 : BotArm.Ak47, Magazine = 30, Reserve = 60 };
                sim.Add(bot);
            }
            BotHuman[] nobody = [new(999, 999, town with { Y = town.Y + 200 }, default, false, false, false)];
            long now = 1000;
            foreach (var bot in sim.Bots) sim.Land(bot, now);
            for (; now < 21_000; now += BotRoyale.TickMs) sim.Tick(now, now < 14_000 ? nobody : [], BotGas.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }      // only a rehearsal
    }

    private static BotMap MapOf(RoyaleData data) => new((x, z) => BotGround(x, z) is not float y ? null
        : data.Ground.Water(x, z) is float level ? MathF.Max(y, level - BotLand.Draught) : y, data.Built, data.Land.Height, data.Doors);

    /// <summary>The map for the plain /bots, once it is loaded; they walked and shot through walls without it.</summary>
    private static readonly Lazy<BotMap?> SparringMap = new(() => RoyaleDataTask.Value.IsCompletedSuccessfully ? MapOf(RoyaleDataTask.Value.Result) : null);
    private static BotMap? Sparring => RoyaleDataTask.Value.IsCompletedSuccessfully ? SparringMap.Value : null;

    internal static Task WarmBots() => RoyaleDataTask.Value;

    // ---- life of a match -------------------------------------------------------------------------

    /// <summary>"" when the next match has no bots.</summary>
    private string RoyaleField => LocalPlay?.Bots ?? _options.RoyaleBots;

    private Royale? RoyaleOf(GatewaySessionState state) =>
        _royales.Count == 0 || state.BountyAdmission.MatchId == 0 ? null : _royales.GetValueOrDefault(state.BountyAdmission.MatchId);

    /// <summary>The first player reaches the lobby: people are already standing there.</summary>
    private void OpenRoyale(SoeConnection connection, GatewaySessionState state)
    {
        ulong id = state.BountyAdmission.MatchId;
        if (RoyaleField is not { Length: > 0 } field || Post is null || id == 0 || _royales.ContainsKey(id)
            || state.HostedGameId is not null || !_sharedLootMatches.ContainsKey(id)) return;
        var task = RoyaleDataTask.Value;
        if (!task.IsCompleted)
        {
            // About a second, off this thread. The lobby lasts far longer.
            Later(connection, 250, () => { if (state.Match == MatchStep.Lobby && state.BountyAdmission.MatchId == id) OpenRoyale(connection, state); });
            return;
        }
        if (!task.IsCompletedSuccessfully || task.Result.Roster.Count == 0)
        {
            if (_royaleWarned.Add("data")) _log.Warn("bots: map or roster unavailable, the match has no bots: " + (task.Exception?.InnerException?.Message ?? "empty roster"));
            return;
        }
        var data = task.Result;
        ulong seed = MatchSeeds.Draw(_options.MatchSeed, id, 0) ^ 0xb07;
        var match = _sharedLootMatches[id];
        var loot = new BotGroundLoot(_lootLayout.Value, match.Claims, key => RetireSharedLootViews(match, key),
            (at, radius, into) => FindDropped(match, at, radius, into), (found, wants) => TakeDropped(match, found, wants));
        var world = new Royale(id, field, new BotRoyale(new DoorMap(MapOf(data), data.Doors, () => _sharedDoorMatches.GetValueOrDefault(id)), loot, data.Rules, seed) { Squads = TeamSize(state) > 1, Cars = new RoyaleCars(this, match), Ground4 = data.Ground, Walls = data.Built });
        _royales.Add(id, world);
        int size = TeamSize(state);
        FillRoyale(world, match, data, data.Rules.MatchPlayers - data.Rules.LobbySeats - match.Members.Count, size, seed);
        world.Sim.RollSniper();
        match.HadMultiplePlayers = true; match.HadMultipleTeams = true;
        _log.Info($"bots: match {id} filled with {world.Sim.Bots.Count} ({field}), sniper {(world.Sim.Sniper == 0 ? "none" : "one")}");
        PumpRoyale(world);
        PublishSharedAlive(match);
    }

    private void FillRoyale(Royale world, SharedLootMatch match, RoyaleData data, int count, int squad, ulong seed)
    {
        var used = world.Sim.Bots.Select(b => b.Person.Name).ToHashSet();
        var people = BotRoster.Draw([.. data.Roster.Where(p => !used.Contains(p.Name))], data.Rules, world.Field, Math.Max(0, count), seed + (ulong)used.Count);
        var random = new BotRandom(seed + 5);
        ulong team = 0; int left = 0;
        foreach (var person in people)
        {
            if (left == 0) { team = ++match.NextTeam; left = squad; }
            left--;
            // Anywhere on the square, not in rows on its spawn points.
            var (point, stand) = LobbyPlace(world, ref random);
            ulong guid = _nextBotGuid++;
            var body = new PracticeTarget(guid, _nextBotTransient++, stand, new(0, 0, 0, 1), RetailBalance.FullHealthUnits)
                { IsCombatBot = true, FullKit = true, Name = person.Name, Badge = new(person.Tier, 1 + random.Range(5)) };
            var bot = new RoyaleBot(person, body, squad == 1 ? guid : team, seed ^ guid);
            if (squad > 1) body.Team = team;
            var look = new BotLook(person, data.Rules, _dynamicAppearance);
            body.ModelId = _options.ModelIdFor(look.Gender);
            world.Looks[guid] = look;
            world.Sim.Add(bot);
            bot.Falling = true;        // the ground game leaves him alone until he has landed
            bot.Look = random.Between(-3.1f, 3.1f);
            world.Lobby[guid] = new() { Point = point, Ground = stand.Y, Face = bot.Look, Next = BotNow + random.Range(5000) };
        }
    }

    /// <summary>The roster freezes: late places are filled, and every bot gets a landing place from the same plan as the players.</summary>
    private void TopUpRoyale(SharedLootMatch match, GatewaySessionState state)
    {
        if (RoyaleOf(state) is not { Dropped: false } world || !RoyaleDataTask.Value.IsCompletedSuccessfully) return;
        var data = RoyaleDataTask.Value.Result;
        int humans = match.Members.Count(m => m.Value.State == ConnectionState.Open);
        int size = TeamSize(state);
        // More real players than free places: bots leave, whole squads from the end of the field.
        for (int over = humans + world.Sim.Bots.Count - data.Rules.MatchPlayers; over > 0 && world.Sim.Bots.Count > 0; over--)
        {
            var bot = world.Sim.Bots[^1];
            foreach (var (viewer, seen) in world.Seen) if (seen.Contains(bot.Id) && match.Members.TryGetValue(viewer, out var link)) HideRoyaleBot(world, viewer, link, bot.Id);
            world.Sim.Remove(bot); world.Looks.Remove(bot.Id); world.Lobby.Remove(bot.Id);
        }
        FillRoyale(world, match, data, data.Rules.MatchPlayers - humans - world.Sim.Bots.Count, size, MatchSeeds.Draw(_options.MatchSeed, world.Match, 0) ^ 0xf111);
        if (size == 1) return;
        // Squads with empty places get bots as team mates, taken from the end of the field.
        foreach (ulong team in match.Teams.Values.Distinct().ToArray())
        {
            int missing = size - match.Teams.Values.Count(t => t == team);
            foreach (var bot in world.Sim.Bots.Reverse().Where(b => !match.Teams.ContainsValue(b.Team)).Take(missing).ToArray()) { bot.Team = team; bot.Body.Team = team; }
        }
        // The squad list on the screen gets its new names.
        foreach (var member in match.Members.Keys.DistinctBy(m => match.Teams.GetValueOrDefault(m)).ToArray()) PublishTeamRoster(member);
    }

    private IEnumerable<DropParticipant> RoyaleRoster(SharedLootMatch match)
    {
        foreach (var world in _royales.Values)
            if (_sharedLootMatches.GetValueOrDefault(world.Match) == match)
                foreach (var bot in world.Sim.Bots) yield return new(bot.Id, bot.Team);
        yield break;
    }

    /// <summary>The first player leaves the lobby: everybody is in the air.</summary>
    private void DropRoyale(GatewaySessionState state, float height, Vector3 where)
    {
        if (RoyaleOf(state) is not { Dropped: false } world || !_sharedLootMembership.TryGetValue(state, out ulong id)) return;
        world.Dropped = true;
        long now = BotNow;
        world.DropAt = now;
        var plans = _sharedLootMatches[id].Spawns?.Players;
        var random = new BotRandom(state.MatchSeed + 3);
        // People drop where people drop: some of them come down round the player's own place, too.
        var hot = new HashSet<ulong>();
        for (int n = 5 + random.Range(9); n > 0 && world.Sim.Bots.Count > 40; n--) hot.Add(world.Sim.Bots[random.Range(world.Sim.Bots.Count)].Id);
        foreach (var bot in world.Sim.Bots)
        {
            Vector3 at = plans is not null && plans.TryGetValue(bot.Id, out var plan) ? plan.Position : new(_options.MatchDropSpawn.X, _options.MatchDropSpawn.Y, _options.MatchDropSpawn.Z);
            // His own squad comes down with him, wherever he chose to.
            if (IsTeamMode(state) && bot.Team == HumanTeam(_sharedLootMatches[id], state) && BotGas.Flat(at, where) > 40)
                at = where + new Vector3(random.Between(-14, 14), 0, random.Between(-14, 14));
            else if (hot.Contains(bot.Id) && HotPlace(where, ref random) is { } near) at = near;
            bot.Landing = at;
            // Twenty seconds in the air are enough to get the ground ready, away from this thread.
            world.Sim.Warm(at, 9);
            // Nearly everybody looks down and dives, as players do: 850 m in about twenty seconds. Who has played
            // less pulls up more often and comes down a few seconds later.
            bool mate = IsTeamMode(state) && bot.Team == HumanTeam(_sharedLootMatches[id], state);
            float dive = mate ? random.Between(42, 45) : 36 + 8 * bot.Person.Skill + random.Between(0, 4);
            long start = now + random.Range(1200);
            float turn = random.Between(0, MathF.Tau), away = mate ? random.Between(5, 25) : random.Between(0.1f, 0.38f) * height;
            Vector3 from = at + new Vector3(MathF.Sin(turn) * away, height, MathF.Cos(turn) * away);
            world.Falls[bot.Id] = (from, start, start + (long)(height / dive * 1000));
            bot.Look = bot.Heading = MathF.IEEERemainder(turn + MathF.PI, MathF.Tau);
            bot.Body.Move(from, bot.Look);
        }
        foreach (var (viewer, seen) in world.Seen)
            if (_sharedLootMatches[id].Members.TryGetValue(viewer, out var link)) foreach (ulong guid in seen.ToArray()) HideRoyaleBot(world, viewer, link, guid);
        world.Lobby.Clear();
    }

    /// <summary>Open ground 45 to 190 m from the player's landing place.</summary>
    private static Vector3? HotPlace(Vector3 where, ref BotRandom random)
    {
        var data = RoyaleDataTask.Value.Result;
        for (int n = 0; n < 10; n++)
        {
            float a = random.Between(0, MathF.Tau), r = random.Between(45, 190);
            Vector3 at = where + new Vector3(MathF.Sin(a) * r, 0, MathF.Cos(a) * r);
            if (BotGround(at.X, at.Z) is not float y || data.Ground.Water(at.X, at.Z) is not null) continue;
            at.Y = y;
            if (!data.Built.Blocks(at + new Vector3(0, 60, 0), at + new Vector3(0, 0.6f, 0), body: true)) return at;
        }
        return null;
    }

    private void CloseRoyale(Royale world)
    {
        if (!_royales.Remove(world.Match)) return;
        foreach (var (viewer, seen) in world.Seen.ToArray())
            if (_throwableSessions.TryGetValue(viewer.Guid, out var session) && session.State == viewer)
                foreach (ulong guid in seen.ToArray()) HideRoyaleBot(world, viewer, session.Connection, guid);
        _log.Info($"bots: match {world.Match} closed; {world.Sim.Alive} left, slowest tick {world.WorstTickMs:0.0} ms, slowest step {world.WorstStepMs:0.0} ms, {world.SlowSteps} of {world.Turn} over 20 ms");
        foreach (string line in world.Tally.Lines()) _log.Info("bots: " + line);
    }

    // ---- squads --------------------------------------------------------------------------------------

    /// <summary>The bots in this player's own squad.</summary>
    private RoyaleBot[] BotMates(GatewaySessionState state)
    {
        if (!IsTeamMode(state) || RoyaleOf(state) is not { } world || !_sharedLootMembership.TryGetValue(state, out ulong id)) return [];
        ulong team = HumanTeam(_sharedLootMatches[id], state);
        return [.. world.Sim.Bots.Where(b => b.Team == team)];
    }

    private GroupMemberHudStatus BotHudStatus(GatewaySessionState state, RoyaleBot bot)
    {
        // The colours the real players do not wear.
        var match = _sharedLootMatches[_sharedLootMembership[state]];
        var worn = TeamMembers(state).Select(m => match.TeamColorSlots[m]).ToHashSet();
        var free = Enumerable.Range(1, 5).Select(n => (byte)n).Where(n => !worn.Contains(n)).ToArray();
        byte slot = free[Math.Clamp(Array.FindIndex(BotMates(state), b => b.Id == bot.Id), 0, free.Length - 1)];
        return new(bot.Id, slot, !bot.Body.IsAlive, bot.Ride is not null, (byte)(Math.Clamp(bot.Body.Health, 0, bot.Body.MaxHealth) * 100 / bot.Body.MaxHealth),
            bot.Held == 0 ? Inventory.PlayerInventory.SurvivorFistsItemDefinitionId : bot.Held, bot.HasArmour, bot.HasHelmet);
    }

    /// <summary>Once a second: where the bot mates are on the map, and how they are.</summary>
    private void ShowMates(GatewaySessionState viewer, SoeConnection link)
    {
        if (!IsTeamMode(viewer) || viewer.Match is not (MatchStep.InMatch or MatchStep.Dropping or MatchStep.Ended)) return;
        var mates = BotMates(viewer);
        int first = TeamMembers(viewer).Length;
        for (int i = 0; i < mates.Length; i++)
        {
            var bot = mates[i];
            var member = new GroupMember(bot.Id, bot.Body.Name, bot.Position, (uint)(first + i));
            SendTunnel(link, new GroupMemberUpdate(member).WriteTo);
            // Rebuilding the row forgets the colour; the status restores it.
            SendTunnel(link, BotHudStatus(viewer, bot).WriteTo);
        }
    }

    // ---- the pump --------------------------------------------------------------------------------

    private void PumpRoyale(Royale world)
    {
        if (!_royales.TryGetValue(world.Match, out var current) || current != world) return;
        long now = BotNow;
        if (!_sharedLootMatches.TryGetValue(world.Match, out var match) || match.Members.Count == 0) { CloseRoyale(world); return; }
        // A match nobody plays or watches any more ends by itself.
        bool used = match.Members.Any(m => m.Value.State == ConnectionState.Open
            && (m.Key.Match is MatchStep.Zoning or MatchStep.Lobby or MatchStep.Dropping or MatchStep.InMatch || m.Key.Match == MatchStep.Ended && (m.Key.RegularObserver || !m.Key.VictorySent)));
        if (used) world.EmptySince = 0;
        else if (world.EmptySince == 0) world.EmptySince = now;
        else if (now - world.EmptySince > 60_000) { CloseRoyale(world); return; }

        world.Turn++;
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            if (!world.Dropped) Mingle(world, match, now);
            else RunRoyale(world, match, now);
            ShowRoyale(world, match, now);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // One bad bot must never take the listener, and with it everybody's match, down.
            if (_royaleWarned.Add(ex.GetType().Name + ex.Message)) _log.Warn($"bots: {ex}");
        }
        world.WorstTickMs = Math.Max(world.WorstTickMs, world.Sim.LastTickMs);
        double took = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        world.WorstStepMs = Math.Max(world.WorstStepMs, took);
        if (took > 20) world.SlowSteps++;
        Later(null, BotRoyale.TickMs, () => PumpRoyale(world));
    }

    private void RunRoyale(Royale world, SharedLootMatch match, long now)
    {
        // They jump when the first player is through his loading screen, not while he still looks at it.
        if (!world.Jumped)
        {
            if (match.Members.Keys.Any(m => m.Match == MatchStep.InMatch || m.Match == MatchStep.Dropping && m.Released) || now - world.DropAt > 45_000)
            {
                world.Jumped = true;
                foreach (var (id, fall) in world.Falls.ToArray()) world.Falls[id] = (fall.From, fall.Start + now - world.DropAt, fall.Land + now - world.DropAt);
            }
        }
        else if (world.Falls.Count > 0)
            foreach (var (id, fall) in world.Falls.ToArray())
            {
                var bot = world.Sim.Find(id)!;
                float t = Math.Clamp((now - fall.Start) / (float)(fall.Land - fall.Start), 0, 1);
                // A slanting dive that ends steeply over the landing place, clear of the roofs around it.
                Vector3 At(float t) => (Vector3.Lerp(bot.Landing, fall.From, MathF.Pow(1 - t, 1.6f)) with { Y = float.Lerp(fall.From.Y, bot.Landing.Y, t) });
                Vector3 at = At(t);
                if (t is > 0 and < 1)
                {
                    float span = (fall.Land - fall.Start) / 1000f, ahead = MathF.Min(0.1f / span, 1 - t);
                    Vector3 v = (At(t + ahead) - at) / (ahead * span);
                    bot.Speed = MathF.Sqrt(v.X * v.X + v.Z * v.Z); bot.Sink = v.Y;
                    bot.Pitch = MathF.Max(-1.35f, MathF.Atan2(v.Y, bot.Speed));       // eyes on the ground he makes for
                }
                bot.Body.Move(at, bot.Look);
                if (t < 1) continue;
                world.Falls.Remove(id);
                CutChute(world, match, bot);
                world.Sim.Land(bot, now);
            }

        _royaleHumans.Clear(); _royaleCameras.Clear();
        BotGas gas = BotGas.None;
        foreach (var (state, link) in match.Members)
        {
            if (link.State != ConnectionState.Open) continue;
            if (state.HostedObserverActive && state.HostedCameraPosition is { } camera) _royaleCameras.Add(camera);
            if (state.Gas is { Running: true } running) gas = GasFor(running, Environment.TickCount64);
            if (state.Match is not (MatchStep.InMatch or MatchStep.Dropping) || GameplayDamagePosition(state) is not { } at) continue;
            var move = state.Movement.Player;
            bool riding = state.Fleet?.TryGetForOccupant(state.Guid, out _) == true;
            float shoes = Movement.Footwear.Equipped(state.Inventory) switch { Movement.FootwearTier.Stealth => 0.3f, Movement.FootwearTier.Sturdy => 1.5f, Movement.FootwearTier.Fast => 1, _ => 0.6f };
            float speed = MathF.Min(riding ? 30 : 8, MathF.Abs(move?.HorizontalSpeed ?? 0)), way = move?.Orientation ?? 0;
            Vector3 velocity = _royaleLast.TryGetValue(state.Guid, out var last) && now - last.At is > 40 and < 1500
                ? (at - last.Position) / ((now - last.At) / 1000f) : new Vector3(MathF.Sin(way), 0, MathF.Cos(way)) * speed;
            // A teleport is no speed; whoever flies is still known to be fast.
            if (velocity.Length() is var pace && pace > 45) velocity = pace > 200 ? default : velocity * (45 / pace);
            if (!_royaleLast.TryGetValue(state.Guid, out last) || now - last.At >= 200) _royaleLast[state.Guid] = (at, now);
            _royaleHumans.Add(new(state.Guid, HumanTeam(match, state), at, velocity, move?.Posture is uint p && (p & 2) != 0, riding,
                state.Match == MatchStep.InMatch && !state.DeathSent && !state.VictorySent && state.Hitpoints > 0 && state.ChuteGuid == 0 && !state.DevConsole.Invulnerable, shoes));
        }
        match.DamageBatchDepth++;
        try
        {
            foreach (var e in world.Sim.Tick(now, _royaleHumans, gas, _royaleCameras)) { world.Tally.Note(e, world.Sim); Tell(world, match, e, now); }
        }
        finally
        {
            match.DamageBatchDepth--;
            if (match.AliveCountPending) PublishSharedAlive(match);
        }
        DriveRoyaleCars(world, match);
        OpenDoorsForBots(world, match);
    }

    private readonly Dictionary<ulong, (Vector3 Position, long At)> _royaleLast = [];

    private ulong HumanTeam(SharedLootMatch match, GatewaySessionState state) =>
        IsTeamMode(state) ? match.Teams.GetValueOrDefault(state, state.Guid) : state.Guid;

    private static BotGas GasFor(GasController gas, long now)
    {
        if (gas.Schedule is not { } schedule) return BotGas.None;
        long clock = gas.MatchClockAt(now);
        var active = schedule.ActiveCircleAt(clock);
        int phase = schedule.PhaseIndexAt(clock);
        if (phase == 0) return new(active.Centre, active.Radius, active.Centre, active.Radius, 9999, 0, 0);
        var p = schedule.Phase(phase);
        return new(active.Centre, active.Radius, p.Target.Centre, p.Target.Radius, Math.Max(0, (p.ShrinkStartAtMs - clock) / 1000f),
            schedule.IsLethalAt(clock) ? (int)(gas.Settings.DamageForPhase(phase) * 1000L / gas.Settings.TickPeriodMs) : 0, phase);
    }

    // ---- the lobby -------------------------------------------------------------------------------

    /// <summary>Most stand about, a few stroll or jump, and now and then one waves at a neighbour, who may answer.</summary>
    private void Mingle(Royale world, SharedLootMatch match, long now)
    {
        foreach (var bot in world.Sim.Bots)
        {
            if (!world.Lobby.TryGetValue(bot.Id, out var life)) continue;
            Vector3 at = bot.Position with { Y = life.Ground };
            if (life.Walks)
            {
                var (point, goal) = life.Way.Peek();
                float far = BotGas.Flat(goal, at);
                life.Face = bot.Heading = MathF.Atan2(goal.X - at.X, goal.Z - at.Z);
                bot.Look = bot.Mouse.Step(bot.Look, life.Face, 0.1f, 3 + bot.Person.Boldness * 1.5f, 12, 5);
                // The feet go where he looks: he slows down while he turns and never marches on the spot.
                float off = MathF.Abs(MathF.IEEERemainder(life.Face - bot.Look, MathF.Tau));
                float wish = off > 1.1f ? 0 : life.Pace * (1 - off * 0.6f);
                bot.Speed = bot.Speed < wish ? MathF.Min(wish, bot.Speed + 1.6f) : MathF.Max(wish, bot.Speed - 1.6f);
                float step = bot.Speed * 0.1f;
                if (far <= step + 0.05f)
                {
                    at = goal; life.Point = point; life.Way.Dequeue();
                    if (!life.Walks) { bot.Speed = 0; if (bot.Random.Chance(0.35f)) life.Next = now; }
                }
                else at += (goal - at) * (step / far);
                life.Ground = at.Y;
                if (bot.JumpMs <= 0 && bot.Speed > 3.5f && bot.Random.Chance(0.004f + bot.Person.Boldness * 0.008f)) bot.JumpMs = 700;
                bot.Body.Move(at, bot.Look);
            }
            else if (MathF.Abs(MathF.IEEERemainder(life.Face - bot.Look, MathF.Tau)) > 0.02f || bot.Mouse.Spin != 0)
            {
                bot.Look = bot.Mouse.Step(bot.Look, life.Face, 0.1f, 1.8f + bot.Person.Boldness * 1.4f, 7, 3.5f);
                bot.Body.Move(at, bot.Look);
            }
            if (life.Emote != 0 && now >= life.EmoteEnd) { SendToWatchers(world, match, bot, EmotePackets.Stop(bot.Id, life.Emote)); life.Emote = 0; }
            if (life.FaceAt != 0 && now >= life.FaceAt) { life.FaceAt = 0; if (!life.Walks) life.Face = life.Then; }
            if (life.GestureAt != 0 && now >= life.GestureAt) { life.GestureAt = 0; if (life is { Walks: false, Emote: 0 }) Gesture(world, match, bot, life, life.Slot, now); }
            if (now < life.Next || life.Walks || life.Emote != 0 || life.GestureAt != 0) continue;
            if (BotSpoke is not null && bot.Random.Chance(0.05f + bot.Person.Boldness * 0.08f)) Speak(world, bot, bot.Random.Chance(0.2f) ? "laugh" : "lobby");
            float mood = bot.Random.Unit(), show = bot.Person.Style == BotStyle.Showoff ? 0.35f : 0.06f + bot.Person.Boldness * 0.1f;
            life.Next = now + 700 + (long)(bot.Random.Unit() * bot.Random.Unit() * 9_000);
            if (mood < show)
            {
                // At somebody: turn to him first. People answer people, not the air.
                (ulong id, Vector3 where)? other = null; float near = 7;
                foreach (var peer in world.Sim.Bots)
                    if (peer != bot && BotGas.Flat(peer.Position, at) is var d && d < near && bot.Random.Chance(0.6f)) { near = d; other = (peer.Id, peer.Position); }
                foreach (var (state, _) in match.Members)
                    if (state.Match == MatchStep.Lobby && state.Movement.Player?.Position is { } p && BotGas.Flat(p, at) < 6 && bot.Random.Chance(0.7f)) other = (state.Guid, p);
                if (other is { } friend) life.Face = MathF.Atan2(friend.where.X - at.X, friend.where.Z - at.Z);
                uint[] some = [1, 1, 2, 3, 3, 4, 7, 7, 8, 9, 10, 11, 12, 6];
                uint slot = some[bot.Random.Range(some.Length)];
                // Once he faces the other one.
                life.Next += 900; life.Slot = slot; life.GestureAt = now + (other is null ? 0 : 750);
                if (other is { } asked && world.Lobby.TryGetValue(asked.id, out var answer) && answer is { Walks: false, Emote: 0 } && world.Sim.Find(asked.id) is { } him)
                {
                    if (him.Random.Chance(0.45f))
                    {
                        float back = MathF.Atan2(at.X - him.Position.X, at.Z - him.Position.Z);
                        // He notices, turns round and then answers.
                        answer.Then = back; answer.FaceAt = now + 1000 + him.Random.Range(900);
                        answer.Slot = him.Random.Chance(0.5f) ? 1u : 7u; answer.GestureAt = answer.FaceAt + 1200 + him.Random.Range(600);
                        answer.Next = Math.Max(answer.Next, answer.GestureAt + 300);
                    }
                    else if (him.Random.Chance(0.3f)) answer.Next = now;      // he walks off
                }
            }
            else if (mood < show + 0.05f) { bot.JumpMs = 700; }
            else if (mood < 0.74f) Stroll(bot, life);
            else life.Face = bot.Look + bot.Random.Bell() * 1.2f;
        }
        foreach (var bot in world.Sim.Bots) if (bot.JumpMs > 0 && world.Lobby.TryGetValue(bot.Id, out var life))
        {
            bot.JumpMs = MathF.Max(0, bot.JumpMs - 100);
            float t = 1 - bot.JumpMs / 700, ground = life.Ground;
            bot.Body.Move(bot.Position with { Y = ground + 3.6f * t * (1 - t) }, bot.Look);
        }
    }

    /// <summary>A free place for one more, up to a metre and a half beside a spawn point, not on somebody's toes.</summary>
    private static (int Point, Vector3 At) LobbyPlace(Royale world, ref BotRandom random)
    {
        var points = LobbySpawnPlanner.Points;
        int point = 0; Vector3 at = default;
        for (int n = 0; n < 12; n++)
        {
            point = random.Range(points.Length);
            at = Beside(point, ref random);
            bool free = true;
            foreach (var other in world.Sim.Bots) if (BotGas.Flat(other.Position, at) < 1.1f) { free = false; break; }
            if (free) break;
        }
        return (point, at);
    }

    private static Vector3 Beside(int point, ref BotRandom random)
    {
        var p = LobbySpawnPlanner.Points[point];
        Vector3 on = new(p.X, p.Y, p.Z), at = on + new Vector3(random.Between(-1.4f, 1.4f), 0, random.Between(-1.4f, 1.4f));
        return LobbyWay(on, at) ? at : on;
    }

    /// <summary>Which spawn points one can walk between: near, level and nothing in the way. Made once.</summary>
    private static readonly Lazy<int[][]> LobbyLinks = new(() =>
    {
        var points = LobbySpawnPlanner.Points.ToArray();
        return [.. points.Select(a => Enumerable.Range(0, points.Length).Where(i =>
        {
            var b = points[i];
            float d = MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
            return d is > 0.5f and < 4.4f && MathF.Abs(a.Y - b.Y) < 0.6f && LobbyWay(new(a.X, a.Y, a.Z), new(b.X, b.Y, b.Z));
        }).ToArray())];
    });

    /// <summary>Off across the square: a walk or a run of a few to some forty metres, a little beside the points on the way.</summary>
    private static void Stroll(RoyaleBot bot, Stroller life)
    {
        var links = LobbyLinks.Value; var points = LobbySpawnPlanner.Points;
        float wish = bot.Look + bot.Random.Bell() * 1.6f;
        Vector3 from = bot.Position with { Y = life.Ground };
        int here = life.Point, last = -1, legs = 2 + bot.Random.Range(12);
        for (int leg = 0; leg < legs; leg++)
        {
            int best = -1; float worth = float.MaxValue;
            foreach (int next in links[here])
            {
                if (next == last) continue;
                float cost = MathF.Abs(MathF.IEEERemainder(MathF.Atan2(points[next].X - points[here].X, points[next].Z - points[here].Z) - wish, MathF.Tau)) + bot.Random.Unit() * 0.5f;
                if (cost < worth) { worth = cost; best = next; }
            }
            if (best < 0) break;
            var to = Beside(best, ref bot.Random);
            if (!LobbyWay(from, to)) { to = new(points[best].X, points[best].Y, points[best].Z); if (!LobbyWay(from, to)) break; }
            life.Way.Enqueue((best, to));
            wish += bot.Random.Bell() * 0.5f;
            if (worth > 1.6f) wish = MathF.Atan2(to.X - from.X, to.Z - from.Z);      // the edge of the square: he goes along it
            last = here; here = best; from = to;
        }
        if (!life.Walks && links[here].Length > 0)
        {
            // Beside something: first back to the point he came from.
            life.Way.Enqueue((here, new(points[here].X, points[here].Y, points[here].Z)));
        }
        life.Pace = bot.Random.Chance(0.35f) ? 1.6f + bot.Random.Unit() * 0.8f : 4.4f + bot.Random.Unit() * 1.4f;
    }

    private static bool LobbyWay(Vector3 from, Vector3 to)
    {
        var walls = RoyaleDataTask.Value.Result.Built;
        if (Vector3.DistanceSquared(from, to) < 1e-4f) return true;
        Vector3 along = Vector3.Normalize(to - from), side = new(along.Z * 0.28f, 0, -along.X * 0.28f);
        foreach (float up in (ReadOnlySpan<float>)[0.35f, 1.1f])
            foreach (int s in (ReadOnlySpan<int>)[-1, 1])
                if (walls.Blocks(from + side * s + new Vector3(0, up, 0), to + side * s + new Vector3(0, up, 0), body: true)) return false;
        return true;
    }

    private void Speak(Royale world, RoyaleBot bot, string occasion) =>
        BotSpoke?.Invoke(new(bot.Id, world.Match, bot.Position + new Vector3(0, 1.6f, 0), bot.Look, bot.Person.Look, occasion));

    private void Gesture(Royale world, SharedLootMatch match, RoyaleBot bot, Stroller life, uint slot, long now)
    {
        if (!AugustEmotes.TryGetSlot(slot, out var emote)) return;
        life.Emote = emote.AnimationId; life.EmoteEnd = now + 2200 + bot.Random.Range(1600);
        SendToWatchers(world, match, bot, EmotePackets.Start(bot.Id, emote.AnimationId));
    }

    // ---- showing them ----------------------------------------------------------------------------

    private void SendToWatchers(Royale world, SharedLootMatch match, RoyaleBot bot, byte[] packet)
    {
        foreach (var (viewer, seen) in world.Seen)
            if (seen.Contains(bot.Id) && match.Members.TryGetValue(viewer, out var link) && link.State == ConnectionState.Open)
                SendTunnel(link, w => w.WriteRaw(packet));
    }

    private void ShowRoyale(Royale world, SharedLootMatch match, long now)
    {
        var rules = RoyaleDataTask.Value.Result.Rules;
        foreach (var gone in world.Seen.Keys.Where(v => !match.Members.ContainsKey(v)).ToArray()) { world.Seen.Remove(gone); world.Riders.Remove(gone); }
        foreach (var (viewer, link) in match.Members)
        {
            if (link.State != ConnectionState.Open) continue;
            bool may = viewer.Match switch
            {
                MatchStep.Lobby => !world.Dropped,
                MatchStep.InMatch => world.Dropped,
                MatchStep.Ended => world.Dropped,
                MatchStep.Dropping => world.Dropped && viewer.Released,
                _ => false,
            };
            if (!world.Seen.TryGetValue(viewer, out var seen)) world.Seen.Add(viewer, seen = []);
            if (!may || WorldStreamPosition(viewer) is not { } eye)
            {
                // A new world on that client has none of the old people in it.
                if (seen.Count > 0) foreach (ulong guid in seen.ToArray()) HideRoyaleBot(world, viewer, link, guid);
                continue;
            }
            if (world.Turn % 5 == (int)(viewer.Guid % 5))
            {
                viewer.Score.PracticeSession = true;
                viewer.Combat.FriendlyTeam = IsTeamMode(viewer) ? HumanTeam(match, viewer) : 0;
                float reach = world.Dropped ? rules.ViewMetres : 120;
                foreach (ulong guid in seen.ToArray())
                {
                    var bot = world.Sim.Find(guid);
                    if (bot is null || Vector3.Distance(bot.Position, eye) > reach * 1.12f && bot.Body.IsAlive) HideRoyaleBot(world, viewer, link, guid);
                    else if (!bot.Body.IsAlive && now - bot.DownedAt > 25_000) HideRoyaleBot(world, viewer, link, guid);
                }
                // Somebody close by must never be left out because sixty others far away came first.
                if (seen.Count >= rules.MaxVisibleBots)
                {
                    float near = world.Sim.Bots.Where(b => b.Body.IsAlive && !seen.Contains(b.Id)).Select(b => Vector3.Distance(b.Position, eye)).DefaultIfEmpty(float.MaxValue).Min();
                    foreach (ulong guid in seen.Select(id => (Id: id, Far: world.Sim.Find(id) is { } b ? Vector3.Distance(b.Position, eye) : float.MaxValue))
                        .Where(b => b.Far > near * 1.35f + 10).OrderByDescending(b => b.Far).Take(RoyaleSpawnsPerTick).Select(b => b.Id).ToArray()) HideRoyaleBot(world, viewer, link, guid);
                }
                if (seen.Count < rules.MaxVisibleBots)
                    foreach (var bot in world.Sim.Bots.Where(b => b.Body.IsAlive && !seen.Contains(b.Id))
                        .Select(b => (Far: Vector3.Distance(b.Position, eye), Bot: b)).Where(b => b.Far < reach)
                        .OrderBy(b => b.Far).Take(Math.Min(RoyaleSpawnsPerTick, rules.MaxVisibleBots - seen.Count)))
                        ShowRoyaleBot(world, viewer, link, bot.Bot, now);
            }
            if (world.Turn % 10 == 0) ShowMates(viewer, link);
            SeatRiders(world, viewer, link, seen);
            foreach (ulong guid in seen)
            {
                if (world.Sim.Find(guid) is not { } bot || !bot.Body.IsAlive) continue;
                if (world.Riders[viewer].ContainsKey(guid)) continue;       // the car carries him
                // Far figures are a few pixels high: half the updates carry them just as well.
                if (world.Turn % 2 != 0 && Vector3.Distance(bot.Position, eye) > 180) continue;
                byte[] record = BotMovement.Record(bot, now, bot.Position);
                bool chute = world.Chutes.TryGetValue(guid, out ulong canopy);
                ulong entity = chute ? canopy : guid;
                uint transient = chute ? bot.Body.TransientId + 100_000 : bot.Body.TransientId;
                if (viewer.Peer?.Sink is SessionPeerSink sink) sink.SendPose(entity, transient, record, completeSnapshot: true);
                else SendTunnel(link, w => w.WriteRaw(PeerSpawnWriter.PlayerUpdatePosition(transient, record)));
            }
        }
    }

    private void ShowRoyaleBot(Royale world, GatewaySessionState viewer, SoeConnection link, RoyaleBot bot, long now)
    {
        world.Seen[viewer].Add(bot.Id);
        var body = bot.Body;
        viewer.Combat.Targets.AddShared(body);
        viewer.FullNpcSent.Add(body.WorldGuid);
        body.Dressed = world.Looks[bot.Id].Dress(bot);
        SendTunnel(link, w => PracticeTargetKit.WriteSpawn(w, body));
        SendTunnel(link, new SetCharacterEquipment(body.WorldGuid, Attachments: body.Dressed).WriteTo);
        SendTunnel(link, w => w.WriteRaw(PracticeTargetKit.FullCharacter(body)));
        ArmRoyaleBot(link, bot);
        SendTunnel(link, new Weapons.WeaponStance(body.WorldGuid, bot.Stance).WriteTo);
        if (world.Falls.ContainsKey(bot.Id)) OpenChute(world, link, bot);
    }

    private void HideRoyaleBot(Royale world, GatewaySessionState viewer, SoeConnection link, ulong guid)
    {
        if (!world.Seen.TryGetValue(viewer, out var seen) || !seen.Remove(guid)) return;
        if (world.Sim.Find(guid) is not { } bot) return;
        if (world.Riders.TryGetValue(viewer, out var riders) && riders.Remove(guid, out ulong seat) && link.State == ConnectionState.Open)
            SendTunnel(link, w => new DismountResponse(guid, seat).WriteTo(w));
        viewer.Combat.Targets.Remove(bot.Body);
        viewer.FullNpcSent.Remove(guid);
        link.ForgetLatest(guid);
        if (link.State != ConnectionState.Open) return;
        if (world.Chutes.TryGetValue(guid, out ulong canopy)) { link.ForgetLatest(canopy); SendTunnel(link, new RemovePlayer(canopy).WriteTo); }
        SendTunnel(link, new RemovePlayer(guid).WriteTo);
    }

    private void ArmRoyaleBot(SoeConnection link, RoyaleBot bot)
    {
        bot.ShownGun = GunShown(bot);
        uint transient = bot.Body.TransientId;
        ulong weapon = RoyaleWeapon(bot);
        SendTunnel(link, w => w.WriteRaw(RemoteWeaponPackets.Reset(transient, [])));
        if (bot.Falling || bot.Shown == 0) return;
        var blob = PeerBurst.WeaponFor(bot.Shown);
        SendTunnel(link, w => w.WriteRaw(RemoteWeaponPackets.AddWeapon(transient, weapon, blob)));
        if (blob.FireGroups.Count > 0) SendTunnel(link, w => w.WriteRaw(RemoteWeaponPackets.SwitchFireMode(transient, weapon, 0, 0)));
    }

    private static ulong GunShown(RoyaleBot bot) => RoyaleWeapon(bot) * 31 + bot.Shown;
    private static ulong RoyaleWeapon(RoyaleBot bot) => bot.Id + 0x1000_0000 + ((ulong)(bot.Throwing ? 3 : bot.Hand) << 40);

    /// <summary>The same three packets a player's canopy is shown with.</summary>
    private void OpenChute(Royale world, SoeConnection link, RoyaleBot bot)
    {
        ulong canopy = bot.Id + 0x2000_0000;
        uint transient = bot.Body.TransientId + 100_000;
        world.Chutes[bot.Id] = canopy;
        var q = bot.Body.Rotation;
        SendTunnel(link, w => new AddLightweightVehicle(canopy, transient, _options.ParachuteModelId, bot.Position, q, _options.ParachuteVehicleId,
            OwnerGuid: bot.Id, PositionUpdate: PositionUpdateBlock.AtRest(bot.Position, bot.Heading), ShaderParameterGroupId: _options.ParachuteShaderParameterGroupId).WriteTo(w));
        if (_options.SendFullVehicleRecord)
            SendTunnel(link, w => new LightweightToFullVehicle(transient, canopy, Occupants: [new VehicleOccupantSlot(0, bot.Id)]).WriteTo(w));
        SendTunnel(link, w => new MountResponse(bot.Id, canopy).WriteTo(w));
    }

    private void CutChute(Royale world, SharedLootMatch match, RoyaleBot bot)
    {
        if (!world.Chutes.Remove(bot.Id, out ulong canopy)) return;
        foreach (var (viewer, seen) in world.Seen)
        {
            if (!seen.Contains(bot.Id) || !match.Members.TryGetValue(viewer, out var link) || link.State != ConnectionState.Open) continue;
            link.ForgetLatest(canopy);
            SendTunnel(link, w => new DismountResponse(bot.Id, canopy).WriteTo(w));
            SendTunnel(link, new RemovePlayer(canopy).WriteTo);
        }
    }

    // ---- what happened -----------------------------------------------------------------------------

    private void Tell(Royale world, SharedLootMatch match, in BotEvent e, long now)
    {
        var bot = e.Bot;
        uint transient = bot.Body.TransientId;
        ulong weapon = RoyaleWeapon(bot);
        switch (e.Kind)
        {
            case BotEventKind.Shot when BotArm.Of(e.Item).Kind > ArmKind.Melee:
                Vector4 aim = new(e.At, 1);
                if (aim != default) SendToWatchers(world, match, bot, RemoteWeaponPackets.ProjectileLaunch(transient, weapon, 0));
                break;
            // As a player's own client reports them: down at the first shot of a string, up after the last one.
            case BotEventKind.Trigger when BotArm.Of(e.Item).Kind > ArmKind.Melee:
                SendToWatchers(world, match, bot, RemoteWeaponPackets.FireState(transient, weapon, true, new(e.At, 1)));
                break;
            case BotEventKind.Release:
                SendToWatchers(world, match, bot, RemoteWeaponPackets.FireState(transient, weapon, false, new(e.At, 1)));
                break;
            // The trigger, and at the launch what a throwing player's viewers get.
            case BotEventKind.Throw when bot.Throwing:
                if (e.Head == 0) SendToWatchers(world, match, bot, RemoteWeaponPackets.FireState(transient, weapon, true, new(e.At, 1)));
                else
                {
                    SendToWatchers(world, match, bot, RemoteWeaponPackets.ProjectileLaunch(transient, weapon, 0));
                    SendToWatchers(world, match, bot, RemoteWeaponPackets.FireState(transient, weapon, false, new(e.At, 1)));
                }
                break;
            case BotEventKind.Swap or BotEventKind.Dress:
                bot.Body.Dressed = world.Looks[bot.Id].Dress(bot);
                bool rearm = e.Kind == BotEventKind.Swap || bot.ShownGun != GunShown(bot);
                foreach (var (viewer, seen) in world.Seen)
                {
                    if (!seen.Contains(bot.Id) || !match.Members.TryGetValue(viewer, out var link) || link.State != ConnectionState.Open) continue;
                    SendTunnel(link, new SetCharacterEquipment(bot.Id, Attachments: bot.Body.Dressed).WriteTo);
                    // A lost helmet is no reason to take the gun out of his hands and put it back.
                    if (rearm) ArmRoyaleBot(link, bot);
                }
                break;
            case BotEventKind.Reload: SendToWatchers(world, match, bot, RemoteWeaponPackets.Reload(transient, weapon)); break;
            case BotEventKind.ReloadEnd: SendToWatchers(world, match, bot, RemoteWeaponPackets.ReloadLoopEnd(transient, weapon, false)); break;
            case BotEventKind.Heal: Broadcast(new MedicalEffectTag(bot.Id, bot.Id, 120583, 8886).WriteTo); break;
            case BotEventKind.HealEnd: Broadcast(new RemoveMedicalEffect(bot.Id, bot.Id).WriteTo); break;
            case BotEventKind.Stance: Broadcast(new Weapons.WeaponStance(bot.Id, bot.Stance).WriteTo); break;
            case BotEventKind.Say: Speak(world, bot, e.Text); break;
            case BotEventKind.HitHuman: HurtByBot(world, match, e); break;
            case BotEventKind.Explode: BotFrag(match, e, now); break;
            case BotEventKind.Died: RoyaleBotFell(world, match, bot, e.Other, e.Item, e.Head > 0); break;
        }

        void Broadcast(Action<PacketWriter> write)
        {
            foreach (var (viewer, seen) in world.Seen)
                if (seen.Contains(bot.Id) && match.Members.TryGetValue(viewer, out var link) && link.State == ConnectionState.Open) SendTunnel(link, write);
        }
    }

    /// <summary>Bullets of a bot land on a player by the same rule, armour and packets as another player's.</summary>
    private void HurtByBot(Royale world, SharedLootMatch match, in BotEvent e)
    {
        ulong victimGuid = e.Other;
        var (state, link) = match.Members.FirstOrDefault(m => m.Key.Guid == victimGuid);
        if (state is null || link.State != ConnectionState.Open || !_options.Combat.EnableCombatDamage || !CanTakeGameplayDamage(state)
            || state.ChuteGuid != 0 || GameplayDamagePosition(state) is not { } at) return;
        var bot = e.Bot;
        float bearing = MathF.Atan2(bot.Position.Z - at.Z, bot.Position.X - at.X);
        uint damage = 0; bool bleeds = false, protectedHit = false, headshot = false;
        for (int n = 0; n < e.Head + e.Body; n++)
        {
            bool head = n < e.Head;
            var worn = state.Inventory?.EquipmentSlots.Values.FirstOrDefault(i =>
                head ? ArmourModel.IsHelmet(i.DefinitionId) : ArmourModel.TierOf(i.DefinitionId) != ArmourTier.None);
            Armour armour = worn is null ? default : state.PlayerArmour.GetValueOrDefault(worn.Guid);
            var outcome = HitRule.Resolve(ref armour, !head && worn is not null ? worn.DefinitionId : 0, head && worn is not null ? worn.DefinitionId : 0,
                RetailBalance.WeaponDefinitionIdFor(e.Item), head ? "HEAD" : "SPINE", e.Distance, _options.Combat.UnmappedWeaponBodyUnits);
            damage += (uint)outcome.DamageUnits; bleeds |= outcome.Bleeds || head && outcome.BrokeArmour;
            protectedHit |= outcome.DamagedArmour; headshot |= head && outcome.DamageUnits > 0;
            if (worn is null) continue;
            state.PlayerArmour[worn.Guid] = armour;
            if (!outcome.BrokeArmour || state.Inventory is not { } inventory) continue;
            inventory.RemoveUnits(worn.Guid, 0);
            SendTunnel(link, w => new ItemDelete(state.Guid, worn.Guid).WriteTo(w));
            SendLoadoutSlots(link, inventory);
            SendCharacterAppearance(link, state, "a bot broke protection");
        }
        SendTunnel(link, new IncomingDamage(Math.Max(1, damage), bearing, (float)damage / _options.Gas.MaxHitpoints, protectedHit ? 1 : 0, headshot).WriteTo);
        uint feed = world.Looks[bot.Id].FeedItem(e.Item);
        state.LastDamageWeapon = feed; state.LastDamageHeadshot = headshot;
        if (damage > 0) ApplyDamage(link, state, damage, DamageCause.Bullet, bot.Id, bot.Body.Name, (uint)bot.Body.Health);
        if (bleeds && !state.DeathSent) WoundPlayer(link, state, bot.Id, bot.Body.Name, (uint)bot.Body.Health, feed);
        if (state.DeathSent) bot.Kills++;
    }

    private void BotFrag(SharedLootMatch match, in BotEvent e, long now)
    {
        if (!Weapons.AugustThrowables.TryGet(65, out var frag)) return;
        foreach (var (state, link) in match.Members.ToArray())
        {
            if (link.State != ConnectionState.Open || state.Match != MatchStep.InMatch || GameplayDamagePosition(state) is not { } at) continue;
            float far = Vector3.Distance(at, e.At);
            Vector3 where = e.At;
            if (far < Generated.Rulings.Throwables.SpawnRangeUnits && frag.EffectId != 0)
                SendTunnel(link, new PlayWorldCompositeEffect(state.Guid, frag.EffectId, where).WriteTo);
            int hp = ThrowableArm.DamageHpAt(in frag, far);
            if (hp <= 0 || !CanTakeGameplayDamage(state) || HumanTeam(match, state) == e.Bot.Team) continue;
            state.LastDamageWeapon = 0; state.LastDamageHeadshot = false;
            ApplyDamage(link, state, (uint)RetailBalance.Units(hp), DamageCause.Explosion, e.Bot.Id, e.Bot.Body.Name, (uint)e.Bot.Body.Health);
        }
    }

    /// <summary>A bot is down, whoever did it: bag, body, feed, count.</summary>
    private void RoyaleBotFell(Royale world, SharedLootMatch match, RoyaleBot dead, ulong killer, uint weapon, bool head)
    {
        if (dead.Body.DeathPublished) return;
        dead.Body.DeathPublished = true;
        // A dead man's finger lets go, or his rifle would be heard for ever.
        SendToWatchers(world, match, dead, RemoteWeaponPackets.FireState(dead.Body.TransientId, RoyaleWeapon(dead), false, new(dead.Position, 1)));
        world.Sim.Buried(dead);
        if (world.Sim.Find(killer) is null) Speak(world, dead, "death");
        DropBotBag(match, dead);
        foreach (var (viewer, link) in match.Members)
            if (viewer.RegularObserver && viewer.HostedSpectateTarget == dead.Id) Spectate(link, viewer, "refresh", killer);
        var by = world.Sim.Find(killer);
        var human = by is null ? match.Members.Keys.FirstOrDefault(m => m.Guid == killer) : null;
        KillFeedPlayer? hunter = by is not null ? new(by.Id, by.Body.Name, by.Body.Badge) : human is not null ? FeedPlayer(human) : null;
        uint shown = by is not null ? world.Looks[by.Id].FeedItem(weapon) : weapon;
        var feed = new RetailKillFeed(new(dead.Id, dead.Body.Name, dead.Body.Badge), hunter, shown,
            (uint)DeathCauseCodes.For(hunter is null ? DamageCause.ToxicGas : weapon == 0 && human is not null && world.Sim.Find(dead.Id)!.HitByCar != 0 ? DamageCause.Vehicle : DamageCause.Bullet), head && hunter is not null,
            hunter is null ? FeedDeathKey(DamageCause.ToxicGas) : "BR.PlayerKilledPlayerWith", hunter is null ? FeedSelfDeathKey(DamageCause.ToxicGas) : "");
        bool credited = human is not null && human.Score.Credit(dead.Id, true);
        foreach (var (viewer, link) in match.Members)
        {
            if (link.State != ConnectionState.Open) continue;
            if (world.Seen.TryGetValue(viewer, out var seen) && seen.Contains(dead.Id))
            {
                link.ForgetLatest(dead.Id);
                SendTunnel(link, w => StartMultiStateDeath.RagdollFor(dead.Id, viewer.Guid).WriteTo(w));
            }
            if (viewer.Match is MatchStep.InMatch or MatchStep.Dropping || viewer.RegularObserver) SendTunnel(link, feed.WriteTo);
        }
        if (credited && match.Members.TryGetValue(human!, out var hunterLink)) PublishKillScore(hunterLink, human!, dead.Id, dead.Body.Name);
        PublishSharedAlive(match);
    }

    /// <summary>A player's bullet, blade or blast landed on one of them: he looks different, and he knows about it.</summary>
    private bool NoteRoyaleHit(GatewaySessionState shooter, PracticeTarget body)
    {
        if (RoyaleOf(shooter) is not { } world || world.Sim.Find(body.WorldGuid) is not { } bot) return false;
        world.Tally.Player(GameplayDamagePosition(shooter) is { } stood ? Vector3.Distance(stood, bot.Position) : 0, body.IsAlive);
        if (body.IsAlive)
        {
            world.Sim.Hurt(bot, shooter.Guid, GameplayDamagePosition(shooter) ?? bot.Position, BotNow);
            if (_sharedLootMembership.TryGetValue(shooter, out ulong id)) Tell(world, _sharedLootMatches[id], new(BotEventKind.Dress, bot), BotNow);
        }
        return true;
    }

    private void NoteRoyaleShot(GatewaySessionState shooter)
    {
        if (RoyaleOf(shooter) is { Dropped: true } world && GameplayDamagePosition(shooter) is { } at)
            world.Sim.HearShot(at, shooter.Guid, _sharedLootMembership.TryGetValue(shooter, out ulong id) ? HumanTeam(_sharedLootMatches[id], shooter) : shooter.Guid);
    }

    private Royale? RoyaleOf(SharedLootMatch match, RoyaleBot bot) => _royales.Values.FirstOrDefault(w => w.Sim.Find(bot.Id) == bot);

    /// <summary>What he carried, for whoever comes by. It streams in like any other bag.</summary>
    private void DropBotBag(SharedLootMatch match, RoyaleBot bot)
    {
        var bag = new BodyBag { Position = bot.Position with { Y = bot.FloorY } };
        var look = RoyaleOf(match, bot)?.Looks.GetValueOrDefault(bot.Id);
        // The bag shows the same skins he wore and held.
        void Put(uint item, int count, uint skin = 0) { if (item != 0 && count > 0) bag.Add(_nextInventoryItemGuid++, item, (uint)count, skin == item ? 0 : skin); }
        foreach (var gun in bot.Guns)
        {
            Put(gun.Item, gun.Any ? 1 : 0, look?.FeedItem(gun.Item) ?? 0);
            Put(BotArm.Of(gun.Item).Ammo, gun.Reserve + gun.Magazine);
        }
        if (bot.HasHelmet) Put(bot.Body.HelmetItemId, 1, look?.HelmetSkin ?? 0);
        // The clothes off his back, in their skins, and the plain ones for the rest.
        bool shirt = false, trousers = false;
        foreach (var (piece, skin) in look?.Clothes ?? [])
        {
            Put(piece, 1, skin);
            if (AugustSkinCatalog.Apparel.FirstOrDefault(e => e.RewardItemId == skin).EquipmentSlotId == 3) shirt = true; else trousers = true;
        }
        if (!shirt) Put(Inventory.SurvivorStarterOutfit.Shirt, 1);
        if (!trousers) Put(Inventory.SurvivorStarterOutfit.Pants, 1);
        Put(Inventory.SurvivorStarterOutfit.Gloves, 1);
        for (int i = 0; i < bot.Helmets; i++) Put(bot.SpareHelmet, 1);
        if (bot.HasArmour) Put(bot.Body.BodyArmourItemId, 1);
        Put(bot.Backpack, 1); Put(bot.Shoes != 0 ? bot.Shoes : Inventory.SurvivorStarterOutfit.Boots, 1);
        Put(2424, bot.Kits); Put(2423, bot.Bandages); Put(65, bot.Frags); Put(2236, bot.Smokes); Put(134, bot.Tape); Put(3500, bot.Composite); Put(3499, bot.Scrap);
        // Everybody has a few bandages left, many a kit, and odds and ends he picked up on the way.
        var random = new BotRandom(bot.Id * 31 + (ulong)bot.Kills);
        if (bot.Bandages == 0) Put(2423, 1 + random.Range(4));
        if (bot.Kits == 0 && random.Chance(0.5f)) Put(2424, 1);
        uint[] odds = [65, 2236, 14, 2237, 2235, 134, 3500, 4, 1710, 84, 1998, 1428];
        for (int n = 0; n < 3; n++)
            if (random.Chance(0.4f)) { uint odd = odds[random.Range(odds.Length)]; Put(odd, odd is 1998 or 1428 ? 6 + random.Range(20) : odd is 3500 ? 2 : 1); }
        if (random.Chance(0.6f) && bot.Tape == 0) Put(134, 1);
        var item = new GroundLootItem(bot.Id, 0, BodyBag.ItemDefinitionId, BodyBag.ModelId, 0, 1, bag.Position);
        var key = match.Drops.Add(item, _options.LootStream.DroppedItemLifetimeMs > 0 ? Environment.TickCount64 + _options.LootStream.DroppedItemLifetimeMs : 0);
        match.BodyBags.Add(key, bag);
        // At once for whoever is near; the others get it when they come by.
        foreach (var (viewer, link) in match.Members)
        {
            if (link.State != ConnectionState.Open || viewer.Match != MatchStep.InMatch || WorldStreamPosition(viewer) is not { } at
                || Vector3.DistanceSquared(at, bag.Position) > MathF.Pow(_options.LootStream.StreamRadiusMetres, 2) || viewer.Loot.TransientIdHeadroom <= 0
                || !viewer.StreamedLoot.TryReserveDrop(key, bag.Position, _options.LootStream.MaxLive)) continue;
            SpawnSharedLoot(link, viewer, key, () => SpawnGroundLoot(link, viewer, BodyBag.ItemDefinitionId, BodyBag.ModelId, bag.Position));
            if (_options.SendProximateItems) SendProximateItems(link, viewer);
        }
    }

    private static void FindDropped(SharedLootMatch match, Vector3 at, float radius, List<BotLoot> into)
    {
        foreach (var (key, item) in match.Drops.Nearby(at, MathF.Min(radius, 60)))
        {
            if (match.Claims.IsTaken(key)) continue;
            if (match.BodyBags.TryGetValue(key, out var bag)) { if (bag.Items.Count > 0) into.Add(new(key, BodyBag.ItemDefinitionId, 1, item.Position, true)); }
            else into.Add(new(key, item.ItemDefinitionId, match.Claims.RemainingCount(key, item.Count), item.Position));
        }
    }

    private IReadOnlyList<(uint, uint)>? TakeDropped(SharedLootMatch match, BotLoot loot, Func<uint, bool>? wants)
    {
        if (loot.Key is not LootStreamKey key || match.Claims.IsTaken(key)) return null;
        List<(uint, uint)> got;
        if (match.BodyBags.TryGetValue(key, out var bag))
        {
            // A player has it open: his it is.
            foreach (var member in match.Members.Keys)
                if (member.AccessedBodyBag != 0 && member.BodyBags.GetValueOrDefault(member.AccessedBodyBag) == bag) return null;
            var take = bag.Items.Values.Where(i => wants is null || wants(bag.GameplayDefinitionFor(i.ItemGuid))).ToArray();
            got = [.. take.Select(i => (bag.GameplayDefinitionFor(i.ItemGuid), i.Count))];
            // He takes what he needs; the rest is still there for the next one.
            if (take.Length < bag.Items.Count) { foreach (var item in take) bag.Remove(item.ItemGuid); return got; }
        }
        else got = [(loot.Item, match.Claims.RemainingCount(key, loot.Count))];
        if (!match.Claims.TryClaim(key)) return null;
        match.Drops.Remove(key, loot.At);
        match.BodyBags.Remove(key);
        RetireSharedLootViews(match, key);
        return got;
    }

    // ---- doors -------------------------------------------------------------------------------------

    /// <summary>Closed doors stop eyes and bullets. Feet they do not: a bot who walks up opens them.</summary>
    private sealed class DoorMap(BotMap map, Z2Doors doors, Func<SharedMatchDoors?> open) : IBotMap
    {
        private readonly int[] _hits = new int[24];
        public float? Terrain(float x, float z) => map.Terrain(x, z);
        public float? Floor(float x, float z, float y) => map.Floor(x, z, y);
        public bool CanWalk(Vector3 from, Vector3 to, out Vector3 reached) => map.CanWalk(from, to, out reached);
        public Vector3 Clearance(Vector3 at) => map.Clearance(at);
        public void Warm(Vector3 at, float radius) => map.Warm(at, radius);
        public bool CanHop(Vector3 from, Vector3 to, out Vector3 reached) => map.CanHop(from, to, out reached);
        public List<Vector3>? Path(Vector3 from, Vector3 to, int budget = 6000) => map.Path(from, to, budget);
        public List<Vector3>? Escape(Vector3 from, Vector3 to, int budget = 9000) => map.Escape(from, to, budget);

        public bool CanSee(Vector3 from, Vector3 to)
        {
            if (!map.CanSee(from, to)) return false;
            Vector3 along = to - from;
            float length = along.Length();
            // Doors matter in and around houses; across a field the odds of a shut one in the line are nil.
            if (length is < 0.5f or > 90) return true;
            var shared = open();
            int found = Math.Min(_hits.Length, doors.Query((from + to) / 2, length / 2 + 1.2f, _hits));
            for (int i = 0; i < found; i++)
            {
                var door = doors[_hits[i]];
                if (shared?.IsOpen(door.InstanceId) == true) continue;
                float ax = MathF.Cos(door.Yaw), az = -MathF.Sin(door.Yaw);
                float a = -(from.X - door.X) * az + (from.Z - door.Z) * ax, b = -(to.X - door.X) * az + (to.Z - door.Z) * ax;
                if (a * b >= 0) continue;
                Vector3 at = from + along * (a / (a - b));
                float side = (at.X - door.X) * ax + (at.Z - door.Z) * az;
                if (side is > -1.1f and < 0 && at.Y > door.Y && at.Y < door.Y + 2.1f) return false;
            }
            return true;
        }
    }

    private readonly int[] _botDoorHits = new int[4];

    private void OpenDoorsForBots(Royale world, SharedLootMatch match)
    {
        if (world.Turn % 2 != 0) return;
        var doors = RoyaleDataTask.Value.Result.Doors;
        long now = Environment.TickCount64;
        foreach (var bot in world.Sim.Bots)
        {
            if (!bot.Awake || !bot.Body.IsAlive || bot.Speed < 0.3f) continue;
            Vector3 ahead = bot.Position + new Vector3(MathF.Sin(bot.Heading), 0, MathF.Cos(bot.Heading)) * 0.9f;
            int found = Math.Min(_botDoorHits.Length, doors.QueryNearest(ahead, 1.5f, _botDoorHits));
            for (int i = 0; i < found; i++)
            {
                uint instance = doors[_botDoorHits[i]].InstanceId;
                if (MathF.Abs(doors[_botDoorHits[i]].Y - bot.FloorY) > 1.5f) continue;
                bool told = false;
                foreach (var (viewer, link) in match.Members)
                {
                    if (viewer.Doors is not { } known || known.IsOpen(instance) && !told || link.State != ConnectionState.Open) continue;
                    foreach (var door in known.Instances)
                    {
                        if (door.InstanceId != instance) continue;
                        // The first viewer's toggle sets the shared state; the others are only told.
                        if (!told) told = known.TryToggle(door.WorldGuid, now, out _, bot.Position) == DoorToggleOutcome.Toggled;
                        if (told) SendTunnel(link, door.StateUpdate().WriteTo);
                        break;
                    }
                }
            }
        }
    }
}
