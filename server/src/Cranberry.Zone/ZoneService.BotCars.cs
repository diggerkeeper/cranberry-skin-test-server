using System.Numerics;
using Cranberry.Protocol;
using Cranberry.Transport;
using Cranberry.Zone.Bots;
using Cranberry.Zone.Vehicles;

namespace Cranberry.Zone;

/// <summary>Bots at the wheel of the match's own cars. The server moves such a car; everybody else is only shown it.</summary>
public sealed partial class ZoneService
{
    private sealed class RoyaleCars(ZoneService service, SharedLootMatch match) : IBotCars
    {
        public BotCar? Near(Vector3 at, float radius)
        {
            if (match.Fleet is not { } fleet) return null;
            MatchVehicle? best = null; float near = radius;
            foreach (var car in fleet.Vehicles)
            {
                float far = Vector3.Distance(car.Position, at);
                if (far >= near || !car.IsEmpty || car.OwnerGuid != 0 || car.CoastingOwnerGuid != 0 || car.UpsideDown || car.Definition.IsMod
                    || car.Definition.BaseId is not (1 or 2 or 3 or 5) || car.Health < fleet.Options.MaxHealth / 4 || car.Fuel <= 0) continue;
                near = far; best = car;
            }
            return best is null ? null : new(best.Guid, best.Position, best.Yaw);
        }

        public bool Enter(in BotCar car, RoyaleBot bot)
        {
            if (match.Fleet is not { } fleet || !fleet.TryGet(car.Id, out var known) || !known.IsEmpty || known.OwnerGuid != 0 || known.CoastingOwnerGuid != 0) return false;
            if (fleet.TryEnter(car.Id, bot.Id, known.Definition.DriverSeat.Index, Environment.TickCount64, out _, out _) != VehicleActionResult.Ok) return false;
            known.EngineOn = true;
            Tell(known, VehicleEngine.ServerIssued(known.Guid, true).WriteTo);
            return true;
        }

        public ulong Join(ulong human, RoyaleBot bot)
        {
            if (match.Fleet is not { } fleet || !fleet.TryGetForOccupant(human, out var car) || car.DriverGuid != human) return 0;
            int seat = car.FirstFreeSeat();
            // Refused within a second of the player's own entry; the bot simply tries again.
            if (seat < 0 || fleet.TryEnter(car.Guid, bot.Id, seat, Environment.TickCount64, out _, out _) != VehicleActionResult.Ok) return 0;
            Seats(car);
            return car.Guid;
        }

        public BotCar? Carried(RoyaleBot bot) => match.Fleet is { } fleet && fleet.TryGetForOccupant(bot.Id, out var car) && car.Health > 0 && car.DriverGuid != 0
            ? new(car.Guid, car.Position, car.Yaw) : null;

        public ulong Bring(Vector3 at, float yaw, ulong own)
        {
            if (match.Fleet is not { } fleet) return 0;
            // Neither the place it leaves nor the place it comes to may be within anybody's sight.
            const float unseen = 420;
            // What a player drove last is his: he finds it where he left it.
            var players = match.Members.Keys.Select(m => m.Guid).ToHashSet();
            var eyes = match.Members.Keys.Select(service.WorldStreamPosition).OfType<Vector3>().ToArray();
            if (eyes.Any(e => BotGas.Flat(e, at) < unseen)) return 0;
            MatchVehicle? best = null; float far = 700;
            foreach (var car in fleet.Vehicles)
                if ((best is null || best.Guid != own) && car.IsEmpty && car.OwnerGuid == 0 && car.CoastingOwnerGuid == 0 && !car.UpsideDown && !car.Definition.IsMod && car.Definition.BaseId is 1 or 2 or 3 or 5
                    && car.Fuel > 0 && !players.Contains(car.LastDriverGuid) && car.Health >= fleet.Options.MaxHealth / 2 && BotGas.Flat(car.Position, at) is var d && (d > far || car.Guid == own) && eyes.All(e => BotGas.Flat(e, car.Position) >= unseen)) { best = car; far = d; }
            if (best is null) return 0;
            best.SetPose(at, yaw);
            best.LastRotation = Quaternion.CreateFromYawPitchRoll(yaw, 0, 0);
            best.LastSpeed = 0; best.LastPoseMs = Environment.TickCount64; best.LastClientTime = unchecked((uint)Environment.TickCount64);
            Tell(best, VehiclePoseRelay.Parked(best).WriteTo);
            foreach (var viewer in match.Members.Keys) viewer.StreamedVehicles.InvalidateCandidates();
            return best.Guid;
        }

        /// <summary>The people in the car learn who sits where.</summary>
        private void Seats(MatchVehicle car)
        {
            foreach (var (viewer, link) in match.Members)
                if (link.State == ConnectionState.Open && car.SeatOf(viewer.Guid) >= 0) { service.PublishVehicleOccupants(link, viewer, car); break; }
        }

        public void Leave(RoyaleBot bot)
        {
            bool drove = match.Fleet is { } fleet && fleet.TryGetForOccupant(bot.Id, out var own) && own.DriverGuid == bot.Id;
            if (match.Fleet?.Evict(bot.Id) is not { } car) return;
            Seats(car);
            if (!drove) return;
            car.LastSpeed = 0; car.EngineOn = false;
            if (car.Health == 0) return;
            Tell(car, VehicleEngine.ServerIssued(car.Guid, false).WriteTo);
            Tell(car, VehiclePoseRelay.Parked(car).WriteTo);
            car.LastClientTime++;
        }

        public bool Drives(RoyaleBot bot) => match.Fleet is { } fleet && fleet.TryGetForOccupant(bot.Id, out var car) && car.DriverGuid == bot.Id && car.Health > 0;

        public bool Shared(RoyaleBot bot) => match.Fleet is { } fleet && fleet.TryGetForOccupant(bot.Id, out var car) && car.OccupantCount > 1;

        private void Tell(MatchVehicle car, Action<PacketWriter> write)
        {
            foreach (var (viewer, link) in match.Members)
                if (link.State == ConnectionState.Open && viewer.StreamedVehicles.IsSpawned(car.Guid)) service.SendTunnel(link, write);
        }
    }

    /// <summary>The simulated drives reach the cars, their passengers and the screens.</summary>
    private void DriveRoyaleCars(Royale world, SharedLootMatch match)
    {
        if (match.Fleet is not { } fleet) return;
        long now = Environment.TickCount64;
        foreach (var bot in world.Sim.Bots)
        {
            if (bot.Ride is not { } ride || !bot.Body.IsAlive || !fleet.TryGet(ride.Car, out var car)) continue;
            car.SetPose(ride.Position, ride.Yaw);
            car.LastRotation = Quaternion.CreateFromYawPitchRoll(ride.Yaw, ride.Pitch, ride.Roll);
            car.LastPoseMs = now; car.LastSpeed = ride.Speed;
            car.LastClientTime = unchecked((uint)now);
            var pose = VehiclePoseRelay.Driven(car, ride.Speed, ride.Steer);
            foreach (var (viewer, link) in match.Members)
            {
                if (link.State != ConnectionState.Open) continue;
                viewer.StreamedVehicles.InvalidateCandidates();
                if (viewer.StreamedVehicles.IsSpawned(car.Guid)) SendTunnel(link, pose.WriteTo);
                if (car.SeatOf(viewer.Guid) < 0) continue;
                // A team mate in the passenger seat goes along.
                viewer.Movement.PinPlayer(car.Position);
                if (viewer.Peer is { } peer) peer.Position = car.Position;
            }
        }
    }

    private static ulong CarOf(RoyaleBot bot) => bot.Ride?.Car ?? bot.Guest;

    /// <summary>Seats and unseats the bots a viewer sees, once he has both the bot and the car.</summary>
    private void SeatRiders(Royale world, GatewaySessionState viewer, SoeConnection link, HashSet<ulong> seen)
    {
        if (!world.Riders.TryGetValue(viewer, out var riders)) world.Riders.Add(viewer, riders = []);
        foreach (var (guid, car) in riders.ToArray())
        {
            if (seen.Contains(guid) && world.Sim.Find(guid) is { Body.IsAlive: true } bot && CarOf(bot) == car && viewer.StreamedVehicles.IsSpawned(car)) continue;
            riders.Remove(guid);
            link.ForgetLatest(guid);
            SendTunnel(link, w => new DismountResponse(guid, car).WriteTo(w));
        }
        foreach (ulong guid in seen)
        {
            if (riders.ContainsKey(guid) || world.Sim.Find(guid) is not { Body.IsAlive: true } bot || CarOf(bot) is not (not 0 and var id) || !viewer.StreamedVehicles.IsSpawned(id)
                || viewer.Fleet?.TryGet(id, out var car) != true || car!.SeatOf(guid) is not (>= 0 and var seat)) continue;
            riders.Add(guid, id);
            link.ForgetLatest(guid);
            SendTunnel(link, new MountResponse(guid, id, (uint)seat, IsDriver: bot.Ride is null ? 0u : 1u).WriteTo);
        }
    }

    /// <summary>A car blew up with bots in it. The players in it are handled where the car explodes.</summary>
    private void WreckRoyaleRiders(GatewaySessionState state, Vector3 at, IReadOnlyCollection<ulong> evicted, ulong killer)
    {
        if (RoyaleOf(state) is not { } world || !_sharedLootMembership.TryGetValue(state, out ulong id)) return;
        foreach (var bot in world.Sim.Bots)
        {
            if (!bot.Body.IsAlive || bot.Falling) continue;
            uint damage = evicted.Contains(bot.Id) ? (uint)bot.Body.Health : _options.VehicleDamage.ExplosionDamageAt(Vector3.Distance(bot.Position, at));
            if (damage == 0) continue;
            if (bot.Body.Damage((int)damage, BotNow)) RoyaleBotFell(world, _sharedLootMatches[id], bot, killer, 0, false);
            else world.Sim.Hurt(bot, killer, at, BotNow);
        }
    }
}
