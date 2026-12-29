using System.Diagnostics;
using System.Numerics;
using Cranberry.Zone.Combat;
using Cranberry.Zone.Movement;

namespace Cranberry.Zone.Bots;

/// <summary>
/// One match worth of bots: who they are, what they sense, decide and do. It knows no packets and no
/// sessions. The host feeds it players, gas and time and turns the returned events into packets.
/// The same seed, map and calls give the same match.
/// </summary>
public sealed partial class BotRoyale
{
    public const int TickMs = 100;
    private const float RunSpeed = 4.3f, SprintSpeed = 6.03f, WalkSpeed = 1.3f, CrouchSpeed = 1.6f;

    private readonly IBotMap _map;
    private readonly IBotLoot _loot;
    private readonly BotRules _rules;
    private readonly List<RoyaleBot> _bots = [];
    private readonly Dictionary<ulong, RoyaleBot> _byId = [];
    private readonly List<BotEvent> _events = [];
    private readonly List<(Vector3 At, float Radius, ulong Source, ulong Team, bool Shot)> _noises = [];
    private readonly Dictionary<ulong, List<(ulong Bot, long Until, long Since)>> _permits = [];
    private readonly Dictionary<(int X, int Z), List<RoyaleBot>> _cells = [];
    private readonly List<BotLoot> _found = [];
    private readonly List<(Vector3 At, long Due, RoyaleBot By, bool Smoke)> _thrown = [];
    private readonly List<(Vector3 At, long Until)> _smokes = [];
    private readonly Stopwatch _clock = new();
    private BotRandom _random;
    private IReadOnlyList<BotHuman> _humans = [];
    private BotGas _gas = BotGas.None;
    private long _now, _last;
    private int _turn, _pathsLeft;

    public BotRoyale(IBotMap map, IBotLoot loot, BotRules rules, ulong seed) =>
        (_map, _loot, _rules, _random) = (map, loot, rules, new(seed));

    public IReadOnlyList<RoyaleBot> Bots => _bots;
    public int Alive { get; private set; }
    public double LastTickMs { get; private set; }
    public ulong Sniper { get; private set; }
    public RoyaleBot? Find(ulong id) => _byId.GetValueOrDefault(id);

    public void Add(RoyaleBot bot)
    {
        _bots.Add(bot); _byId.Add(bot.Id, bot); Alive++;
        bot.Look = bot.Heading = bot.Random.Unit() * MathF.Tau;
        bot.FloorY = bot.Position.Y;
    }

    /// <summary>He gives up his place to a real player, before the drop.</summary>
    public void Remove(RoyaleBot bot)
    {
        if (!_byId.Remove(bot.Id)) return;
        _bots.Remove(bot);
        if (bot.Body.IsAlive) Alive--;
        if (Sniper == bot.Id) Sniper = _bots.Count > 0 ? _bots[_random.Range(_bots.Count)].Id : 0;
    }

    /// <summary>One roll a match, independent of every other match: maybe one of them finds a hunting rifle.</summary>
    public void RollSniper()
    {
        if (_bots.Count == 0 || !_random.Chance((float)_rules.SniperPerMatch)) return;
        float sum = _bots.Sum(b => 0.1f + b.Person.Skill);
        float at = _random.Unit() * sum;
        var pick = _bots[^1];
        foreach (var bot in _bots) if ((at -= 0.1f + bot.Person.Skill) <= 0) { pick = bot; break; }
        Sniper = pick.Id;
    }

    /// <summary>The bot steps on the ground with empty hands.</summary>
    public void Land(RoyaleBot bot, long now)
    {
        bot.Falling = false; bot.Goal = null; bot.Act = BotAct.Idle; bot.Path = null;
        bot.NextThink = now + bot.Random.Range(400);
        Vector3 at = bot.Landing;
        PutDown(bot, at);
        bot.ActSince = now;
    }

    private void PutDown(RoyaleBot bot, Vector3 at)
    {
        for (float r = 0; r < 8; r += 0.75f)
            for (int n = 0; n < (r == 0 ? 1 : 8); n++)
            {
                float x = at.X + MathF.Sin(n * MathF.PI / 4) * r, z = at.Z + MathF.Cos(n * MathF.PI / 4) * r;
                if (_map.Floor(x, z, at.Y) is not float y) continue;
                bot.FloorY = y; bot.Body.Move(new(x, y, z), bot.Look);
                return;
            }
        bot.FloorY = _map.Terrain(at.X, at.Z) ?? at.Y;
        bot.Body.Move(at with { Y = bot.FloorY }, bot.Look);
    }

    // ---- the tick ------------------------------------------------------------------------------

    /// <summary>Advances everything on the ground. Cameras are places a spectator looks from.</summary>
    public IReadOnlyList<BotEvent> Tick(long now, IReadOnlyList<BotHuman> humans, BotGas gas, IReadOnlyList<Vector3>? cameras = null)
    {
        _clock.Restart();
        float dt = _last == 0 ? 0.1f : Math.Clamp((now - _last) / 1000f, 0.01f, 0.4f);
        _now = now; _last = now; _humans = humans; _gas = gas; _pathsLeft = 4;
        _events.Clear();
        foreach (var cell in _cells.Values) cell.Clear();
        foreach (var bot in _bots) if (bot.Body.IsAlive && !bot.Falling) CellAt(bot.Position).Add(bot);
        foreach (var human in humans)
            if (human.InVehicle && human.Velocity.Length() > 3) _noises.Add((human.Position, 130, human.Id, human.Team, false));
            else if (!human.Crouched && human.Velocity.Length() > 2) _noises.Add((human.Position, 26 * human.ShoeNoise, human.Id, human.Team, false));

        if (_turn++ % 5 == 0) SortDetail(cameras);
        Explosions();
        RunOver();
        int start = _bots.Count == 0 ? 0 : _turn * 7 % _bots.Count;
        for (int n = 0; n < _bots.Count; n++)
        {
            var bot = _bots[(start + n) % _bots.Count];
            if (!bot.Body.IsAlive || bot.Falling) continue;
            if (bot.Ride is not null)
            {
                Upkeep(bot);
                if (bot.Body.IsAlive) Drive(bot, dt);
            }
            else if (bot.Guest != 0)
            {
                Upkeep(bot);
                if (bot.Body.IsAlive) SitAlong(bot);
            }
            else if (bot.Awake)
            {
                // Over budget: he keeps moving and shooting, and thinks on the next tick instead.
                bool late = _clock.Elapsed.TotalMilliseconds > _rules.TickBudgetMs;
                Full(bot, dt, late);
            }
            else
            {
                bot.Debt += dt;
                if (bot.Debt >= 1 && (_turn + n) % 10 == 0 || bot.Debt > 2.5) { Distant(bot, (float)bot.Debt); bot.Debt = 0; }
            }
        }
        _noises.Clear();
        foreach (var bot in _bots) if (bot.Ride is { Speed: > 2 } && bot.Body.IsAlive) _noises.Add((bot.Position, 130, bot.Id, bot.Team, false));
        foreach (var bot in _shotThisTick) _noises.Add((bot.Position, bot.Arm.Kind == ArmKind.Bow ? 25 : 260, bot.Id, bot.Team, true));
        foreach (var (at, id, team) in _heardShots) _noises.Add((at, 260, id, team, true));
        _shotThisTick.Clear(); _heardShots.Clear();
        LastTickMs = _clock.Elapsed.TotalMilliseconds;
        return _events;
    }

    private readonly List<RoyaleBot> _shotThisTick = [];
    private readonly List<(Vector3 At, ulong Id, ulong Team)> _heardShots = [];
    /// <summary>A real player fired: everyone near enough turns his head.</summary>
    public void HearShot(Vector3 at, ulong id, ulong team) => _heardShots.Add((at, id, team));

    private List<RoyaleBot> CellAt(Vector3 at)
    {
        var key = ((int)MathF.Floor(at.X / 64), (int)MathF.Floor(at.Z / 64));
        if (!_cells.TryGetValue(key, out var list)) _cells.Add(key, list = []);
        return list;
    }

    private IEnumerable<RoyaleBot> Around(Vector3 at, float radius)
    {
        int x0 = (int)MathF.Floor((at.X - radius) / 64), x1 = (int)MathF.Floor((at.X + radius) / 64);
        int z0 = (int)MathF.Floor((at.Z - radius) / 64), z1 = (int)MathF.Floor((at.Z + radius) / 64);
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
                if (_cells.TryGetValue((x, z), out var list))
                    foreach (var bot in list)
                        if (bot.Body.IsAlive && Vector3.DistanceSquared(bot.Position, at) <= radius * radius) yield return bot;
    }

    private void SortDetail(IReadOnlyList<Vector3>? cameras)
    {
        foreach (var bot in _bots)
        {
            if (!bot.Body.IsAlive || bot.Falling || bot.Ride is not null || bot.Guest != 0) continue;
            float near = float.MaxValue;
            foreach (var human in _humans) near = MathF.Min(near, BotGas.Flat(human.Position, bot.Position));
            if (cameras is not null) foreach (var eye in cameras) near = MathF.Min(near, BotGas.Flat(eye, bot.Position));
            bool awake = near < _rules.FullDetailMetres * (bot.Awake ? 1.15f : 1) || bot.AwakeUntil > _now;
            if (awake == bot.Awake) continue;
            bot.Awake = awake;
            bot.Path = null; bot.Debt = 0; bot.Ledge = null; bot.Cornered = 0;
            if (awake)
            {
                // He was carried along the open ground; give him a place to stand.
                PutDown(bot, bot.Position);
                bot.NextThink = _now + bot.Random.Range(500);
            }
            else { bot.Target = 0; bot.TargetVisible = false; bot.Crouched = false; bot.JumpMs = 0; }
        }
    }

    // ---- death, damage -------------------------------------------------------------------------

    /// <summary>The host applied a hit from a player to the bot's body.</summary>
    public void Hurt(RoyaleBot bot, ulong by, Vector3 from, long now)
    {
        bot.UnderFireMs = now; bot.HitBy = by; bot.HitFrom = from; bot.AwakeUntil = now + 15_000;
        bot.Bleed = Math.Min(3, bot.Bleed + 1);
        if (bot.Busy == 2) Interrupt(bot);
        if (bot.Body.Health < 3000) Say(bot, "help", 0.5f); else Say(bot, "hurt", 0.3f);
        // Being hit tells where it came from, roughly, but it does not give him eyes in the back.
        if (!bot.TargetVisible)
        {
            bot.Target = by; bot.LastSeenMs = now;
            bot.LastSeen = from + new Vector3(bot.Random.Bell(), 0, bot.Random.Bell()) * Vector3.Distance(from, bot.Position) * 0.12f;
            bot.NextThink = Math.Min(bot.NextThink, now + (long)(bot.Person.Reaction * 0.6f));
        }
    }

    /// <summary>Removes a dead bot from play; call it once, whoever killed him.</summary>
    public void Buried(RoyaleBot bot)
    {
        if (bot.DownedAt != 0) return;
        bot.DownedAt = _now == 0 ? 1 : _now;
        Alive--;
        if (bot.Ride is not null || bot.Guest != 0) { bot.Ride = null; bot.Guest = 0; Cars?.Leave(bot); }
        foreach (var list in _permits.Values) list.RemoveAll(p => p.Bot == bot.Id);
    }

    /// <summary>People talk now and then, not at every occasion, and each at his own rate.</summary>
    private void Say(RoyaleBot bot, string occasion, float chance)
    {
        if (!bot.Awake && bot.Ride is null || _now < bot.NextWord) return;
        if (!bot.Random.Chance(chance * (0.4f + bot.Person.Boldness))) return;
        bot.NextWord = _now + 9000 + bot.Random.Range(25_000);
        _events.Add(new(BotEventKind.Say, bot, bot.Position, Text: occasion));
    }

    private void Kill(RoyaleBot dead, RoyaleBot? killer, uint weapon, bool head)
    {
        Say(dead, "death", 0.6f);
        if (killer is not null) Say(killer, killer.Random.Chance(0.25f) ? "laugh" : "kill", 0.45f);
        dead.Body.LastWeaponItemId = weapon; dead.Body.LastHeadshot = head;
        if (killer is not null) killer.Kills++;
        Buried(dead);
        _events.Add(new(BotEventKind.Died, dead, dead.Position, killer?.Id ?? 0, weapon, head ? 1 : 0));
    }

    private void Strike(RoyaleBot attacker, RoyaleBot victim, uint item, int head, int body, float distance)
    {
        if (!victim.Body.IsAlive || victim.Team == attacker.Team) return;
        uint definition = RetailBalance.WeaponDefinitionIdFor(item);
        bool helmet = victim.HasHelmet, vest = victim.HasArmour, died = false, bleeds = false;
        for (int n = 0; n < head + body && !died; n++)
        {
            var hit = HitRule.Resolve(ref victim.Body.Armour, victim.Body.BodyArmourItemId, victim.Body.HelmetItemId, definition,
                n < head ? "HEAD" : "SPINE", distance, 2000);
            bleeds |= hit.Bleeds;
            died = hit.DamageUnits > 0 && victim.Body.Damage(hit.DamageUnits, _now);
        }
        if (helmet != victim.HasHelmet || vest != victim.HasArmour) { WearSpare(victim); _events.Add(new(BotEventKind.Dress, victim)); }
        if (died) { Kill(victim, attacker, item, head > 0); return; }
        float was = victim.Bleed;
        Hurt(victim, attacker.Id, attacker.Position, _now);
        if (!bleeds) victim.Bleed = was;
    }

    /// <summary>A broken helmet is replaced from the pack at the next quiet moment.</summary>
    private static void WearSpare(RoyaleBot bot) { if (!bot.HasHelmet) bot.Body.HelmetItemId = 0; if (!bot.HasArmour) bot.Body.BodyArmourItemId = 0; }

    private void Blast(Vector3 at, RoyaleBot by)
    {
        foreach (var bot in Around(at, 9).ToArray())
        {
            float d = Vector3.Distance(at, bot.Position);
            if (d > 8 || !_map.CanSee(at + Vector3.UnitY * 0.4f, bot.Position + Vector3.UnitY)) continue;
            if (bot.Team == by.Team && bot != by) continue;
            if (bot.Body.Damage((int)(9000 * (1 - d / 9)), _now)) Kill(bot, by == bot ? null : by, 65, false);
            else Hurt(bot, by.Id, by.Position, _now);
        }
    }

    private void Explosions()
    {
        for (int i = _thrown.Count - 1; i >= 0; i--)
        {
            var (at, due, by, smoke) = _thrown[i];
            if (_now < due) continue;
            _thrown.RemoveAt(i);
            if (smoke) { _smokes.Add((at, _now + 18_000)); _events.Add(new(BotEventKind.Smoke, by, at)); }
            else { _noises.Add((at, 300, by.Id, by.Team, true)); Blast(at, by); _events.Add(new(BotEventKind.Explode, by, at)); }
        }
        _smokes.RemoveAll(s => s.Until < _now);
    }

    private bool Smoked(Vector3 from, Vector3 to)
    {
        foreach (var (at, _) in _smokes)
        {
            Vector3 along = to - from;
            float t = Math.Clamp(Vector3.Dot(at - from, along) / MathF.Max(0.01f, along.LengthSquared()), 0, 1);
            if (Vector3.Distance(from + along * t, at) < 4.5f) return true;
        }
        return false;
    }

    private bool Sees(Vector3 from, Vector3 to) => _map.CanSee(from, to) && (_smokes.Count == 0 || !Smoked(from, to));

    // ---- people, whoever plays them --------------------------------------------------------------

    private readonly record struct Someone(ulong Id, ulong Team, Vector3 Position, Vector3 Velocity, bool Crouched, float Height,
        bool Real, bool Vulnerable, bool Shot, RoyaleBot? Bot);

    private bool Find(ulong id, out Someone who)
    {
        if (id != 0)
        {
            if (_byId.TryGetValue(id, out var bot))
            {
                who = Of(bot);
                return bot.Body.IsAlive && !bot.Falling;
            }
            foreach (var human in _humans)
                if (human.Id == id) { who = Of(human); return human.Vulnerable; }
        }
        who = default;
        return false;
    }

    private Someone Of(RoyaleBot b) => new(b.Id, b.Team, b.Position, b.Velocity, b.Crouched, b.Height, false, true, _now - b.NextShot < 1500 && b.NextShot != 0, b);
    private static Someone Of(in BotHuman h) => new(h.Id, h.Team, h.Position, h.Velocity, h.Crouched, h.Crouched ? 1.25f : 1.8f, true, h.Vulnerable, false, null);

    private static float Bearing(Vector3 from, Vector3 to) => MathF.Atan2(to.X - from.X, to.Z - from.Z);
    private static float Wrap(float a) => MathF.IEEERemainder(a, MathF.Tau);
    private static float Toward(float from, float to, float step) => Wrap(from + Math.Clamp(Wrap(to - from), -step, step));
}
