using Cranberry.Launcher.Core;
using Cranberry.Launcher.Service;
using Cranberry.Login;

namespace Cranberry.Launcher.Tests;

public sealed class RememberSignInTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cranberry-remember-" + Guid.NewGuid().ToString("N"));
    private const string Old = "test-password-123", New = "velvet canoe orchard moon";
    private DateTimeOffset _now = new(2026, 12, 16, 20, 0, 0, TimeSpan.Zero);
    private SocialStore Store() => new(Path.Combine(_root, "social.json"), "join", "owner", new LocalAccountDirectory("legacy"), () => _now);

    [Fact]
    public void RememberedTokenSurvivesARestartAndStoresOnlyADigest()
    {
        var alice = Store().Register(new("Alice", Old, "owner"));
        var store = Store();
        var token = store.Remember(store.Login(new("Alice", Old)).Token);
        var session = Store().LoginRemembered(token);       // a new host: in-memory sessions are gone
        Assert.Equal(alice.AccountId, session.AccountId);
        Assert.Equal("Alice", session.Name);
        string json = File.ReadAllText(Path.Combine(_root, "remembered.json"));
        Assert.DoesNotContain(token.Token, json);
        Assert.DoesNotContain(Old, json);
    }

    [Fact]
    public void OwnerCodeSignsInOnlyTheHostAccount()
    {
        var store = Store();
        Assert.Throws<UnauthorizedAccessException>(() => store.LoginOwner(new("owner")));   // not claimed yet
        store.Register(new("Bobby", Old, "join"));
        Assert.Throws<UnauthorizedAccessException>(() => store.LoginOwner(new("owner")));
        var alice = store.Register(new("Alice", Old, "owner"));
        var session = Store().LoginOwner(new("owner"));
        Assert.Equal(alice.AccountId, session.AccountId);
        Assert.Throws<UnauthorizedAccessException>(() => store.LoginOwner(new("join")));
        Assert.Throws<UnauthorizedAccessException>(() => store.LoginOwner(new("")));
    }

    [Fact]
    public void UnknownExpiredAndForgottenTokensAreRefusedAlike()
    {
        var store = Store();
        var alice = store.Register(new("Alice", Old, "owner"));
        Assert.Throws<UnauthorizedAccessException>(() => store.LoginRemembered(new("nope")));
        Assert.Throws<UnauthorizedAccessException>(() => store.LoginRemembered(new(new string('A', 64))));
        var token = store.Remember(alice.Token);
        store.Forget(token);
        Assert.Throws<UnauthorizedAccessException>(() => Store().LoginRemembered(token));
        var later = store.Remember(alice.Token);
        _now += SocialStore.RememberFor + TimeSpan.FromMinutes(1);
        Assert.Throws<UnauthorizedAccessException>(() => Store().LoginRemembered(later));
    }

    [Fact]
    public void ChangingThePasswordRevokesEveryRememberedSignInOfThatAccountOnly()
    {
        var store = Store();
        var alice = store.Register(new("Alice", Old, "owner"));
        var bob = store.Register(new("Bobby", Old, "join"));
        var aliceToken = store.Remember(alice.Token);
        var bobToken = store.Remember(bob.Token);
        store.ChangePassword(alice.Token, new(Old, New));
        Assert.Throws<UnauthorizedAccessException>(() => Store().LoginRemembered(aliceToken));
        Assert.Equal(bob.AccountId, Store().LoginRemembered(bobToken).AccountId);
    }

    [Fact]
    public void RememberNeedsASignedInSession()
        => Assert.Throws<UnauthorizedAccessException>(() => Store().Remember("not-a-session"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }
}
