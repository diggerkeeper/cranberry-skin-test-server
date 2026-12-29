using System.Numerics;
using Cranberry.Zone.Loot;

namespace Cranberry.Zone.Bots;

/// <summary>
/// The match's own floor loot through the bots' eyes: the same markers, the same claims the players
/// use. What a bot takes is gone for everybody, and what a player took no bot can take.
/// </summary>
public sealed class BotGroundLoot(Z2LootLayout layout, SharedLootClaims claims, Action<LootStreamKey>? retire = null,
    Action<Vector3, float, List<BotLoot>>? dropped = null, Func<BotLoot, Func<uint, bool>?, IReadOnlyList<(uint, uint)>?>? takeDropped = null) : IBotLoot
{
    private readonly int[] _near = new int[56];
    private readonly LootClusterItem[] _boxes = new LootClusterItem[8];
    private readonly Dictionary<LootStreamKey, object> _keys = [];

    public int Taken { get; private set; }

    // One object per key, so the bots can remember a thing by reference.
    private object KeyOf(in LootStreamKey key)
    {
        if (!_keys.TryGetValue(key, out var boxed)) _keys.Add(key, boxed = key);
        return boxed;
    }

    public void Near(Vector3 at, float radius, List<BotLoot> into)
    {
        int count = Math.Min(layout.QueryLive(at, radius, _near), _near.Length);
        for (int i = 0; i < count; i++)
        {
            if (!layout.TryGet(_near[i], out var roll)) continue;
            var key = LootStreamKey.ForMarker(_near[i]);
            if (!claims.IsTaken(key)) into.Add(new(KeyOf(key), roll.ItemDefinitionId, claims.RemainingCount(key, roll.Count), roll.Position));
            int boxes = layout.ClusterFor(roll, _boxes);
            for (int b = 0; b < boxes; b++)
            {
                var box = LootStreamKey.ForBox(_boxes[b]);
                if (!claims.IsTaken(box)) into.Add(new(KeyOf(box), _boxes[b].ItemDefinitionId, claims.RemainingCount(box, _boxes[b].Count), _boxes[b].Position));
            }
        }
        dropped?.Invoke(at, radius, into);
    }

    public IReadOnlyList<(uint Item, uint Count)> Take(in BotLoot loot, Func<uint, bool>? wants = null)
    {
        if (loot.Key is not LootStreamKey key || loot.Bag || key.Kind == LootStreamKeyKind.Dropped) return takeDropped?.Invoke(loot, wants) ?? [];
        uint count = claims.RemainingCount(key, loot.Count);
        if (count == 0 || !claims.TryClaim(key)) return [];
        Taken++;
        retire?.Invoke(key);
        return [(loot.Item, count)];
    }
}
