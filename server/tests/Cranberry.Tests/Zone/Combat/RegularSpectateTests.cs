using System.Numerics;
using Cranberry.Transport;
using Cranberry.Zone;
using Cranberry.Zone.Combat;
using Cranberry.Zone.DevConsole;
using Cranberry.Zone.Match;
using Cranberry.Zone.World;

namespace Cranberry.Tests.Zone.Combat;

public sealed partial class LivePlayerCombatTests
{
    private static bool Watch(Fixture f, SoeConnection player, string action) =>
        ((ConsoleReply)Call(f.Service, "Spectate", player, player.Tag!, action, 0UL)!).Ok;

    [Fact]
    public void SpectateRejectsLivingAndHostedAndFollowsTheKillerInTheSameRound()
    {
        using var f = new Fixture();
        var a = f.Add(1, Vector3.Zero);
        var b = f.Add(2, Vector3.UnitX);
        f.Add(3, Vector3.UnitZ);
        f.Add(4, -Vector3.UnitX);
        f.Add(5, Vector3.One, matchId: 2);
        Assert.False(Watch(f, a, "next"));
        Set(a.Tag!, "DeathSent", true);
        Set(a.Tag!, "HostedGameId", "room");
        Assert.False(Watch(f, a, "free"));
        Set(a.Tag!, "HostedGameId", null!);
        Assert.True(Watch(f, a, "next"));
        Assert.Equal(2UL, Get<ulong>(a.Tag!, "HostedSpectateTarget"));
        f.Service.ForTest(b).Damage(10000, DamageCause.Bullet, 4, "Player4", 10000);
        Assert.Equal(4UL, Get<ulong>(a.Tag!, "HostedSpectateTarget"));
        Assert.True(Watch(f, a, "prev"));
        Assert.Equal(3UL, Get<ulong>(a.Tag!, "HostedSpectateTarget"));
        Assert.True(Watch(f, a, "stop"));
        Assert.False(Get<bool>(a.Tag!, "HostedObserverActive"));
        Assert.Null(Get<Vector3?>(a.Tag!, "HostedCameraPosition"));
        Assert.True(Watch(f, a, "next"));
        Call(f.Service, "EndObservationRound", b.Tag!);
        Assert.False(Get<bool>(a.Tag!, "RegularObserver"));
        Assert.False(Watch(f, a, "next"));
    }

    [Fact]
    public void LivingTeammatePreventsFreeCameraAndEnemySelection()
    {
        using var f = new Fixture();
        var a = f.Add(1, Vector3.Zero, mode: MatchMode.Duos);
        f.Add(2, Vector3.UnitX, mode: MatchMode.Duos);
        f.Add(3, Vector3.UnitZ, mode: MatchMode.Duos);
        Set(a.Tag!, "DeathSent", true);
        Assert.False(Watch(f, a, "free"));
        Assert.True(Watch(f, a, "prev"));
        Assert.Equal(2UL, Get<ulong>(a.Tag!, "HostedSpectateTarget"));
        Call(f.Service, "PeerLinkClosed", a, a.Tag!);
        Assert.False(Get<bool>(a.Tag!, "RegularObserver"));
    }

    [Fact]
    public void CombatBotCanBeFollowedButDemoCannot()
    {
        using var f = new Fixture();
        f.Service.Post = _ => { };
        var a = f.Add(1, Vector3.Zero);
        var state = a.Tag!;
        Call(f.Service, "ConsoleBots", a, state, "demo", 0, "aim", 0f);
        Assert.NotNull(Get<PracticeTarget?>(state, "Demonstrator"));
        Set(state, "DeathSent", true);
        Assert.True(Watch(f, a, "next"));
        Assert.True(Get<bool>(state, "HostedFreeCamera"));
        Watch(f, a, "stop");
        Set(state, "DeathSent", false);
        Call(f.Service, "ConsoleBots", a, state, "demo", 0, "stop", 0f);
        Assert.Null(Get<PracticeTarget?>(state, "Demonstrator"));
        var result = (ConsoleReply)Call(f.Service, "ConsoleBots", a, state, "spawn", 1, "easy", 25f)!;
        Assert.True(result.Ok, string.Join(" ", result.Lines));
        Set(state, "DeathSent", true);
        Assert.True(Watch(f, a, "next"));
        Assert.NotEqual(0UL, Get<ulong>(state, "HostedSpectateTarget"));
        Call(f.Service, "ConsoleBots", a, state, "clear", 0, "", 0f);
        Call(f.Service, "RefreshHostedObserverTarget", a, state);
        Assert.True(Get<bool>(state, "HostedFreeCamera"));
    }
}
