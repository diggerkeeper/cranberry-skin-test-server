using System.Security.Cryptography;
using System.Text.Json;
using Cranberry.Launcher.Core;

namespace Cranberry.Launcher.Service;

/// <summary>
/// "Keep me signed in": a long-lived device token the launcher keeps (DPAPI-encrypted) so it can
/// sign in without the password. Sessions live in memory and die with the host, so this is what
/// survives a restart. Only a SHA-256 digest is stored; changing the password revokes every one
/// for that account, and the launcher's Sign out revokes its own.
/// </summary>
public sealed partial class SocialStore
{
    public static readonly TimeSpan RememberFor = TimeSpan.FromDays(180);
    private const int MaxRememberedPerAccount = 8;
    private sealed record Remembered(string Digest, string Account, DateTimeOffset Expires);
    private sealed record RememberData(int Version, List<Remembered> Tokens);
    private RememberData? _remember;
    private string RememberPath => Path.Combine(Path.GetDirectoryName(_path)!, "remembered.json");

    private List<Remembered> RememberedTokens()
    {
        if (_remember is null)
        {
            RememberData? loaded = null;
            try
            {
                if (File.Exists(RememberPath)) loaded = JsonSerializer.Deserialize<RememberData>(File.ReadAllText(RememberPath));
            }
            catch (JsonException) { }
            _remember = loaded is { Version: 1, Tokens: not null } ? loaded : new(1, []);
        }
        return _remember.Tokens;
    }

    private void CommitRemembered(List<Remembered> tokens)
    {
        var next = new RememberData(1, tokens.Where(t => t.Expires > _clock() && _users.ContainsKey(t.Account)).ToList());
        Directory.CreateDirectory(Path.GetDirectoryName(RememberPath)!);
        string temporary = RememberPath + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        { JsonSerializer.Serialize(stream, next); stream.Flush(true); }
        File.Move(temporary, RememberPath, true);
        _remember = next;
    }

    /// <summary>A new device token for the signed-in account.</summary>
    public RememberToken Remember(string sessionToken)
    {
        string actor = Authenticate(sessionToken);
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var mine = RememberedTokens().Where(t => t.Account == actor && t.Expires > _clock())
            .OrderByDescending(t => t.Expires).Take(MaxRememberedPerAccount - 1);
        var others = RememberedTokens().Where(t => t.Account != actor);
        CommitRemembered([.. others, .. mine, new(Digest(token), actor, _clock() + RememberFor)]);
        return new(token);
    }

    /// <summary>Sign in with a device token; the same "Sign in again." for unknown, expired or revoked.</summary>
    public AuthSession LoginRemembered(RememberToken request)
    {
        string token = request?.Token ?? "";
        if (token.Length != 64 || !token.All(char.IsAsciiHexDigit)) throw new UnauthorizedAccessException("Sign in again.");
        string digest = Digest(token);
        var entry = RememberedTokens().FirstOrDefault(t => SecretEquals(t.Digest, digest));
        if (entry is null || entry.Expires <= _clock() || !_users.TryGetValue(entry.Account, out var user))
            throw new UnauthorizedAccessException("Sign in again.");
        return SignIn(user);
    }

    /// <summary>
    /// Cranberry Local: sign the host's own account in with the owner code, without a password. The
    /// code lives in this Windows user's local data folder (launcher-host.json) and the endpoint answers
    /// loopback callers only, so whoever can use it can already read and change every local save.
    /// </summary>
    public AuthSession LoginOwner(OwnerSignIn request)
    {
        if (string.IsNullOrEmpty(request?.OwnerCode) || !SecretEquals(request.OwnerCode, _ownerCode)
            || !_users.TryGetValue(_accounts.LocalAccountId, out var user))
            throw new UnauthorizedAccessException("Sign in with your account name and password.");
        return SignIn(user);
    }

    /// <summary>Revoke one device token (the launcher's Sign out). Unknown tokens are ignored.</summary>
    public void Forget(RememberToken request)
    {
        string token = request?.Token ?? "";
        if (token.Length != 64) return;
        string digest = Digest(token);
        var tokens = RememberedTokens();
        if (tokens.Any(t => t.Digest == digest)) CommitRemembered(tokens.Where(t => t.Digest != digest).ToList());
    }

    private void ForgetAccount(string account)
    {
        var tokens = RememberedTokens();
        if (tokens.Any(t => t.Account == account)) CommitRemembered(tokens.Where(t => t.Account != account).ToList());
    }
}
