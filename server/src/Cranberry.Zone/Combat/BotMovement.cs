using Cranberry.Protocol;
using Cranberry.Zone.World;

namespace Cranberry.Zone.Combat;

/// <summary>Uses the existing August ordinary movement record and peer pose envelope.</summary>
public static class BotMovement
{
    public static byte[] Record(CombatBot bot, long nowMs) =>
        Record(bot.Body.Position, bot.Facing, bot.Speed, nowMs,
            // On ground, with movement input, and the sprint bit: the words real clients send (0x10401, 0x10405).
            Posture(bot.Speed > 0.01f, bot.Sprinting, false, WrapAngle(bot.Heading - bot.Facing)), travel: bot.Heading);

    /// <summary>
    /// One movement record. The client's own names for the fields (its MotionRecord printer, 1423391e0) and
    /// what it does with them (1423395e0, 142339720): 0x20 orientation is the way the body faces; 0x04, 0x08
    /// and 0x10 are the velocity as yaw and pitch relative to that facing, and its length; 0x200 is lookInfo.
    /// So a side step is facing plus 90 degrees in 0x04, never a turned body.
    /// </summary>
    public static byte[] Record(System.Numerics.Vector3 position, float facing, float speed, long nowMs, uint? posture = null,
        float? look = null, float pitch = 0, float? travel = null, float rise = 0)
    {
        using var w = new PacketWriter();
        w.WriteUInt16((ushort)(MovementFieldMask.Posture | MovementFieldMask.Position | MovementFieldMask.Orientation
            | MovementFieldMask.Scalar154 | MovementFieldMask.VerticalSpeed | MovementFieldMask.HorizontalSpeed | MovementFieldMask.Rotation));
        w.WriteUInt32(unchecked((uint)nowMs));
        w.WriteByte(0);
        ClientVarInt.Write(w, posture ?? (speed > 0.01f ? 0x0401u : 0x0441u));
        Signed(w, position.X * 100); Signed(w, position.Y * 100); Signed(w, position.Z * 100);
        w.WriteSingle(facing);
        bool moves = speed > 0.01f || MathF.Abs(rise) > 0.01f;
        Signed(w, moves ? WrapAngle((travel ?? facing) - facing) * 100 : 0);
        Signed(w, moves ? MathF.Atan2(rise, speed) * 100 : 0);
        Signed(w, MathF.Sqrt(speed * speed + rise * rise) * 10);
        // Read after the speeds. Without it the head keeps looking the way the spawn's initial pose said
        // while the body turns.
        Signed(w, (look ?? facing) * 100); Signed(w, pitch * 100); Signed(w, 0); Signed(w, 0);
        return w.Written.ToArray();
    }

    private static float WrapAngle(float angle) => MathF.IEEERemainder(angle, MathF.Tau);

    private static uint Posture(bool moving, bool sprinting, bool crouched, float aside)
    {
        uint word = !moving ? 0x0441u : sprinting ? 0x10405u : 0x10401u;
        if (crouched) word |= Movement.MovementPostureBits.Mask(Movement.MovementPostureBits.Crouching);
        if (moving && MathF.Abs(aside) > 1.9f) word |= Movement.MovementPostureBits.Mask(Movement.MovementPostureBits.MovingBackwards);
        return word;
    }

    /// <summary>
    /// The jump as the client applies it to somebody else (140c553c5): bit 4 plays "Jump" and sets
    /// State_Jumping, bit 5 is the fall, and bit 10 coming back plays "Land".
    /// </summary>
    public static uint JumpPosture(bool rising) => rising
        ? Movement.MovementPostureBits.Mask(Movement.MovementPostureBits.Present)
            | Movement.MovementPostureBits.Mask(Movement.MovementPostureBits.Jumping) | Movement.MovementPostureBits.Mask(Movement.MovementPostureBits.OnGround)
            | Movement.MovementPostureBits.Mask(Movement.MovementPostureBits.HasMovementInput)
        : Movement.MovementPostureBits.Mask(Movement.MovementPostureBits.Present)
            | Movement.MovementPostureBits.Mask(Movement.MovementPostureBits.Airborne) | Movement.MovementPostureBits.Mask(Movement.MovementPostureBits.HasMovementInput);

    /// <summary>A royale bot: he faces where he aims, and his feet go their own way.</summary>
    public static byte[] Record(Bots.RoyaleBot bot, long nowMs, System.Numerics.Vector3 position)
    {
        bool moving = bot.Speed > 0.05f;
        uint posture = bot.Rising ? JumpPosture(true) : bot.Airborne ? JumpPosture(false)
            : Posture(moving, bot.Sprinting, bot.Crouched, WrapAngle(bot.Heading - bot.Look));
        return Record(position, bot.Look, moving ? bot.Speed : 0, nowMs, posture, bot.Look, bot.Pitch, bot.Heading, bot.Rise);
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
