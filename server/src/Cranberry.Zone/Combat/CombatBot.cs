using System.Numerics;

namespace Cranberry.Zone.Combat;

public readonly record struct BotOpponent(ulong Guid, Vector3 Position);
public readonly record struct BotShot(ulong VictimGuid, Vector3 AimPoint, bool Hit);

/// <summary>Small, deterministic outdoor combat AI. Policy values are server test settings.</summary>
public sealed class CombatBot
{
    public const int MaximumPerMatch = 50;
    public const int TickMs = 100;
    public const int SpawnGraceMs = 5000;
    public const float DetectionMetres = 150;
    private readonly long _spawnReadyMs;
    private uint _random;
    private long _lastTickMs;
    private long _nextShotMs;
    private ulong _opponent;
    private int _burst;
    private int _rounds = 30;
    private long _legUntilMs;
    private float _legAngle;
    private float _side = 1;
    private int _leg;

    // The speeds this server gives a player's own body (MovementProfile), so a bot is as easy to lead.
    private const float WalkSpeed = 1.3f, RunSpeed = 4.3f, SprintSpeed = 6.03f;
    /// <summary>The run times 0.35, the captured weapon table's MOVEMENT_MODIFIER for a rifle's aimed fire mode.</summary>
    private const float AimSpeed = RunSpeed * 0.35f;
    private const float Acceleration = 14f, TurnRate = 9f, FiringMetres = 65f;
    /// <summary>How long before a shot the bot has stopped and raised its rifle.</summary>
    private const int AimMs = 1000;

    public CombatBot(PracticeTarget body, string difficulty, long nowMs)
    {
        Body = body;
        Difficulty = difficulty;
        _lastTickMs = nowMs;
        // Adjacent small seeds give xorshift strongly correlated opening rolls, and OR 1
        // aliases adjacent even/odd IDs. Mix the whole identity before generating any rolls.
        _random = SeedFor(body.WorldGuid);
        _side = (body.WorldGuid & 1) == 0 ? 1 : -1;
        _spawnReadyMs = nowMs + SpawnGraceMs;
        _nextShotMs = _spawnReadyMs;
    }

    public PracticeTarget Body { get; }
    public string Difficulty { get; }
    /// <summary>The way the feet go.</summary>
    public float Heading { get; private set; }
    /// <summary>The way the body faces: turned like a mouse turns it, never at once.</summary>
    public float Facing { get; private set; }
    private Bots.MouseTurn _mouse;
    private float TurnSpeed => Difficulty == "hard" ? 4.4f : Difficulty == "easy" ? 2.8f : 3.5f;
    public float Speed { get; private set; }
    /// <summary>Character.WeaponStance as real clients report it: 0 lowered, 1 ready, 2 aiming down the sights.</summary>
    public uint Stance { get; private set; }
    public bool Sprinting => Speed > RunSpeed + 0.2f;
    public int ShotsFired { get; private set; }
    public int Hits { get; private set; }
    public int Magazine => _rounds;
    public bool Reloading { get; private set; }
    public ulong Opponent => _opponent;

    public BotShot? Tick(long nowMs, IReadOnlyList<BotOpponent> opponents,
        Func<float, float, float?> ground, bool frozen, Bots.BotMap? map = null)
    {
        float dt = Math.Clamp((nowMs - _lastTickMs) / 1000f, 0, 0.2f);
        _lastTickMs = nowMs;
        if (!Body.IsAlive || frozen)
        {
            Speed = 0;
            _nextShotMs = Math.Max(_nextShotMs, nowMs + 1000);
            return null;
        }
        BotOpponent? nearest = null;
        float distance = DetectionMetres;
        foreach (var candidate in opponents)
        {
            float range = Vector3.Distance(Body.Position, candidate.Position);
            if (range < distance) { nearest = candidate; distance = range; }
        }
        if (nearest is not { } target)
        {
            _opponent = 0;
            Speed = 0;
            Stance = 0;
            return null;
        }
        if (_opponent != target.Guid)
        {
            _opponent = target.Guid;
            int reactionMs = Difficulty == "hard" ? 450 : Difficulty == "easy" ? 1400 : 900;
            int staggerMs = (int)(RandomUnit() * 600);
            // Keep spawn/reload deadlines even if a target changes. Add the reaction and
            // stagger after the preparation period, so the whole group cannot fire at expiry.
            _nextShotMs = Math.Max(_nextShotMs, Math.Max(nowMs, _spawnReadyMs) + reactionMs + staggerMs);
        }
        Vector3 delta = target.Position - Body.Position;
        float toTarget = MathF.Atan2(delta.X, delta.Z);
        bool sight = HasTerrainSight(Body.Position + Vector3.UnitY * 1.5f, target.Position + Vector3.UnitY, ground)
            && (map is null || map.CanSee(Body.Position + Vector3.UnitY * 1.5f, target.Position + Vector3.UnitY));

        // Run, stop, aim, fire. The client carries another character on along its heading between two
        // records, so a body that slid sideways while facing its opponent was pulled back ten times a
        // second. A bot therefore always moves the way it faces, and slows to the aimed walk to shoot.
        bool inRange = distance <= FiringMetres && sight;
        bool aiming = inRange && nowMs >= _spawnReadyMs && nowMs >= _nextShotMs - AimMs;
        if (aiming)
        {
            _legUntilMs = 0;
            Facing = _mouse.Step(Facing, toTarget, dt, TurnSpeed, 18, 7);
            Heading = Speed < 0.3f ? toTarget : Turn(Heading, toTarget, TurnRate * dt);
            // Press on slowly behind the sights, and stand once the range is comfortable.
            bool facing = MathF.Abs(MathF.IEEERemainder(toTarget - Facing, MathF.Tau)) < 0.12f;
            Speed = Approach(Speed, facing && distance > 16 ? AimSpeed : 0, Acceleration * 2 * dt);
        }
        else
        {
            if (nowMs >= _legUntilMs)
            {
                // A new leg: close in, circle, or make room, never the same line twice running.
                _side = -_side;
                float sway = 0.75f + (_leg++ % 3) * 0.12f;
                _legAngle = _side * (distance > 45 ? 0.15f : distance > 28 ? 0.7f * sway : distance > 10 ? 1.5f * sway : 2.3f);
                _legUntilMs = nowMs + 1200 + (_leg * 7 + (long)(Body.WorldGuid & 7)) % 5 * 220;
            }
            float wanted = toTarget + _legAngle;
            Heading = Speed < 0.3f ? wanted : Turn(Heading, wanted, TurnRate * dt);
            // In sight he keeps his face to the opponent and side-steps; a long run is run forwards.
            bool runs = distance > 50 || !sight || MathF.Abs(MathF.IEEERemainder(wanted - toTarget, MathF.Tau)) > 1.8f && Reloading;
            Facing = _mouse.Step(Facing, runs ? wanted : toTarget, dt, TurnSpeed, 14, 5);
            float aside = MathF.Abs(MathF.IEEERemainder(Heading - Facing, MathF.Tau));
            // Slow through a sharp turn, sprint only in a straight line with ground to cover.
            float off = MathF.Abs(MathF.IEEERemainder(wanted - Heading, MathF.Tau));
            float top = off > 0.9f ? WalkSpeed : aside > 1.9f ? RunSpeed * 0.5f : runs && aside < 0.8f ? SprintSpeed : RunSpeed;
            Speed = Approach(Speed, top, Acceleration * dt);
        }
        Stance = aiming ? 2u : Speed > RunSpeed + 0.2f ? 0u : 1u;

        if (Speed > 0)
        {
            Vector3 next = Body.Position + new Vector3(MathF.Sin(Heading), 0, MathF.Cos(Heading)) * (Speed * dt);
            bool stepped = map is null ? TryGroundedStep(Body.Position, ref next, ground)
                : map.CanWalk(Body.Position, next, out next) || map.CanHop(Body.Position, next, out next);
            if (!stepped)
            {
                next = Body.Position;
                Speed = 0;
                _legUntilMs = 0;        // blocked: leave on the other side
            }
            Body.Move(next, Facing);
        }
        else Body.Move(Body.Position, Facing);

        if (!aiming || nowMs < _nextShotMs || Speed > AimSpeed + 0.01f
            || MathF.Abs(MathF.IEEERemainder(toTarget - Facing, MathF.Tau)) > 0.12f) return null;
        Vector3 forward = new(MathF.Sin(toTarget), 0, MathF.Cos(toTarget));
        if (Reloading) { Reloading = false; _rounds = 30; }
        _rounds--;
        ShotsFired++;
        if (_rounds == 0) { Reloading = true; _nextShotMs = nowMs + 2500; }
        else _nextShotMs = nowMs + (++_burst % 3 == 0 ? 2100 : 250);
        float chance = Difficulty == "easy" ? 0.18f : Difficulty == "hard" ? 0.65f : 0.35f;
        chance *= Math.Clamp(35f / Math.Max(1, distance), 0.4f, 1f);
        bool hit = RandomUnit() < chance;
        if (hit) Hits++;
        Vector3 aim = target.Position + Vector3.UnitY;
        if (!hit) aim += new Vector3(forward.Z * 2.5f, 0.5f, -forward.X * 2.5f);
        return new(target.Guid, aim, hit);
    }

    private static float Approach(float value, float goal, float step) =>
        value < goal ? MathF.Min(goal, value + step) : MathF.Max(goal, value - step);

    private static float Turn(float from, float to, float step)
    {
        float turn = MathF.IEEERemainder(to - from, MathF.Tau);
        return MathF.IEEERemainder(from + Math.Clamp(turn, -step, step), MathF.Tau);
    }

    public static bool HasTerrainSight(Vector3 from, Vector3 to, Func<float, float, float?> ground)
    {
        int steps = Math.Max(1, (int)MathF.Ceiling(Vector3.Distance(from, to) / 2));
        for (int i = 1; i < steps; i++)
        {
            Vector3 at = Vector3.Lerp(from, to, i / (float)steps);
            if (ground(at.X, at.Z) is not float height || height > at.Y) return false;
        }
        return true;
    }

    private static bool TryGroundedStep(Vector3 origin, ref Vector3 next, Func<float, float, float?> ground)
    {
        if (ground(next.X, next.Z) is not float height || !float.IsFinite(height)
            || MathF.Abs(height - origin.Y) > Math.Max(0.6f, Vector3.Distance(origin, next) * 1.5f)) return false;
        next.Y = height;
        return true;
    }

    private float RandomUnit()
    {
        _random ^= _random << 13; _random ^= _random >> 17; _random ^= _random << 5;
        return (_random & 0xffffff) / 16777216f;
    }

    private static uint SeedFor(ulong identity)
    {
        unchecked
        {
            ulong mixed = identity + 0x9e3779b97f4a7c15UL;
            mixed = (mixed ^ (mixed >> 30)) * 0xbf58476d1ce4e5b9UL;
            mixed = (mixed ^ (mixed >> 27)) * 0x94d049bb133111ebUL;
            mixed ^= mixed >> 31;
            uint seed = (uint)(mixed ^ (mixed >> 32));
            return seed == 0 ? 0xa341316cU : seed;
        }
    }
}
