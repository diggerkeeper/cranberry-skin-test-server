using System.Collections.Concurrent;
using System.Numerics;
using Cranberry.Zone.World.Doors;

namespace Cranberry.Zone.Bots;

/// <summary>What a bot can see through and stand on. Implementations are read from one thread at a time.</summary>
public interface IBotMap
{
    float? Terrain(float x, float z);
    /// <summary>The standable floor nearest to <paramref name="y"/>, within a step and a half; null where a body does not fit.</summary>
    float? Floor(float x, float z, float y);
    bool CanSee(Vector3 from, Vector3 to);
    /// <summary>True when a body can go straight from one point to the other on its feet.</summary>
    bool CanWalk(Vector3 from, Vector3 to, out Vector3 reached);
    /// <summary>The same, jumping onto anything up to waist height on the way.</summary>
    bool CanHop(Vector3 from, Vector3 to, out Vector3 reached) => CanWalk(from, to, out reached);
    /// <summary>Waypoints towards the goal, or null. The last one is the goal or the reachable point nearest to it.</summary>
    List<Vector3>? Path(Vector3 from, Vector3 to, int budget = 6000);
    /// <summary>Somebody will be here soon: get the ground ready away from the caller's thread.</summary>
    void Warm(Vector3 at, float radius) { }
    /// <summary>The way to step off a wall that is closer than a shoulder, or zero.</summary>
    Vector3 Clearance(Vector3 at) => default;
    /// <summary>Out of a room whose exit lies the wrong way: to the farthest place that can be reached at all.</summary>
    List<Vector3>? Escape(Vector3 from, Vector3 to, int budget = 9000) => null;
}

/// <summary>Terrain and structures joined to a floor grid of 0.25 m cells, built in 16 m tiles as bots come by.</summary>
public sealed class BotMap(Func<float, float, float?> terrain, BotStructures structures, Func<float, float, float?>? coarse = null, Z2Doors? doors = null) : IBotMap
{
    private readonly Func<float, float, float?> _land = coarse ?? terrain;

    /// <summary>Climb is a step taken in stride; Hop is what a jump gets onto: a couch, a crate, a low wall.</summary>
    public const float Step = 0.25f, Climb = 0.55f, Hop = 1.35f, Headroom = 1.75f;
    private const int Size = 64, MaxTiles = 1600;
    private const float Tile = Size * Step;

    private sealed class Tiles
    {
        public required int[] First;      // Size*Size + 1
        public required float[] Y;
        public required bool[] Tight;     // a wall within one cell
        public long Used;
    }

    // Tiles are read on one thread and built on two: the caller's when it cannot wait, and one worker ahead of need.
    private readonly ConcurrentDictionary<(int X, int Z), Tiles> _tiles = new();
    private readonly ConcurrentDictionary<(int X, int Z), byte> _wanted = new();
    private readonly ConcurrentQueue<(int X, int Z)> _queue = new();
    private int _building;
    private long _clock;

    /// <summary>Tiles that had to be built while somebody waited, for the tests.</summary>
    public int BuiltInHaste { get; private set; }
    public bool Warming => _building != 0 || !_queue.IsEmpty;

    public void Warm(Vector3 at, float radius)
    {
        int x0 = Div(CellOf(at.X - radius)), x1 = Div(CellOf(at.X + radius)), z0 = Div(CellOf(at.Z - radius)), z1 = Div(CellOf(at.Z + radius));
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
                if (!_tiles.ContainsKey((x, z)) && _wanted.TryAdd((x, z), 0)) _queue.Enqueue((x, z));
        Forget();
        if (!_queue.IsEmpty && Interlocked.CompareExchange(ref _building, 1, 0) == 0) Task.Run(BuildAhead);
    }

    private void BuildAhead()
    {
        do
        {
            try
            {
                while (_queue.TryDequeue(out var key))
                {
                    try { if (!_tiles.ContainsKey(key)) { var tile = Build(key.X, key.Z); tile.Used = _clock; _tiles.TryAdd(key, tile); } }
                    finally { _wanted.TryRemove(key, out _); }
                }
            }
            finally { Volatile.Write(ref _building, 0); }
        }
        while (!_queue.IsEmpty && Interlocked.CompareExchange(ref _building, 1, 0) == 0);
    }

    public int TileCount => _tiles.Count;
    public float? Terrain(float x, float z) => _land(x, z);

    /// <summary>Lets go of the tiles longest unused. The worker may add some meanwhile, so the copy is the dictionary's own:
    /// LINQ asks for the size first and copies later, and throws when it has grown in between.</summary>
    private void Forget()
    {
        if (_tiles.Count < MaxTiles) return;
        foreach (var old in _tiles.ToArray().OrderBy(t => t.Value.Used).Take(MaxTiles / 4)) _tiles.TryRemove(old.Key, out _);
    }

    private Tiles TileAt(int tx, int tz)
    {
        if (!_tiles.TryGetValue((tx, tz), out var tile))
        {
            Forget();
            tile = _tiles.GetOrAdd((tx, tz), Build(tx, tz));
            BuiltInHaste++;
        }
        tile.Used = ++_clock;
        return tile;
    }

    private Tiles Build(int tx, int tz)
    {
        const int wide = Size + 2;       // one cell of margin so walls at the border count
        float x0 = tx * Tile - Step, z0 = tz * Tile - Step;
        var solids = new List<(int Column, float Low, float High)>(4096);
        structures.Fill(x0, z0, wide, Step, (c, low, high) => solids.Add((c, low, high)));
        solids.Sort(static (a, b) => a.Column != b.Column ? a.Column.CompareTo(b.Column) : a.Low.CompareTo(b.Low));
        var spans = new List<(float Low, float High)>(solids.Count);
        var from = new int[wide * wide + 1];
        var sill = Doorways(x0, z0, wide);
        int next = 0;
        for (int c = 0; c < wide * wide; c++)
        {
            from[c] = spans.Count;
            float x = x0 + (c % wide + 0.5f) * Step, z = z0 + (c / wide + 0.5f) * Step;
            if (terrain(x, z) is float ground) spans.Add((float.MinValue, ground));
            for (; next < solids.Count && solids[next].Column == c; next++)
            {
                var (_, low, high) = solids[next];
                if (sill is not null && sill[c] > float.MinValue && low < sill[c] + 2 && high > sill[c] + 0.3f)
                {
                    if (high < sill[c] + 2.2f) continue;
                    low = MathF.Max(low, sill[c] + 2.1f);
                }
                if (spans.Count > from[c] && low <= spans[^1].High + 0.05f)
                    spans[^1] = (spans[^1].Low, MathF.Max(spans[^1].High, high));
                else spans.Add((low, high));
            }
        }
        from[^1] = spans.Count;

        var first = new int[Size * Size + 1];
        var ys = new List<float>(Size * Size + 64);
        var tight = new List<bool>(Size * Size + 64);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                first[z * Size + x] = ys.Count;
                int c = (z + 1) * wide + x + 1;
                for (int s = from[c]; s < from[c + 1]; s++)
                {
                    float y = spans[s].High;
                    if (s + 1 < from[c + 1] && spans[s + 1].Low - y < Headroom) continue;
                    bool wall = false;
                    foreach (int around in (ReadOnlySpan<int>)[-1, 1, -wide, wide])
                        for (int o = from[c + around]; o < from[c + around + 1] && !wall; o++)
                            wall = spans[o].High > y + Hop + 0.05f && spans[o].Low < y + 1.6f;
                    if (sill is not null && sill[c] > float.MinValue && MathF.Abs(y - sill[c]) < 0.8f) wall = false;
                    ys.Add(y); tight.Add(wall);
                }
            }
        first[^1] = ys.Count;
        return new() { First = first, Y = [.. ys], Tight = [.. tight] };
    }

    // The leaf turns at the placement's own point; measured over all 4,147 doors, the opening runs from 0.24
    // to 1.08 m beside it. Frames eat half of that at 0.25 m cells, so the opening is cleared explicitly.
    private float[]? Doorways(float x0, float z0, int wide)
    {
        if (doors is null) return null;
        var hits = new int[64];
        int count = Math.Min(hits.Length, doors.Query(new(x0 + Tile / 2, 0, z0 + Tile / 2), Tile, hits));
        float[]? sill = null;
        for (int i = 0; i < count; i++)
        {
            var door = doors[hits[i]];
            float ax = MathF.Cos(door.Yaw), az = -MathF.Sin(door.Yaw);
            for (int z = 0; z < wide; z++)
                for (int x = 0; x < wide; x++)
                {
                    float dx = x0 + (x + 0.5f) * Step - door.X, dz = z0 + (z + 0.5f) * Step - door.Z;
                    float along = dx * ax + dz * az, across = -dx * az + dz * ax;
                    if (along is < -1.2f or > -0.1f || MathF.Abs(across) > 0.6f) continue;
                    if (sill is null) { sill = new float[wide * wide]; Array.Fill(sill, float.MinValue); }
                    sill[z * wide + x] = door.Y;
                }
        }
        return sill;
    }

    private static int CellOf(float v) => (int)MathF.Floor(v / Step);
    private static int Div(int v) => v >= 0 ? v / Size : -((Size - 1 - v) / Size);

    /// <summary>The floor in a cell nearest to y, at most <paramref name="reach"/> away.</summary>
    private bool FloorIn(int cx, int cz, float y, float up, float down, out float floor) => FloorIn(cx, cz, y, up, down, out floor, out _);

    private bool FloorIn(int cx, int cz, float y, float up, float down, out float floor, out bool tight)
    {
        int tx = Div(cx), tz = Div(cz);
        var tile = TileAt(tx, tz);
        int c = (cz - tz * Size) * Size + cx - tx * Size;
        floor = 0; tight = false;
        float best = float.MaxValue;
        for (int i = tile.First[c]; i < tile.First[c + 1]; i++)
        {
            float d = tile.Y[i] - y;
            if (d > up || d < -down || MathF.Abs(d) >= best) continue;
            best = MathF.Abs(d); floor = tile.Y[i]; tight = tile.Tight[i];
        }
        return best < float.MaxValue;
    }

    public float? Floor(float x, float z, float y) =>
        FloorIn(CellOf(x), CellOf(z), y, 1.2f, 2.5f, out float floor) ? floor : null;

    public bool CanSee(Vector3 from, Vector3 to)
    {
        float length = Vector3.Distance(from, to);
        int steps = Math.Max(1, (int)(length / 3));
        for (int i = 1; i < steps; i++)
        {
            Vector3 at = Vector3.Lerp(from, to, i / (float)steps);
            if (_land(at.X, at.Z) is not float height || height > at.Y) return false;
        }
        return !structures.Blocks(from, to);
    }

    public bool CanWalk(Vector3 from, Vector3 to, out Vector3 reached) => Go(from, to, Climb, out reached);
    public bool CanHop(Vector3 from, Vector3 to, out Vector3 reached) => Go(from, to, Hop, out reached);

    /// <summary>A body is wider than a point: where a wall is closer than its shoulder, how far to step aside.</summary>
    public Vector3 Clearance(Vector3 at)
    {
        int cx = CellOf(at.X), cz = CellOf(at.Z);
        if (!FloorIn(cx, cz, at.Y, 0.3f, 0.3f, out _, out bool tight) || !tight) return default;
        bool Free(int dx, int dz) => FloorIn(cx + dx, cz + dz, at.Y, Climb, 1.4f, out _);
        float x = (Free(1, 0) ? 1 : 0) - (Free(-1, 0) ? 1 : 0), z = (Free(0, 1) ? 1 : 0) - (Free(0, -1) ? 1 : 0);
        // Walls on both sides: the middle of the gap is where he is.
        return x == 0 && z == 0 ? default : Vector3.Normalize(new(x, 0, z));
    }

    private bool Go(Vector3 from, Vector3 to, float climb, out Vector3 reached)
    {
        reached = from;
        Vector2 delta = new(to.X - from.X, to.Z - from.Z);
        int steps = Math.Max(1, (int)MathF.Ceiling(delta.Length() / Step));
        for (int i = 1; i <= steps; i++)
        {
            float x = from.X + delta.X * i / steps, z = from.Z + delta.Y * i / steps;
            // A body already standing close to a wall may still leave it.
            if (!FloorIn(CellOf(x), CellOf(z), reached.Y, climb, 1.4f, out float y)) return false;
            reached = new(x, y, z);
        }
        return true;
    }

    // ---- local A* ----------------------------------------------------------------------------

    private readonly Dictionary<(int X, int Z, int Y), (float Cost, (int X, int Z, int Y) From, float Floor)> _known = [];
    private readonly PriorityQueue<(int X, int Z, int Y), float> _open = new();
    private readonly HashSet<(int X, int Z, int Y)> _closed = [];
    private static readonly (int X, int Z)[] Around = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    public List<Vector3>? Path(Vector3 from, Vector3 to, int budget = 6000) => Search(from, to, budget, false);
    public List<Vector3>? Escape(Vector3 from, Vector3 to, int budget = 9000) => Search(from, to, budget, true);

    private List<Vector3>? Search(Vector3 from, Vector3 to, int budget, bool escape)
    {
        // Two cells per move keeps the search small and still fits a 1 m doorway.
        const int stride = 2;
        _known.Clear(); _open.Clear(); _closed.Clear();
        int sx = CellOf(from.X), sz = CellOf(from.Z);
        if (!FloorIn(sx, sz, from.Y, 1.2f, 2.5f, out float startY)) startY = from.Y;
        static int Level(float y) => (int)MathF.Floor(y / 1.5f);
        (int X, int Z, int Y) start = (sx, sz, Level(startY)), best = start;
        float goalX = to.X / Step, goalZ = to.Z / Step;
        float Far(int x, int z, float y)
        {
            float dx = MathF.Abs(goalX - x), dz = MathF.Abs(goalZ - z);
            // Escaping: away from the start counts, a little less so when it is also away from the goal.
            if (escape) return -MathF.Sqrt((x - sx) * (x - sx) + (z - sz) * (z - sz)) + 0.25f * MathF.Sqrt(dx * dx + dz * dz);
            return MathF.Max(dx, dz) + 0.414f * MathF.Min(dx, dz) + MathF.Abs(to.Y - y) * 3;
        }
        float bestFar = Far(sx, sz, startY);
        _known[start] = (0, start, startY);
        _open.Enqueue(start, bestFar);
        while (budget-- > 0 && _open.TryDequeue(out var at, out _))
        {
            if (!_closed.Add(at)) continue;
            var (cost, _, y) = _known[at];
            float far = Far(at.X, at.Z, y);
            if (far < bestFar) { bestFar = far; best = at; }
            if (!escape && MathF.Abs(goalX - at.X) <= stride && MathF.Abs(goalZ - at.Z) <= stride && MathF.Abs(to.Y - y) < 1.5f) { best = at; break; }
            foreach (var (dx, dz) in Around)
            {
                float floor = y, edge = 0;
                int gone = 0;
                for (int n = 1; n <= stride; n++)
                {
                    bool ok = FloorIn(at.X + dx * n, at.Z + dz * n, floor, Hop, 1.4f, out float step, out bool tight);
                    // No cutting across the corner of a door frame.
                    if (ok && dx != 0 && dz != 0)
                        ok = FloorIn(at.X + dx * n, at.Z + dz * (n - 1), floor, Hop, 1.4f, out _)
                            && FloorIn(at.X + dx * (n - 1), at.Z + dz * n, floor, Hop, 1.4f, out _);
                    if (!ok) break;
                    if (step - floor > Climb) edge += 8;
                    if (tight) edge += 1.5f;       // brushing along walls is allowed, not preferred
                    floor = step; gone = n;
                }
                if (gone == 0) continue;
                (int X, int Z, int Y) to2 = (at.X + dx * gone, at.Z + dz * gone, Level(floor));
                float total = cost + (dx != 0 && dz != 0 ? 1.414f : 1) * gone + MathF.Abs(floor - y) * 2 + edge;
                if (_closed.Contains(to2) || _known.TryGetValue(to2, out var old) && old.Cost <= total) continue;
                _known[to2] = (total, at, floor);
                _open.Enqueue(to2, escape ? total : total + Far(to2.X, to2.Z, floor) * 1.1f);
            }
        }
        if (best == start) return null;
        var path = new List<Vector3>();
        for (var at = best; at != start; at = _known[at].From)
            path.Add(new((at.X + 0.5f) * Step, _known[at].Floor, (at.Z + 0.5f) * Step));
        path.Reverse();
        // Pull the string: drop waypoints that a straight walk already covers.
        var kept = new List<Vector3>();
        Vector3 here = new(from.X, startY, from.Z);
        for (int i = 0; i < path.Count;)
        {
            int far = i;
            for (int j = Math.Min(path.Count - 1, i + 24); j > i; j = i + (j - i) / 2)
                if (CanWalk(here, path[j], out var end) && MathF.Abs(end.Y - path[j].Y) < 0.6f) { far = j; break; }
            kept.Add(here = path[far]);
            i = far + 1;
        }
        return kept;
    }
}
