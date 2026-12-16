using Cranberry.Host.Config;
using Cranberry.Protocol;
using Cranberry.Zone;
using Cranberry.Zone.DevConsole;
using Cranberry.Zone.DevConsole.Commands;
using Cranberry.Zone.Lighting;

namespace Cranberry.Tests.Zone;

public sealed class SkyTimeTests
{
    private sealed class Timer : TimeProvider
    {
        public long Seconds { get; set; }
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }

    private static SkyTime Clock(Timer timer, string? hour = null, string? flow = null)
    {
        var sky = CranberryConfig.Load([], name => name switch
        {
            "CRANBERRY_TIME_HOUR" => hour,
            "CRANBERRY_TIME_FLOW" => flow,
            _ => null,
        }).Sky;
        return new SkyTime(new ZoneOptions { TimeFlow = sky.TimeFlow }.WithEnvironment(sky.Settings), timer);
    }

    private static string Wire(GameTimeSync sync)
    {
        using var writer = new PacketWriter();
        sync.WriteTo(writer);
        Assert.Equal(sync, GameTimeSync.Parse(writer.Written));
        return Convert.ToHexString(writer.Written);
    }

    [Fact]
    public void OwnerCommandPreservesDefaultWireAndSendsFloatBits()
    {
        Assert.Equal(ConsoleTier.Owner, CommandCatalog.Build().ByName("time")!.Tier);
        var clock = Clock(new Timer());
        Assert.Equal("1D40E29259000000000000000001", Wire(clock.Snapshot()));
        Assert.True(clock.TrySet(["flow", "60"], out var moving));
        Assert.Equal("1D40E29259000000000000704200", Wire(moving));
        Assert.True(clock.TrySet(["reset"], out var reset));
        Assert.Equal(Clock(new Timer()).Snapshot(), reset);
    }

    [Fact]
    public void ParsesUtcAndRejectsBadInputWithoutChangingState()
    {
        var clock = Clock(new Timer());
        foreach (var (text, minutes) in new[] { ("0", 0), ("6:05", 365), ("23:59", 1439),
            ("DAWN", 360), ("noon", 720), ("dusk", 1080), ("night", 1320) })
        {
            Assert.True(clock.TrySet(CommandLine.Parse("time", text).Tokens, out var set));
            Assert.Equal(new GameTimeSync(1502755200UL + (ulong)minutes * 60, 0, true), set);
        }
        var before = clock.Snapshot();
        foreach (string text in new[] { "-1", "24", "2:4", "1:60", "2:00:00", "flow", "flow -1",
            "flow NaN", "flow Infinity", "flow 0", "flow 1 2", "freeze now", "reset now" })
        {
            Assert.False(clock.TrySet(CommandLine.Parse("time", text).Tokens, out _));
            Assert.Equal(before, clock.Snapshot());
        }
    }

    [Fact]
    public void FrozenClientAcceptsConsecutiveLiveChangesAndFlow()
    {
        var clock = Clock(new Timer());
        var client = clock.Snapshot();
        foreach (string command in new[] { "6", "dusk", "22", "flow 60", "freeze", "reset" })
        {
            Assert.True(clock.TrySet(CommandLine.Parse("time", command).Tokens, out var target));
            var packets = SkyTime.LiveUpdate(target);
            Assert.Equal(2, packets.Length);
            Assert.Equal(new GameTimeSync(target.Time, 0x3f800000, false), packets[0]);
            foreach (var packet in packets)
            {
                var decoded = GameTimeSync.Parse(Convert.FromHexString(Wire(packet)));
                // August applies the timestamp only if the previous state was running.
                client = decoded with { Time = client.Flag ? client.Time : decoded.Time };
            }
            Assert.Equal(target, client);
            Assert.Equal(target, clock.Snapshot());
        }
    }

    [Fact]
    public void StartupFlowLateJoinMidnightAndFreezeUseOneClock()
    {
        var timer = new Timer();
        var clock = Clock(timer, "23", "60");
        timer.Seconds = 61;
        Assert.Equal(new GameTimeSync(1502755260, 0x42700000, false), clock.Snapshot());
        Assert.True(clock.TrySet(["flow", "0.5"], out _));
        timer.Seconds += 4;
        Assert.True(clock.TrySet(["freeze"], out var frozen));
        timer.Seconds += 60;
        Assert.Equal(new GameTimeSync(1502755262, 0, true), frozen);
        Assert.Equal(frozen, clock.Snapshot());
        Assert.Equal(Clock(timer).Snapshot(), Clock(timer, "24", "NaN").Snapshot());
        Assert.Equal(new GameTimeSync(1502776800, 0, true), Clock(timer, "6", "0").Snapshot());
    }
}
