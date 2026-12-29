namespace Cranberry.Zone.Bots;

/// <summary>
/// Turning the way a hand turns a mouse: it takes time to get going, has a top speed and slows down
/// before it arrives. Nobody faces the other way from one moment to the next.
/// </summary>
public struct MouseTurn
{
    /// <summary>Radians a second, signed.</summary>
    public float Spin { get; private set; }

    /// <param name="most">Top speed, rad/s; 3 is a half turn in a good second, 5 is a flick.</param>
    /// <param name="hurry">How fast the hand gets going, rad/s².</param>
    /// <param name="gain">How hard it goes for the last few degrees, 1/s.</param>
    public float Step(float from, float to, float dt, float most, float hurry, float gain = 6)
    {
        float left = MathF.IEEERemainder(to - from, MathF.Tau);
        // Already on the way round: finish that way instead of swinging back at the half turn.
        if (MathF.Abs(left) > 2.6f && MathF.Abs(Spin) > 0.5f && MathF.Sign(left) != MathF.Sign(Spin)) left += MathF.Sign(Spin) * MathF.Tau;
        float wish = Math.Clamp(left * MathF.Min(gain, 0.9f / MathF.Max(dt, 0.01f)), -most, most);
        // Braking is the easier half: letting go of the mouse stops it.
        float push = hurry * dt, brake = push * 3;
        if (wish * Spin < 0)
        {
            if (MathF.Abs(Spin) >= brake) { Spin -= MathF.Sign(Spin) * brake; push = 0; }
            else { push *= 1 - MathF.Abs(Spin) / brake; Spin = 0; }
        }
        if (push > 0) Spin = MathF.Abs(wish) < MathF.Abs(Spin) ? Spin + Math.Clamp(wish - Spin, -brake, brake) : Spin + Math.Clamp(wish - Spin, -push, push);
        return MathF.IEEERemainder(from + Spin * dt, MathF.Tau);
    }
}
