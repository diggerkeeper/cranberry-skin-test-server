using System.Numerics;
using Cranberry.Zone.Vehicles;

namespace Cranberry.Zone;

public sealed partial class ZoneService
{
    /// <summary>
    /// The seat for someone who presses F at a vehicle of H1Z1 Asset Studio that has places of its own to get in: that of the
    /// closest place in reach which they face and which is free; -1 when there is none. <paramref name="seat"/> as it is for
    /// every other vehicle.
    /// </summary>
    internal static int SeatByDoor(MatchVehicle vehicle, Vector3 player, float? facing, int seat)
    {
        if (vehicle.Definition.Mod is not { Doors: { Length: > 0 } doors } mod) return seat;
        Quaternion turned = vehicle.LastRotation is Quaternion rotation && float.IsFinite(rotation.LengthSquared())
            ? rotation : Quaternion.CreateFromAxisAngle(Vector3.UnitY, vehicle.Yaw);
        float reach = mod.Reach is > 0f and < 1000f ? mod.Reach : 1.5f, best = float.MaxValue;
        int found = -1;
        for (int k = 0; k < doors.Length && k < vehicle.Definition.SeatCount; k++)
        {
            if (doors[k] is not { Length: >= 3 } at || vehicle.IsSeatOccupied(k)) continue;
            Vector3 door = vehicle.Position + Vector3.Transform(new Vector3(at[0], at[1], at[2]), turned);
            // Height counts little: a step, a slope, a cockpit above the ground.
            float away = MathF.Sqrt((door.X - player.X) * (door.X - player.X) + (door.Z - player.Z) * (door.Z - player.Z));
            if (away > reach || MathF.Abs(door.Y - player.Y) > reach + 3f || away >= best) continue;
            if (facing is float yaw && float.IsFinite(yaw))
            {
                // Towards the vehicle, not with the back to it.
                var towards = new Vector2(vehicle.Position.X - player.X, vehicle.Position.Z - player.Z);
                if (towards.Length() > 0.5f && Vector2.Dot(Vector2.Normalize(towards), new(MathF.Sin(yaw), MathF.Cos(yaw))) < 0f) continue;
            }
            best = away;
            found = k;
        }
        return found;
    }
}
