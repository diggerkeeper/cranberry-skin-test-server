using System.Numerics;
using Cranberry.Transport;
using Cranberry.Zone.Vehicles;

namespace Cranberry.Zone;

public sealed partial class ZoneService
{
    /// <summary>From letting go of the body to setting it down upright: only long enough for the client to drop its own
    /// simulation. There is no roll in between; one that was streamed frame by frame did not always end on the wheels.</summary>
    internal const int VehicleRightingDurationMs = 80;
    /// <summary>Lying on its side on a slope counts as well: more than 60 degrees from upright.</summary>
    internal const float VehicleRightingUpDot = 0.5f;
    private readonly Dictionary<MatchVehicle, VehicleRightingMotion> _vehicleRightings = [];

    private sealed record VehicleRightingMotion(VehicleFleet Fleet, SharedLootMatch? SharedMatch,
        GatewaySessionState Initiator, SoeConnection Connection, int WorldGeneration,
        Vector3 Position, float Yaw, uint ClientTime, long StartedAtMs);

    private bool TryRightVehicle(SoeConnection connection, GatewaySessionState state,
        VehicleFleet fleet, MatchVehicle vehicle, VehicleEntrySource source)
    {
        long now = Environment.TickCount64;
        // All interaction sources and players must wait until the body stands.
        if (_vehicleRightings.ContainsKey(vehicle)) return true;
        // A single F press carries both interaction packets. Absorb its second half even if
        // the native physics update has already reported the vehicle upright.
        if (vehicle.LastRightingPlayer == state.Guid && vehicle.LastRightingMs != long.MinValue
            && now - vehicle.LastRightingMs < 1500) return true;
        if (source is not (VehicleEntrySource.InteractRequest or VehicleEntrySource.PlayerSelect)) return false;
        if (vehicle.LastRotation is not Quaternion rotation || VehicleFlipDetector.UpDot(rotation) > VehicleRightingUpDot) return false;
        if (state.DeathSent || state.Hitpoints == 0 || state.Match != MatchStep.InMatch
            || vehicle.Health == 0 || vehicle.OccupantCount != 0 || fleet.TryGetForOccupant(state.Guid, out _)
            || MathF.Abs(vehicle.LastSpeed) > 3f || !state.StreamedVehicles.IsStreamed(vehicle.Guid)
            || state.Movement.Player?.Position is not Vector3 position
            || Vector3.DistanceSquared(position, vehicle.Position) > 36f) return true;
        if (vehicle.LastRightingMs != long.MinValue && now - vehicle.LastRightingMs < 1500) return true;
        if (Post is null)
        {
            _log.Warn($"{connection} vehicles: righting needs the listener-thread dispatcher");
            return true;
        }

        // 70/0e alone never recovered the body; one 11/23 with the upright pose does. The simulation is
        // let go of first and handed back once the car stands.
        ulong previous = vehicle.CoastingOwnerGuid;
        if (previous != 0 && previous != state.Guid) TransferVehicleSimulation(state, vehicle, previous);
        if (previous == state.Guid) ReleaseVehicleSimulation(connection, state, vehicle, broadcastParked: false);
        vehicle.EndCoast();
        vehicle.LastSpeed = 0;
        vehicle.LastPoseMs = long.MinValue;
        vehicle.MovementVersion = unchecked((byte)(vehicle.MovementVersion + 1));
        vehicle.LastRightingPlayer = state.Guid;
        vehicle.LastRightingMs = now;
        vehicle.LastFlipPulseMs = vehicle.UpsideDownSinceMs = now;
        var shared = _sharedLootMembership.TryGetValue(state, out ulong matchId) ? _sharedLootMatches[matchId] : null;
        _vehicleRightings.Add(vehicle, new(fleet, shared, state, connection, state.WorldGeneration,
            vehicle.Position, vehicle.Yaw, vehicle.LastClientTime, now));
        // This one keeps orientation and position; it only establishes the new movement version.
        SendVehicleControlToViewers(connection, state, vehicle, VehicleManagedLocation.At(vehicle).WriteTo);
        ScheduleVehicleRighting(vehicle);
        _log.Info($"{connection} vehicles: setting {vehicle.Guid} upright");
        return true;
    }

    private void ScheduleVehicleRighting(MatchVehicle vehicle)
    {
        if (!Later(null, VehicleRightingDurationMs, () =>
        {
            if (AdvanceVehicleRighting(vehicle, Environment.TickCount64)) ScheduleVehicleRighting(vehicle);
        })) _vehicleRightings.Remove(vehicle);
    }

    // The timer and tests use the same step: true while it is not time yet.
    internal bool AdvanceVehicleRighting(MatchVehicle vehicle, long nowMs)
    {
        if (!_vehicleRightings.TryGetValue(vehicle, out var motion)) return false;
        KeyValuePair<GatewaySessionState, SoeConnection>[] members = motion.SharedMatch?.Members.ToArray()
            ?? [new(motion.Initiator, motion.Connection)];
        var viewers = members.Where(pair => pair.Value.State == ConnectionState.Open
            && ReferenceEquals(pair.Key.Fleet, motion.Fleet) && pair.Key.Match == MatchStep.InMatch
            && (motion.SharedMatch is not null || pair.Key.WorldGeneration == motion.WorldGeneration)).ToArray();
        if (vehicle.Health == 0 || vehicle.OccupantCount != 0
            || !motion.Fleet.TryGet(vehicle.Guid, out var current) || !ReferenceEquals(current, vehicle)
            || viewers.Length == 0)
        {
            _vehicleRightings.Remove(vehicle);
            return false;
        }
        if (nowMs - motion.StartedAtMs < VehicleRightingDurationMs) return true;
        var upright = Quaternion.CreateFromAxisAngle(Vector3.UnitY, motion.Yaw);
        vehicle.LastRotation = upright;
        // On the spot, a little above the ground: the wheels must not start inside it.
        vehicle.SetPose(motion.Position + Vector3.UnitY * 0.75f, motion.Yaw);
        vehicle.LastClientTime = unchecked(motion.ClientTime + VehicleRightingDurationMs);
        void Send(Action<Cranberry.Protocol.PacketWriter> write)
        {
            foreach (var (viewer, link) in viewers)
                if (viewer.StreamedVehicles.IsStreamed(vehicle.Guid)) SendTunnel(link, write);
        }
        Send(VehicleManagedLocation.At(vehicle).WriteTo);

        _vehicleRightings.Remove(vehicle);
        motion.Fleet.NoteAttitude(vehicle, upright, _options.VehicleDamage.UpsideDownDotThreshold);
        // Refresh the stale-UDP guard at handoff: a delayed timer must not shorten it.
        vehicle.LastRightingMs = nowMs;
        // The paired interaction was absorbed. A fresh F press can
        // now mount the upright car while the movement-version guard remains active.
        vehicle.LastRightingPlayer = 0;
        var parked = VehiclePoseRelay.Parked(vehicle);
        Send(parked.WriteTo);
        Send(parked.WriteTo);

        // Prefer the player who pressed F, but a remaining viewer can settle the body
        // if that player disconnected or left this match meanwhile.
        var simulator = viewers.OrderBy(pair => pair.Key != motion.Initiator).FirstOrDefault(pair =>
            !pair.Key.DeathSent && pair.Key.Hitpoints != 0 && pair.Key.StreamedVehicles.IsStreamed(vehicle.Guid));
        if (simulator.Key is not { } state || simulator.Value is not { } connection) return false;

        vehicle.CoastingOwnerGuid = state.Guid;
        vehicle.CoastStartedMs = nowMs;
        vehicle.CoastRestSinceMs = long.MinValue;
        state.Movement.RegisterManagedEntity(vehicle.TransientId, vehicle.Guid);
        SendTunnel(connection, CharacterManagedObject.Grant(vehicle.Guid, state.Guid).WriteTo);
        SendTunnel(connection, new ManagedObjectResponseControl(true, vehicle.Guid).WriteTo);
        _log.Info($"{connection} vehicles: {vehicle.Guid} stands upright; native physics settling");
        return false;
    }
}
