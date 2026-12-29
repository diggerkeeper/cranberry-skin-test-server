using System.Text.Json;
using Cranberry.Zone.Match;

namespace Cranberry.Zone.Bots;

/// <summary>The tunable numbers, read from <c>Data/Bots/bots.json</c>.</summary>
public sealed record BotRules
{
    public Dictionary<string, Dictionary<string, double>> Ranks { get; init; } = new()
    {
        ["normal"] = new() { ["Bronze"] = 18, ["Silver"] = 24, ["Gold"] = 30, ["Platinum"] = 17, ["Diamond"] = 9, ["Royalty"] = 2 },
        ["novice"] = new() { ["Bronze"] = 50, ["Silver"] = 35, ["Gold"] = 9, ["Platinum"] = 3.5, ["Diamond"] = 2, ["Royalty"] = 0.5 },
    };
    /// <summary>Chance that one bot of the match turns up a hunting rifle. Every match rolls on its own.</summary>
    public double SniperPerMatch { get; init; } = 0.286;
    public int MatchPlayers { get; init; } = 150;
    /// <summary>Places kept free in the lobby for real players who arrive late.</summary>
    public int LobbySeats { get; init; } = 8;
    public int MaxAttackersPerPlayer { get; init; } = 2;
    public float FullDetailMetres { get; init; } = 400;
    public float ViewMetres { get; init; } = 420;
    public int MaxVisibleBots { get; init; } = 60;
    public float SightMetres { get; init; } = 200;
    public double TickBudgetMs { get; init; } = 12;
    /// <summary>Weights of the client's own rarity ids: 5 green, 6 blue, 7 purple, 8 gold.</summary>
    public Dictionary<string, double> Skins { get; init; } = new() { ["5"] = 50, ["6"] = 19, ["7"] = 30, ["8"] = 1 };
    /// <summary>Share of the bots that take a car when the way is long. 0: nobody drives.</summary>
    public double Drivers { get; init; } = 0.05;
    /// <summary>Loudness of the bots' own voice clips, 0..2.</summary>
    public double VoiceVolume { get; init; } = 1;

    private static readonly JsonSerializerOptions Options = new()
        { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static string Folder => Path.Combine(AppContext.BaseDirectory, "Data", "Bots");

    public static BotRules Load(string path, out string? problem)
    {
        problem = null;
        try
        {
            // The "_" notes inside "ranks" are text; drop them before reading the numbers.
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path), documentOptions:
                new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
            (node["ranks"] as System.Text.Json.Nodes.JsonObject)?.Remove("_");
            return JsonSerializer.Deserialize<BotRules>(node.ToJsonString(), Options)!.Checked();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or NullReferenceException)
        {
            problem = ex.Message;
            return new();
        }
    }

    private BotRules Checked()
    {
        var usual = new BotRules();
        return this with
        {
            Ranks = Ranks is { Count: > 0 } && Ranks.Values.All(r => r is { Count: > 0 } && r.Values.Sum() > 0) ? Ranks : usual.Ranks,
            Skins = Skins is { Count: > 0 } && Skins.Values.Sum() > 0 ? Skins : usual.Skins,
            SniperPerMatch = Math.Clamp(SniperPerMatch, 0, 1),
            MatchPlayers = Math.Clamp(MatchPlayers, 2, 150),
            LobbySeats = Math.Clamp(LobbySeats, 0, 50),
            MaxAttackersPerPlayer = Math.Max(1, MaxAttackersPerPlayer),
            FullDetailMetres = Math.Clamp(FullDetailMetres, 100, 1500),
            ViewMetres = Math.Clamp(ViewMetres, 50, 1000),
            MaxVisibleBots = Math.Clamp(MaxVisibleBots, 1, 149),
            SightMetres = Math.Clamp(SightMetres, 30, 500),
            Drivers = Math.Clamp(Drivers, 0, 1), VoiceVolume = Math.Clamp(VoiceVolume, 0, 2),
            TickBudgetMs = Math.Clamp(TickBudgetMs, 2, 60),
        };
    }

    /// <summary>How many of <paramref name="count"/> bots each rank gets; the rounding remainder goes to the largest group.</summary>
    public Dictionary<RankedTier, int> Split(string field, int count)
    {
        var shares = Ranks.TryGetValue(field, out var found) ? found : Ranks.First().Value;
        double sum = shares.Values.Sum();
        var result = new Dictionary<RankedTier, int>();
        foreach (var (name, share) in shares)
            if (Enum.TryParse<RankedTier>(name, true, out var tier)) result[tier] = (int)Math.Round(count * share / sum);
        if (result.Count == 0) result[RankedTier.Gold] = count;
        var largest = result.MaxBy(r => r.Value).Key;
        result[largest] += count - result.Values.Sum();
        return result;
    }
}
