using System.Globalization;
using Cranberry.Zone.Match;

namespace Cranberry.Zone.Bots;

public enum BotStyle { Rusher, Hider, Driver, Looter, Ambusher, ThirdParty, Steady, Flanker, Marksman, EdgeWalker, Panicker, Showoff }

/// <summary>One regular of the server: the same person in every match he is drawn into.</summary>
/// <remarks>Everything but Reaction (milliseconds) runs from 0 to 1.</remarks>
public sealed record BotPerson(int Id, string Name, RankedTier Tier, float Skill, BotStyle Style, float Boldness, float Greed,
    float Patience, int Reaction, float Nerves, float Recoil, float Moves, int Look, string Shoes);

/// <summary><c>Data/Bots/bot-roster.csv</c>: opens in Excel, one line per person.</summary>
public static class BotRoster
{
    public const string FileName = "bot-roster.csv";
    public const string Header = "id,name,rank,skill,style,boldness,greed,patience,reaction_ms,nerves,recoil,moves,look,shoes";

    public static List<BotPerson> Read(IEnumerable<string> lines, out int skipped)
    {
        var people = new List<BotPerson>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        skipped = 0;
        foreach (string raw in lines.Skip(1))
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            // Excel writes semicolons on systems whose decimal mark is the comma.
            string[] c = raw.Contains(';') ? raw.Replace(',', '.').Split(';') : raw.Split(',');
            if (c.Length >= 14 && int.TryParse(c[0], out int id) && c[1].Trim() is { Length: > 0 and <= 24 } name && names.Add(name)
                && Enum.TryParse<RankedTier>(c[2], true, out var tier) && tier is > RankedTier.Unranked and <= RankedTier.Royalty
                && Enum.TryParse<BotStyle>(c[4], true, out var style) && Enum.IsDefined(style)
                && Num(c[3], out float skill) && Num(c[5], out float bold) && Num(c[6], out float greed) && Num(c[7], out float patience)
                && int.TryParse(c[8], out int reaction) && Num(c[9], out float nerves) && Num(c[10], out float recoil)
                && Num(c[11], out float moves) && int.TryParse(c[12], out int look))
                people.Add(new(id, name, tier, skill, style, bold, greed, patience, Math.Clamp(reaction, 200, 2500), nerves, recoil, moves, look, c[13].Trim()));
            else skipped++;
        }
        return people;
    }

    private static bool Num(string text, out float value)
    {
        bool ok = float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
        value = Math.Clamp(value / 100, 0, 1);
        return ok;
    }

    /// <summary>Draws a match's field from the roster, nobody twice; missing ranks are filled with the nearest one.</summary>
    public static List<BotPerson> Draw(IReadOnlyList<BotPerson> roster, BotRules rules, string field, int count, ulong seed)
    {
        var random = new BotRandom(seed);
        var pool = roster.OrderBy(_ => random.Next()).ToList();
        var drawn = new List<BotPerson>(count);
        foreach (var (tier, wanted) in rules.Split(field, count).OrderByDescending(t => t.Key))
            for (int n = 0; n < wanted && pool.Count > 0; n++)
            {
                int best = 0;
                for (int i = 0; i < pool.Count; i++)
                {
                    int gap = Math.Abs((int)pool[i].Tier - (int)tier);
                    if (gap < Math.Abs((int)pool[best].Tier - (int)tier)) best = i;
                    if (gap == 0) break;
                }
                var person = pool[best]; pool.RemoveAt(best);
                // A field with more novices than the roster holds: he plays, and shoots, at the rank he fills.
                drawn.Add(person.Tier == tier ? person : person with
                    { Tier = tier, Skill = Math.Clamp(person.Skill + ((int)tier - (int)person.Tier) * 0.13f, 0.02f, 1) });
            }
        for (int i = drawn.Count - 1; i > 0; i--) { int j = random.Range(i + 1); (drawn[i], drawn[j]) = (drawn[j], drawn[i]); }
        return drawn;
    }
}

/// <summary>xorshift, so a match replays from its seed.</summary>
public struct BotRandom
{
    private uint _state;
    public BotRandom(ulong seed)
    {
        unchecked
        {
            seed += 0x9e3779b97f4a7c15UL;
            seed = (seed ^ (seed >> 30)) * 0xbf58476d1ce4e5b9UL;
            seed = (seed ^ (seed >> 27)) * 0x94d049bb133111ebUL;
            _state = (uint)(seed ^ (seed >> 31) ^ (seed >> 32));
        }
        if (_state == 0) _state = 0xa341316c;
    }

    public uint Next()
    {
        _state ^= _state << 13; _state ^= _state >> 17; _state ^= _state << 5;
        return _state;
    }

    public float Unit() => (Next() >> 8) / 16777216f;
    public int Range(int below) => below <= 1 ? 0 : (int)(Unit() * below);
    public float Between(float low, float high) => low + (high - low) * Unit();
    public bool Chance(float p) => Unit() < p;
    /// <summary>Roughly normal, standard deviation 1.</summary>
    public float Bell() => (Unit() + Unit() + Unit() + Unit() - 2) * 1.73f;
}
