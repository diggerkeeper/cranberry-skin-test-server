namespace Cranberry.Zone.Bots;

/// <summary>What bots and players did to each other in one match, by distance: the numbers a difficulty is tuned by.</summary>
public sealed class BotTally
{
    private static readonly int[] Edges = [15, 40, 100, int.MaxValue];
    private readonly int[] _shots = new int[4], _hits = new int[4], _heads = new int[4], _playerHits = new int[4], _playerKills = new int[4];

    private static int Band(float distance)
    {
        int band = 0;
        while (distance >= Edges[band] && band < 3) band++;
        return band;
    }

    public void Note(BotEvent e, BotRoyale sim)
    {
        if (e.Kind is not (BotEventKind.Shot or BotEventKind.HitHuman) || e.Other == 0 || sim.Find(e.Other) is not null) return;
        int band = Band(e.Distance);
        if (e.Kind == BotEventKind.Shot) { _shots[band]++; return; }
        _hits[band]++;
        if (e.Head > 0) _heads[band]++;
    }

    public void Player(float distance, bool lives)
    {
        _playerHits[Band(distance)]++;
        if (!lives) _playerKills[Band(distance)]++;
    }

    public IEnumerable<string> Lines()
    {
        string[] names = ["under 15 m", "15 to 40 m", "40 to 100 m", "over 100 m"];
        for (int n = 0; n < 4; n++)
            if (_shots[n] + _playerHits[n] > 0)
                yield return $"{names[n]}: shot at players {_shots[n]} times, hit {_hits[n]} ({(_shots[n] == 0 ? 0 : 100 * _hits[n] / _shots[n])} %), {_heads[n]} in the head; players hit them {_playerHits[n]} times, {_playerKills[n]} dead";
    }
}
