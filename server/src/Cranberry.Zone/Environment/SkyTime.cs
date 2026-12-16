using System.Globalization;

namespace Cranberry.Zone.Lighting;

/// <summary>One UTC sky clock per server. Match timers and weather use separate state.</summary>
public sealed class SkyTime
{
    private readonly TimeProvider _timer;
    private readonly Lock _gate = new();
    private GameTimeSync _anchor;
    private long _stamp;

    public SkyTime(ZoneOptions options, TimeProvider? timer = null)
    {
        _timer = timer ?? TimeProvider.System;
        _stamp = _timer.GetTimestamp();
        _anchor = new(options.FixedUnixTime, BitConverter.SingleToUInt32Bits(options.TimeFlow),
            options.TimeFlow == 0 && options.FreezeClock);
    }

    private GameTimeSync At(long now)
    {
        if (_anchor.Value == 0) return _anchor;
        double elapsed = _timer.GetElapsedTime(_stamp, now).TotalSeconds;
        double seconds = elapsed * BitConverter.UInt32BitsToSingle(_anchor.Value);
        // Keep the August reference date even when an accelerated cycle crosses midnight.
        ulong day = _anchor.Time - _anchor.Time % 86400;
        return _anchor with { Time = day + (ulong)((_anchor.Time % 86400 + seconds) % 86400) };
    }

    public GameTimeSync Snapshot()
    {
        lock (_gate) return At(_timer.GetTimestamp());
    }

    // August 0.0.118.208059: FUN_140ff2250 invokes the time setter BEFORE
    // storing the new rate and flag. FUN_142099a70 ignores the time while the
    // previous flag is frozen. Only explicit live changes need this ordered pair.
    public static GameTimeSync[] LiveUpdate(GameTimeSync target) =>
        [new(target.Time, BitConverter.SingleToUInt32Bits(1f), false), target];

    public bool TrySet(IReadOnlyList<string> args, out GameTimeSync result)
    {
        lock (_gate)
        {
            long now = _timer.GetTimestamp();
            result = At(now);
            switch (args)
            {
                case ["freeze"]:
                    result = new(result.Time, 0, true);
                    break;
                case ["reset"]:
                    result = new(FrozenSkyClock.SolarNoon.FixedUnixTime, 0, true);
                    break;
                case ["flow", var speed] when float.TryParse(speed, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out float rate) && float.IsFinite(rate) && rate > 0:
                    result = new(result.Time, BitConverter.SingleToUInt32Bits(rate), false);
                    break;
                case [var token] when TryMinutes(token, out int minutes):
                    result = new(result.Time - result.Time % 86400 + (ulong)minutes * 60, 0, true);
                    break;
                default:
                    return false;
            }
            _anchor = result;
            _stamp = now;
            return true;
        }
    }

    private static bool TryMinutes(string token, out int minutes)
    {
        minutes = token switch { "dawn" => 360, "noon" => 720, "dusk" => 1080, "night" => 1320, _ => -1 };
        if (minutes >= 0) return true;
        string[] fields = token.Split(':');
        int minute = 0;
        if (fields.Length > 2 || fields[0].Length is < 1 or > 2 ||
            !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out int hour) || hour > 23 ||
            (fields.Length == 2 && (fields[1].Length != 2 ||
                !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out minute) || minute > 59)))
            return false;
        minutes = hour * 60 + minute;
        return true;
    }
}
