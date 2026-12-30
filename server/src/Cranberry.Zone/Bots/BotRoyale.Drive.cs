using System.Numerics;

namespace Cranberry.Zone.Bots;

/// <summary>A car as the bots know it. The host keeps the real one.</summary>
public readonly record struct BotCar(ulong Id, Vector3 Position, float Yaw);

public interface IBotCars
{
    /// <summary>The nearest car nobody sits in, that still runs.</summary>
    BotCar? Near(Vector3 at, float radius);
    bool Enter(in BotCar car, RoyaleBot bot);
    void Leave(RoyaleBot bot);
    /// <summary>False once the car is wrecked, or somebody else drives it.</summary>
    bool Drives(RoyaleBot bot);
    /// <summary>Takes a free seat in the car a real player of his squad drives; the car's id, or 0.</summary>
    ulong Join(ulong human, RoyaleBot bot) => 0;
    /// <summary>Where that car is, while the player still drives it.</summary>
    BotCar? Carried(RoyaleBot bot) => null;
    /// <summary>Somebody nobody sees has come here by car: his own, when it still stands idle where nobody sees it, or one of the idle
    /// cars far away now stands at this place. The car's id, or 0.</summary>
    ulong Bring(Vector3 at, float yaw, ulong own) => 0;
    /// <summary>True while a real player sits in it too.</summary>
    bool Shared(RoyaleBot bot) => false;
}

/// <summary>One drive: the car's place and motion, and the road ahead.</summary>
public sealed class BotRide
{
    public required ulong Car { get; init; }
    public Vector3 Position { get; internal set; }
    public float Yaw { get; internal set; }
    public float Pitch { get; internal set; }
    public float Roll { get; internal set; }
    public float Speed { get; internal set; }
    public float Steer { get; internal set; }
    internal Task<List<Vector3>?>? Search;
    internal List<Vector3>? Route;
    internal int At;
    internal Vector3 Goal;
    internal long Since, SlowSince;
    internal float Aside, Wheel;
    internal long BlockedSince, ReverseUntil, Touched, GoneOn;
    internal int Reached, Tries, Asked;
    /// <summary>How high the car's own origin stands over the ground.</summary>
    internal const float Stand = 0.1f;
}

public sealed partial class BotRoyale
{
    public IBotCars? Cars { get; init; }
    public BotGround? Ground4 { get; init; }
    /// <summary>The structures alone, for searching a way on another thread.</summary>
    public BotStructures? Walls { get; init; }
    /// <summary>Tests search on the spot; a server away from its listener thread.</summary>
    public bool SearchInline { get; init; }
    public int Drives { get; private set; }

    /// <summary>In the first minutes few people take a car. Later nearly everybody left has one.</summary>
    public bool Driver(RoyaleBot bot) => bot.StyleShift * 7919 % 1 < (_rules.Drivers <= 0 ? 0 : Math.Max(_rules.Drivers, _gas.Phase switch { 0 => 0, 1 => _gas.SecondsLeft > 0 ? 0.1 : 0.3, 2 => 0.5, 3 => 0.75, _ => 0.92 }));

    /// <summary>A car near by, a road to it, and somewhere to go that is worth it.</summary>
    private bool WantsCar(RoyaleBot bot, out BotCar car)
    {
        car = default;
        if (Cars is null || Ground4 is null || bot.Ride is not null || _now < bot.NextDrive || bot.Falling) return false;
        bot.NextDrive = _now + 4000;
        if (_gas.Phase >= 7 || Ground4.ToRoad(bot.Position.X, bot.Position.Z) > 120) return false;
        if (Cars.Near(bot.Position, _gas.Phase >= 2 ? 170 : 70) is not { } found || _nowhere.Contains(found.Id) || Ground4.ToRoad(found.Position.X, found.Position.Z) > CarReach) return false;
        if (Destination(bot) is not { } goal || BotGas.Flat(goal, bot.Position) < Far) return false;
        bot.DriveTo = goal; car = found;
        return true;
    }

    /// <summary>How far from the road a car may stand. Later on people fetch it from a yard as well.</summary>
    private float CarReach => _gas.Phase >= 2 ? 45 : BotGround.Verge;

    /// <summary>A car to walk to, for somebody nobody sees.</summary>
    private BotCar? Wheels(RoyaleBot bot) => Cars?.Near(bot.Position, 600) is { } car && !_nowhere.Contains(car.Id) && BotGas.Flat(car.Position, bot.Position) > 50
        && Ground4 is { } ground && ground.ToRoad(car.Position.X, car.Position.Z) <= CarReach ? car : null;

    /// <summary>From the second ring on people arrive by car, also where there is no road for the simulation to follow.</summary>
    private void Arrive(RoyaleBot bot)
    {
        if (_gas.Phase < 2 || _now < bot.NextBring || !bot.Outfitted || Cars is null || !Driver(bot)) return;
        if (Cars.Near(bot.Position, 60) is not null) return;
        bot.NextBring = _now + 5000;
        for (int n = 0; n < 5; n++)
        {
            float a = bot.Random.Unit() * MathF.Tau, r = bot.Random.Between(4, 35), yaw = bot.Random.Unit() * MathF.Tau;
            float x = bot.Position.X + MathF.Sin(a) * r, z = bot.Position.Z + MathF.Cos(a) * r;
            if (_map.Terrain(x, z) is not float y || Ground4?.Water(x, z) is not null) continue;
            Vector3 at = new(x, y, z), ahead = new(MathF.Sin(yaw) * 2.4f, 0, MathF.Cos(yaw) * 2.4f), side = new(ahead.Z * 0.45f, 0, -ahead.X * 0.45f);
            bool level = true;
            foreach (var corner in (ReadOnlySpan<Vector3>)[ahead + side, ahead - side, side - ahead, -ahead - side])
                if (_map.Terrain(x + corner.X, z + corner.Z) is not float edge || MathF.Abs(edge - y) > 0.9f
                    || Walls is { } walls && walls.Blocks(at + new Vector3(0, 0.8f, 0), at + corner + new Vector3(0, 0.8f, 0), body: true)) { level = false; break; }
            if (!level || Walls is { } roof && roof.Blocks(at + new Vector3(0, 30, 0), at + new Vector3(0, 0.6f, 0), body: true)) continue;
            if (Cars.Bring(at + new Vector3(0, BotRide.Stand, 0), yaw, bot.OwnCar) is var car and not 0) { bot.OwnCar = car; bot.NextBring = _now + 12_000; }
            return;
        }
    }

    /// <summary>A way worth a car. The rings get small, and people still drive.</summary>
    private float Far => _gas.Phase >= 4 ? 90 : 220;

    /// <summary>Into the ring when it is away, otherwise somewhere else in it; always at a road.</summary>
    private Vector3? Destination(RoyaleBot bot)
    {
        for (int n = 0; n < 6; n++)
        {
            Vector3 at;
            if (_gas.NextRadius < 1e6f)
            {
                float angle = bot.Random.Unit() * MathF.Tau, r = _gas.NextRadius * MathF.Sqrt(bot.Random.Unit()) * 0.85f;
                at = _gas.NextCentre + new Vector3(MathF.Sin(angle) * r, 0, MathF.Cos(angle) * r);
            }
            else
            {
                float angle = bot.Random.Unit() * MathF.Tau, r = bot.Random.Between(300, 900);
                at = bot.Position + new Vector3(MathF.Sin(angle) * r, 0, MathF.Cos(angle) * r);
            }
            if (Ground4!.NearestRoad(at, 200) is { } road && BotGas.Flat(road, bot.Position) is var way && way > Far && way < 2600
                && (_gas.NextRadius > 1e6f || BotGas.Flat(road, _gas.NextCentre) < _gas.NextRadius)) return road;
        }
        return null;
    }

    /// <summary>Gets in; the car goes as soon as the way is known.</summary>
    internal bool Board(RoyaleBot bot, in BotCar car)
    {
        if (Cars is null || Ground4 is null || !Cars.Enter(car, bot)) return false;
        if (bot.Busy != 0) Interrupt(bot);
        bot.Crouched = false; bot.JumpMs = 0; bot.Speed = 0; bot.Path = null;
        var ride = new BotRide { Car = car.Id, Position = car.Position, Yaw = car.Yaw, Goal = bot.DriveTo, Since = _now, SlowSince = _now };
        FindWay(ride);
        bot.Ride = ride; bot.Act = BotAct.Drive; bot.Goal = null; bot.Wanted = null;
        bot.OwnCar = car.Id;
        Drives++;
        return true;
    }

    /// <summary>Places where cars got stuck in this match; nobody plans through them again.</summary>
    private readonly HashSet<int> _shut = [];
    /// <summary>Cars no road leads away from; nobody walks to them again.</summary>
    private readonly HashSet<ulong> _nowhere = [];

    private void FindWay(BotRide ride)
    {
        Vector3 from = ride.Position, to = ride.Goal;
        HashSet<int> shut = [.. _shut];
        shut.Remove(BotGround.Cell(from.X, from.Z));
        var ground = Ground4!; var map = _map;
        Func<Vector3, Vector3, bool>? clear = Walls is { } walls ? (a, b) => !walls.Blocks(a, b, body: true, wheels: true) : null;
        ride.Search = SearchInline ? Task.FromResult(ground.Route(from, to, map.Terrain, clear, shut)) : Task.Run(() => ground.Route(from, to, map.Terrain, clear, shut));
        ride.Route = null; ride.Reached = 0; ride.GoneOn = 0;
    }

    /// <summary>True when there is no way, or it is more than twice as long as the crow flies.</summary>
    private static bool Roundabout(BotRide ride) => ride.Route is not { } way || way.Count * 4.4f > 2.2f * BotGas.Flat(ride.Position, ride.Goal) + 300;

    private void Alight(RoyaleBot bot, bool tell = true)
    {
        if (bot.Ride is not { } ride) return;
        bot.Ride = null; bot.NextDrive = _now + 20_000 + bot.Random.Range(20_000);
        if (tell) Cars?.Leave(bot);
        // Out on the driver's side, or wherever there is room.
        Vector3 left = new(-MathF.Cos(ride.Yaw), 0, MathF.Sin(ride.Yaw));
        bot.Look = bot.Heading = ride.Yaw; bot.Speed = 0; bot.Velocity = default;
        PutDown(bot, ride.Position + left * 1.9f);
        bot.Act = BotAct.Idle; bot.Goal = null; bot.NextThink = _now + 400;
        bot.ReadyToShoot = Math.Max(bot.ReadyToShoot, _now + 900);
    }

    /// <summary>The player of his squad waits in a car near by: get in.</summary>
    private bool GetIn(RoyaleBot bot)
    {
        if (Cars is null || _now < bot.NextDrive) return false;
        foreach (var human in _humans)
        {
            if (human.Team != bot.Team || !human.InVehicle || BotGas.Flat(human.Position, bot.Position) > 6 || human.Velocity.Length() > 4) continue;
            bot.NextDrive = _now + 1500;
            if (Cars.Join(human.Id, bot) is not (not 0 and var car)) return false;
            if (bot.Busy != 0) Interrupt(bot);
            bot.Guest = car; bot.Crouched = false; bot.JumpMs = 0; bot.Speed = 0; bot.Path = null; bot.Goal = null;
            return true;
        }
        return false;
    }

    private void SitAlong(RoyaleBot bot)
    {
        if (Cars?.Carried(bot) is { } car)
        {
            bot.Velocity = default; bot.FloorY = car.Position.Y; bot.Look = bot.Heading = car.Yaw;
            bot.Body.Move(car.Position + new Vector3(0, 0.35f, 0), car.Yaw);
            return;
        }
        bot.Guest = 0; bot.NextDrive = _now + 2500; bot.NextThink = _now + 300; bot.Act = BotAct.Idle;
        Cars?.Leave(bot);
        PutDown(bot, bot.Position + new Vector3(MathF.Cos(bot.Look), 0, -MathF.Sin(bot.Look)) * 2);
    }

    private void Drive(RoyaleBot bot, float dt)
    {
        var ride = bot.Ride!;
        if (Cars is null || !Cars.Drives(bot)) { Alight(bot, tell: false); return; }
        float before = ride.Yaw;
        if (ride.Search is { IsCompleted: true } search)
        {
            ride.Search = null;
            ride.Route = search.IsCompletedSuccessfully ? search.Result : null; ride.At = 0;
            // No road there, or one that goes round half the map: somewhere else then. The car waits meanwhile.
            if (Roundabout(ride))
            {
                if (ride.Asked++ < 3 && ride.Tries == 0 && Destination(bot) is { } other) { bot.DriveTo = ride.Goal = other; FindWay(ride); return; }
                if (ride.Route is null) { if (ride.Tries == 0) _nowhere.Add(ride.Car); bot.NextDrive = _now + 60_000; Alight(bot); return; }
            }
        }
        float want = 0, bend = 0;
        if (ride.Route is { } route)
        {
            while (ride.At < route.Count - 1 && BotGas.Flat(route[ride.At], ride.Position) < 6 + ride.Speed * 0.55f) ride.At++;
            Vector3 aim = route[ride.At];
            float off = Wrap(Bearing(ride.Position, aim) - ride.Yaw);
            // Something stands on the road: round it, slower, on the side that costs least.
            float toward = Math.Clamp(off, -0.5f, 0.5f);
            bool blocked = Obstructed(ride, toward, out float room);
            float aside = 0;
            if (blocked)
                foreach (float turned in (ReadOnlySpan<float>)[0.2f, -0.2f, 0.42f, -0.42f, 0.7f, -0.7f, 1, -1])
                    if (!Obstructed(ride, toward + turned, out _)) { aside = turned; break; }
            ride.Aside = aside != 0 ? aside : ride.Aside * 0.85f;
            if (!blocked) ride.BlockedSince = 0; else if (ride.BlockedSince == 0) ride.BlockedSince = _now;
            bend = Math.Clamp(off + ride.Aside, -0.65f, 0.65f);
            float top = (13 + 8 * bot.Person.Boldness) * (Ground4!.Road(ride.Position.X, ride.Position.Z) ? 1 : 0.55f);
            // Brake for the bend ahead and for the end of the way.
            int far = Math.Min(route.Count - 1, ride.At + 6);
            float curve = far > ride.At + 1 ? MathF.Abs(Wrap(Bearing(route[ride.At], route[far]) - Bearing(ride.Position, aim))) : 0;
            top = MathF.Min(top, 21 / (1 + 2.6f * curve + 1.8f * MathF.Abs(off)));
            float left = (route.Count - 1 - ride.At) * 4 + BotGas.Flat(aim, ride.Position);
            top = MathF.Min(top, 3 + left * 0.45f);
            want = blocked ? MathF.Min(top, aside != 0 ? 5 : room < 3 ? 0 : 2.5f) : top;
            if (MathF.Abs(off) > 1.4f) want = MathF.Min(want, 4);
            // Nose against it: back out with the wheel the other way.
            if (ride.Speed < 0.8f && _now > ride.ReverseUntil + 1200 && (blocked && _now - ride.BlockedSince > 1200 || ride.Touched != 0 && _now - ride.Touched < 300))
            { ride.ReverseUntil = _now + 1500 + bot.Random.Range(900); ride.Wheel = bend > 0.03f ? -0.6f : bend < -0.03f ? 0.6f : bot.Random.Chance(0.5f) ? 0.6f : -0.6f; }
            if (ride.At > ride.Reached || ride.GoneOn == 0) { ride.Reached = ride.At; ride.GoneOn = _now; }
            if (_now - ride.GoneOn > 9000)
            {
                if (++ride.Tries > 4) { bot.NextDrive = _now + 45_000; Alight(bot); return; }
                // Not through here: what is ahead is shut, and the way is searched again.
                for (int n = ride.At; n <= Math.Min(route.Count - 2, ride.At + 1); n++) _shut.Add(BotGround.Cell(route[n].X, route[n].Z));
                Vector3 bonnet = ride.Position + new Vector3(MathF.Sin(ride.Yaw), 0, MathF.Cos(ride.Yaw)) * 4;
                _shut.Add(BotGround.Cell(bonnet.X, bonnet.Z));
                FindWay(ride);
                ride.SlowSince = _now;     // the new way gets its own time
                return;
            }
            if (left < 9 || BotGas.Flat(ride.Position, ride.Goal) < 9) { if (ride.Speed < 3) { Alight(bot); return; } want = 0; }
        }
        // People get out when they are shot at and the car is slow, when the car is not only theirs, or when they are stuck.
        if (MathF.Abs(ride.Speed) > 2) ride.SlowSince = _now;
        if (Cars.Shared(bot) && bot.Team != 0 && !_humans.Any(h => h.Team == bot.Team && h.InVehicle && BotGas.Flat(h.Position, ride.Position) < 5)) { want = 0; if (ride.Speed < 3) { Alight(bot); return; } }
        if (_now - ride.SlowSince > 14_000) { bot.NextDrive = _now + 45_000; Alight(bot); return; }

        if (_now < ride.ReverseUntil) { want = -3; bend = ride.Wheel; }
        ride.Speed = ride.Speed < want ? MathF.Min(want, ride.Speed + 5.5f * dt) : MathF.Max(want, ride.Speed - 10 * dt);
        ride.Steer += Math.Clamp(bend - ride.Steer, -2.2f * dt, 2.2f * dt);
        // A turning circle of about seven metres; faster means wider.
        float turn = MathF.Min(MathF.Abs(ride.Speed) / 7, 9 / MathF.Max(MathF.Abs(ride.Speed), 1)) * Math.Clamp(ride.Steer * 2.2f, -1, 1);
        // Backwards the same wheel turns the nose the other way.
        ride.Yaw = Wrap(ride.Yaw + (ride.Speed < 0 ? -turn : turn) * dt);
        Vector3 ahead = new(MathF.Sin(ride.Yaw), 0, MathF.Cos(ride.Yaw)), side = new(ahead.Z, 0, -ahead.X);
        float front = ride.Speed >= 0 ? 2.1f : -2.1f;
        for (int s = -1; s <= 1; s += 2)
        {
            Vector3 a = ride.Position + side * (s * 0.85f), b = a + ahead * (front + ride.Speed * dt);
            a.Y = Under(a, ride.Position.Y) + 0.75f; b.Y = Under(b, ride.Position.Y) + 0.75f;
            if (!Open(a, b)) { ride.Speed = 0; if (_now >= ride.ReverseUntil) ride.Touched = _now; else ride.ReverseUntil = _now; break; }
        }
        Vector3 at = ride.Position + ahead * (ride.Speed * dt);
        float y = Under(at, ride.Position.Y), nose = Under(at + ahead * 1.6f, y), tail = Under(at - ahead * 1.6f, y);
        float right = Under(at + side * 0.9f, y), near = Under(at - side * 0.9f, y);
        float wantPitch = -MathF.Atan2(nose - tail, 3.2f), wantRoll = MathF.Atan2(right - near, 1.8f);
        ride.Pitch += (Math.Clamp(wantPitch, -0.6f, 0.6f) - ride.Pitch) * 0.5f;
        ride.Roll += (Math.Clamp(wantRoll, -0.5f, 0.5f) - ride.Roll) * 0.5f;
        float height = MathF.Max(y, (nose + tail) / 2) + BotRide.Stand;
        at.Y = ride.Position.Y + Math.Clamp(height - ride.Position.Y, -9 * dt, 9 * dt);
        ride.Position = at;
        bot.Velocity = ahead * ride.Speed; bot.Speed = 0; bot.FloorY = at.Y;
        bot.Look = bot.Heading = ride.Yaw;
        bot.Body.Move(at + new Vector3(0, 0.35f, 0), ride.Yaw);
    }

    /// <summary>What the wheels stand on: the road's surface, or else the ground. Never the roof of a wreck.</summary>
    private float Under(Vector3 at, float y) => Ground4!.Surface(at.X, at.Z) ?? _map.Terrain(at.X, at.Z) ?? y;

    /// <summary>Structures only: the ground under a road is not always where the road is.</summary>
    private bool Open(Vector3 from, Vector3 to) => Walls is { } walls ? !walls.Blocks(from, to, body: true, wheels: true) : _map.CanSee(from, to);

    /// <summary>A wall, a wreck or a barrier within the braking distance, on either side of the bonnet.</summary>
    private bool Obstructed(BotRide ride, float turn, out float room)
    {
        float yaw = ride.Yaw + turn, reach = 5 + ride.Speed * ride.Speed / 18;
        Vector3 ahead = new(MathF.Sin(yaw), 0, MathF.Cos(yaw)), side = new(ahead.Z, 0, -ahead.X);
        room = reach;
        for (int s = -1; s <= 1; s++)
        {
            Vector3 from = ride.Position + side * (s * 0.95f);
            from.Y = Under(from, ride.Position.Y) + 0.9f;
            Vector3 to = from + ahead * reach;
            to.Y = Under(to, ride.Position.Y) + 0.9f;
            if (Open(from, to)) continue;
            room = Open(from, Vector3.Lerp(from, to, 3 / reach)) ? 3 : 0;
            return true;
        }
        return false;
    }

    /// <summary>A real player drives through somebody.</summary>
    private void RunOver()
    {
        foreach (var human in _humans)
        {
            float speed = human.Velocity.Length();
            if (!human.InVehicle || speed < 6) continue;
            foreach (var bot in Around(human.Position, 4).ToArray())
            {
                if (bot.Ride is not null || MathF.Abs(bot.Position.Y - human.Position.Y) > 2.2f || _now < bot.HitByCar) continue;
                Vector3 to = bot.Position - human.Position, way = human.Velocity / speed;
                float along = to.X * way.X + to.Z * way.Z, beside = MathF.Abs(to.X * way.Z - to.Z * way.X);
                if (along is < -1 or > 3.4f || beside > 1.35f) continue;
                bot.HitByCar = _now + 1200;
                if (bot.Body.Damage((int)(speed * speed * 38), _now)) { Buried(bot); _events.Add(new(BotEventKind.Died, bot, bot.Position, human.Id)); continue; }
                Hurt(bot, human.Id, human.Position, _now);
            }
        }
    }
}
