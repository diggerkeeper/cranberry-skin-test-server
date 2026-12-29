using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;

namespace Cranberry.Zone.Bots;

/// <summary>
/// Roads and water of the map on a 4 m grid (tools/world/bot_ground.py), and the way from one place to
/// another by road. Immutable after loading, so routes are searched away from the listener thread.
/// </summary>
public sealed class BotGround
{
    private const int Side = 2048, Metres = 4, Half = 4096;
    private const short Dry = short.MinValue;
    /// <summary>A car may leave the road this far; trees are not known, and there are none on a road.</summary>
    public const int Verge = 48;
    private static ReadOnlySpan<byte> Magic => "CBGRND2\0"u8;
    private readonly byte[] _road;           // 0 on the road, otherwise the distance to it in cells, at most 255
    private readonly short[] _water;
    private readonly short[] _surface;       // 1/32 m

    private BotGround(byte[] road, short[] surface, short[] water) => (_road, _surface, _water) = (road, surface, water);

    public static string DefaultPath => Path.Combine(BotRules.Folder, "z2-ground.bin");

    public static BotGround Load(string path)
    {
        using var file = File.OpenRead(path);
        Span<byte> magic = stackalloc byte[8];
        file.ReadExactly(magic);
        if (!magic.SequenceEqual(Magic)) throw new InvalidDataException("not a bot ground file");
        using var packed = new GZipStream(file, CompressionMode.Decompress);
        short[] surface = Read(packed), water = Read(packed);
        return new(Distances(surface), surface, water);
    }

    private static short[] Read(Stream packed)
    {
        var raw = new byte[Side * Side * 2];
        packed.ReadExactly(raw);
        var values = new short[Side * Side];
        for (int i = 0; i < values.Length; i++) values[i] = BinaryPrimitives.ReadInt16LittleEndian(raw.AsSpan(i * 2));
        return values;
    }

    private static byte[] Distances(short[] road)
    {
        var far = new byte[road.Length];
        for (int i = 0; i < far.Length; i++) far[i] = road[i] != Dry ? (byte)0 : (byte)255;
        // Two sweeps of a city-block distance: close enough for a verge.
        for (int z = 0; z < Side; z++)
            for (int x = 0; x < Side; x++)
            {
                int i = z * Side + x, best = far[i];
                if (x > 0) best = Math.Min(best, far[i - 1] + 1);
                if (z > 0) best = Math.Min(best, far[i - Side] + 1);
                far[i] = (byte)best;
            }
        for (int z = Side - 1; z >= 0; z--)
            for (int x = Side - 1; x >= 0; x--)
            {
                int i = z * Side + x, best = far[i];
                if (x < Side - 1) best = Math.Min(best, far[i + 1] + 1);
                if (z < Side - 1) best = Math.Min(best, far[i + Side] + 1);
                far[i] = (byte)best;
            }
        return far;
    }

    public static int Cell(float x, float z)
    {
        int i = (int)MathF.Floor((x + Half) / Metres), j = (int)MathF.Floor((z + Half) / Metres);
        return i < 0 || j < 0 || i >= Side || j >= Side ? -1 : j * Side + i;
    }

    public bool Road(float x, float z) => Cell(x, z) is >= 0 and var c && _road[c] == 0;

    /// <summary>The road's own surface here, between the cells around; null off the road.</summary>
    public float? Surface(float x, float z)
    {
        if (!Road(x, z)) return null;
        float u = (x + Half) / Metres - 0.5f, v = (z + Half) / Metres - 0.5f;
        int i = (int)MathF.Floor(u), j = (int)MathF.Floor(v);
        float sum = 0, weight = 0;
        for (int b = 0; b < 2; b++)
            for (int a = 0; a < 2; a++)
            {
                if (i + a < 0 || j + b < 0 || i + a >= Side || j + b >= Side) continue;
                short y = _surface[(j + b) * Side + i + a];
                if (y == Dry) continue;
                float w = (a == 0 ? 1 - (u - i) : u - i) * (b == 0 ? 1 - (v - j) : v - j) + 1e-4f;
                sum += y * w; weight += w;
            }
        return weight > 0 ? sum / weight / 32 : null;
    }

    /// <summary>Metres to the nearest road, up to about a kilometre.</summary>
    public float ToRoad(float x, float z) => Cell(x, z) is >= 0 and var c ? _road[c] * Metres : float.MaxValue;

    /// <summary>How high the water stands here, or null.</summary>
    public float? Water(float x, float z) => Cell(x, z) is >= 0 and var c && _water[c] != Dry ? _water[c] / 16f : null;

    /// <summary>The road point nearest to a place, within the given distance.</summary>
    public Vector3? NearestRoad(Vector3 at, float within)
    {
        int c = Cell(at.X, at.Z);
        if (c < 0 || _road[c] * Metres > within * 1.5f || _road[c] == 255) return null;
        int x = c % Side, z = c / Side, steps = 0;
        // Downhill on the distance leads to the road.
        while (_road[z * Side + x] != 0 && steps++ < 300)
        {
            int here = _road[z * Side + x];
            if (x > 0 && _road[z * Side + x - 1] < here) x--;
            else if (x < Side - 1 && _road[z * Side + x + 1] < here) x++;
            else if (z > 0 && _road[(z - 1) * Side + x] < here) z--;
            else if (z < Side - 1 && _road[(z + 1) * Side + x] < here) z++;
            else return null;
        }
        return new((x + 0.5f) * Metres - Half, at.Y, (z + 0.5f) * Metres - Half);
    }

    /// <summary>
    /// The way by road, as points about 4 m apart, or null when there is none. Off the road only on the verge,
    /// never through water, a wreck or up a slope a car cannot take. <paramref name="clear"/> tells whether a
    /// straight line is free; it is called from the searching thread.
    /// </summary>
    public List<Vector3>? Route(Vector3 from, Vector3 to, Func<float, float, float?> height, Func<Vector3, Vector3, bool>? clear = null,
        IReadOnlySet<int>? shut = null, int budget = 400_000)
    {
        int start = Cell(from.X, from.Z), goal = Cell(to.X, to.Z);
        if (start < 0 || goal < 0 || _road[goal] * Metres > Verge || _road[start] * Metres > Verge) return null;
        int gx = goal % Side, gz = goal / Side;
        var cost = new Dictionary<int, float> { [start] = 0 };
        var back = new Dictionary<int, int>();
        var open = new PriorityQueue<int, float>();
        open.Enqueue(start, 0);
        var done = new HashSet<int>();
        var level = new Dictionary<int, float> { [start] = from.Y };
        var free = new Dictionary<int, bool>();
        bool Free(int c, float y)
        {
            if (clear is null) return true;
            if (free.TryGetValue(c, out bool known)) return known;
            float x = (c % Side + 0.5f) * Metres - Half, z = (c / Side + 0.5f) * Metres - Half;
            // Bumper height and bonnet height, crosswise.
            return free[c] = clear(new(x - 2, y + 0.6f, z), new(x + 2, y + 0.6f, z)) && clear(new(x, y + 0.6f, z - 2), new(x, y + 0.6f, z + 2))
                && clear(new(x - 1.6f, y + 1.1f, z - 1.6f), new(x + 1.6f, y + 1.1f, z + 1.6f)) && clear(new(x - 1.6f, y + 1.1f, z + 1.6f), new(x + 1.6f, y + 1.1f, z - 1.6f));
        }
        ReadOnlySpan<int> dx = [1, -1, 0, 0, 1, 1, -1, -1], dz = [0, 0, 1, -1, 1, -1, 1, -1];
        while (open.TryDequeue(out int at, out _) && budget-- > 0)
        {
            if (!done.Add(at)) continue;
            if (at == goal)
            {
                var way = new List<Vector3>();
                for (int c = goal; ; c = back[c])
                {
                    float x = (c % Side + 0.5f) * Metres - Half, z = (c / Side + 0.5f) * Metres - Half;
                    way.Add(new(x, level[c], z));
                    if (c == start) break;
                }
                way.Reverse();
                return Smooth(way);
            }
            int ax = at % Side, az = at / Side;
            float y = level[at];
            for (int d = 0; d < 8; d++)
            {
                int bx = ax + dx[d], bz = az + dz[d];
                if (bx < 0 || bz < 0 || bx >= Side || bz >= Side) continue;
                int next = bz * Side + bx;
                int off = _road[next];
                if (off * Metres > Verge || done.Contains(next) || shut is not null && next != goal && shut.Contains(next)) continue;
                float step = d < 4 ? 1 : 1.414f;
                float price = off == 0 ? 1 : 5;
                if (off == 0 && !Middle(next)) price = 1.5f;       // keep off the kerb
                float land = off == 0 ? _surface[next] / 32f : height((bx + 0.5f) * Metres - Half, (bz + 0.5f) * Metres - Half) ?? y;
                float rise = MathF.Abs(land - y) / (step * Metres);
                if (off != 0)
                {
                    if (_water[next] != Dry && _water[next] / 16f > land + 0.4f || rise > 0.4f) continue;
                    price += rise * 10;
                }
                if (next != goal && !Free(next, land)) continue;
                foreach (int beside in (ReadOnlySpan<int>)[next - 1, next + 1, next - Side, next + Side])
                    if (free.TryGetValue(beside, out bool open4) && !open4) { price += 2; break; }
                if (rise > 0.5f) continue;
                float sum = cost[at] + step * price;
                if (cost.TryGetValue(next, out float known) && known <= sum) continue;
                cost[next] = sum; back[next] = at; level[next] = land;
                int rx = Math.Abs(bx - gx), rz = Math.Abs(bz - gz);
                open.Enqueue(next, sum + Math.Max(rx, rz) + 0.414f * Math.Min(rx, rz));
            }
        }
        return null;
    }

    private bool Middle(int c)
    {
        int x = c % Side, z = c / Side;
        return x > 0 && z > 0 && x < Side - 1 && z < Side - 1 && _road[c - 1] == 0 && _road[c + 1] == 0 && _road[c - Side] == 0 && _road[c + Side] == 0;
    }

    /// <summary>The grid's stairs become curves.</summary>
    private static List<Vector3> Smooth(List<Vector3> way)
    {
        for (int round = 0; round < 6; round++)
        {
            Vector3 before = way[0];
            for (int i = 1; i < way.Count - 1; i++)
            {
                Vector3 here = way[i];
                way[i] = (before + here * 2 + way[i + 1]) / 4;
                before = here;
            }
        }
        return way;
    }
}
