using Cranberry.Protocol;
using Cranberry.Zone.World;

namespace Cranberry.Zone.Combat;

/// <summary>Uses the existing August ordinary movement record and peer pose envelope.</summary>
public static class BotMovement
{
    public static byte[] Record(CombatBot bot, long nowMs) =>
        Record(bot.Body.Position, bot.Heading, bot.Speed, nowMs,
            // On ground, with movement input, and the sprint bit: the words real clients send (0x10401, 0x10405).
            bot.Speed <= 0.01f ? 0x0441u : bot.Sprinting ? 0x10405u : 0x10401u);

    /// <summary>One ordinary movement record: where a body stands, which way it faces (radians,
    /// atan2(x, z) like the player's own heading) and how fast it moves.</summary>
    public static byte[] Record(System.Numerics.Vector3 position, float heading, float speed, long nowMs, uint? posture = null,
        float? look = null, float pitch = 0)
    {
        using var w = new PacketWriter();
        w.WriteUInt16((ushort)(MovementFieldMask.Posture | MovementFieldMask.Position
            | MovementFieldMask.Orientation | MovementFieldMask.HorizontalSpeed | MovementFieldMask.Rotation));
        w.WriteUInt32(unchecked((uint)nowMs));
        w.WriteByte(0);
        ClientVarInt.Write(w, posture ?? (speed > 0.01f ? 0x0401u : 0x0441u));
        Signed(w, position.X * 100); Signed(w, position.Y * 100); Signed(w, position.Z * 100);
        w.WriteSingle(heading);
        Signed(w, speed * 10);
        // 0x200 is the native lookInfo (yaw, pitch, 0, 0), read after the speeds. Without it the head
        // keeps looking the way the spawn's initial pose said while the body turns to the heading.
        Signed(w, (look ?? heading) * 100); Signed(w, pitch * 100); Signed(w, 0); Signed(w, 0);
        return w.Written.ToArray();
    }

    /// <summary>
    /// A royale bot: the feet go along Heading, the look info names the way he aims. Both are fields every
    /// client record carries; a side step therefore keeps the course the viewer's client extrapolates.
    /// </summary>
    public static byte[] Record(Bots.RoyaleBot bot, long nowMs, System.Numerics.Vector3 position)
    {
        uint posture = bot.Speed <= 0.05f ? 0x0441u : bot.Sprinting ? 0x10405u : 0x10401u;
        if (bot.Crouched) posture |= Movement.MovementPostureBits.Mask(Movement.MovementPostureBits.Crouching);
        if (bot.Airborne) posture = posture & ~Movement.MovementPostureBits.Mask(Movement.MovementPostureBits.OnGround)
            | Movement.MovementPostureBits.Mask(Movement.MovementPostureBits.Airborne);
        // Standing still, the body faces the way he looks.
        float heading = bot.Speed <= 0.05f ? bot.Look : bot.Heading;
        return Record(position, heading, bot.Speed, nowMs, posture, bot.Look, bot.Pitch);
    }

    public static byte[] Packet(CombatBot bot, long nowMs) => PeerSpawnWriter.PlayerUpdatePosition(bot.Body.TransientId, Record(bot, nowMs));

    private static void Signed(PacketWriter w, float value)
    {
        int number = checked((int)MathF.Round(value));
        uint packed = (uint)Math.Abs(number) << 3 | (number < 0 ? 1u : 0u);
        int bytes = packed <= 0xff ? 1 : packed <= 0xffff ? 2 : packed <= 0xffffff ? 3 : 4;
        packed |= (uint)(bytes - 1) << 1;
        for (int i = 0; i < bytes; i++) w.WriteByte((byte)(packed >> (i * 8)));
    }
}
