using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Cranberry.Zone.Bots;

/// <summary>
/// The buildings, walls, fences and props of Z2 as bots know them: vertical spans in 0.25 m
/// columns, derived by <c>tools/world/bot_structures.py</c>. Immutable once loaded, so it may be
/// read from any thread. SpeedTree trees and boulders are not part of the source data.
/// </summary>
public sealed class BotStructures
{
    public const string FileName = "z2-structures.bin";
    private const float Cell = 0.25f, Unit = 1f / 16;
    private const int GridCells = 1024, GridMetres = 8, Half = GridCells * GridMetres / 2;

    private readonly record struct Block(byte Flags, short X, short Z, byte Width, byte Depth, int Columns, float Low, float High)
    {
        public bool SeeThrough => (Flags & 1) != 0;
        /// <summary>A road, a floor or a pavement: feet stand on it and wheels roll over it.</summary>
        public bool Surface => (Flags & 2) != 0;
    }

    private readonly struct Placed(int block, Vector3 at, Vector3 ax, Vector3 ay, Vector3 az, Vector3 scale, Vector3 low, Vector3 high)
    {
        public readonly int Block = block;
        public readonly Vector3 At = at, X = ax, Y = ay, Z = az, Scale = scale, Low = low, High = high;
    }

    private readonly Block[] _blocks;
    private readonly int[] _first;      // span index per column, one extra entry per block
    private readonly short[] _spans;    // low, high
    private readonly Placed[] _placed;
    private readonly int[] _cellStart;
    private readonly int[] _cellItems;

    public int Count => _placed.Length;
    public static BotStructures Empty { get; } = new([], [], [], [], new int[GridCells * GridCells + 1], []);

    private BotStructures(Block[] blocks, int[] first, short[] spans, Placed[] placed, int[] cellStart, int[] cellItems) =>
        (_blocks, _first, _spans, _placed, _cellStart, _cellItems) = (blocks, first, spans, placed, cellStart, cellItems);

    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "Data", "Bots", FileName);

    public static BotStructures Load(string path)
    {
        using var file = File.OpenRead(path);
        Span<byte> magic = stackalloc byte[8];
        file.ReadExactly(magic);
        if (!magic.SequenceEqual("CBBOTS1\0"u8)) throw new InvalidDataException("not a bot structure map: " + path);
        using var body = new MemoryStream();
        using (var zip = new GZipStream(file, CompressionMode.Decompress)) zip.CopyTo(body);
        return Parse(body.GetBuffer().AsSpan(0, (int)body.Length));
    }

    public static BotStructures Parse(ReadOnlySpan<byte> data)
    {
        int at = 0;
        int blockCount = MemoryMarshal.Read<int>(data), rows = MemoryMarshal.Read<int>(data[4..]);
        at = 8;
        if (blockCount is < 0 or > 65535 || rows is < 0 or > 2_000_000) throw new InvalidDataException("bad bot structure counts");
        var blocks = new Block[blockCount];
        var first = new List<int>();
        var spans = new List<short>();
        for (int b = 0; b < blockCount; b++)
        {
            byte flags = data[at], width = data[at + 5], depth = data[at + 6];
            short x = MemoryMarshal.Read<short>(data[(at + 1)..]), z = MemoryMarshal.Read<short>(data[(at + 3)..]);
            at += 7;
            int columns = first.Count;
            short low = short.MaxValue, high = short.MinValue;
            for (int c = width * depth; c > 0; c--)
            {
                first.Add(spans.Count / 2);
                for (int n = data[at++]; n > 0; n--, at += 4)
                {
                    short lo = MemoryMarshal.Read<short>(data[at..]), hi = MemoryMarshal.Read<short>(data[(at + 2)..]);
                    spans.Add(lo); spans.Add(hi);
                    low = Math.Min(low, lo); high = Math.Max(high, hi);
                }
            }
            first.Add(spans.Count / 2);
            blocks[b] = new(flags, x, z, width, depth, columns, low * Unit, high * Unit);
        }
        var placed = new Placed[rows];
        for (int i = 0; i < rows; i++, at += 38)
        {
            int block = MemoryMarshal.Read<ushort>(data[at..]);
            var f = MemoryMarshal.Cast<byte, float>(data.Slice(at + 2, 36).ToArray());
            placed[i] = Place(blocks[block], block, new(f[0], f[1], f[2]), f[3], f[4], f[5], new(f[6], f[7], f[8]));
        }
        if (at != data.Length) throw new InvalidDataException("trailing bytes in the bot structure map");

        var start = new int[GridCells * GridCells + 1];
        foreach (var p in placed) Cells(p, (cell, _) => start[cell + 1]++, 0);
        for (int i = 1; i < start.Length; i++) start[i] += start[i - 1];
        var items = new int[start[^1]];
        var fill = (int[])start.Clone();
        for (int i = 0; i < placed.Length; i++) Cells(placed[i], (cell, row) => items[fill[cell]++] = row, i);
        return new(blocks, [.. first], [.. spans], placed, start, items);
    }

    private static void Cells(in Placed p, Action<int, int> each, int row)
    {
        for (int z = Grid(p.Low.Z); z <= Grid(p.High.Z); z++)
            for (int x = Grid(p.Low.X); x <= Grid(p.High.X); x++) each(z * GridCells + x, row);
    }

    private static int Grid(float v) => Math.Clamp((int)MathF.Floor((v + Half) / GridMetres), 0, GridCells - 1);

    // The ZONE heading/pitch/roll conversion of tools/world/vehicle_geometry.py.
    private static Placed Place(in Block block, int index, Vector3 at, float heading, float pitch, float roll, Vector3 scale)
    {
        float c1 = MathF.Cos(heading / 2), s1 = MathF.Sin(heading / 2), c2 = MathF.Cos(pitch / 2), s2 = MathF.Sin(pitch / 2);
        float c3 = MathF.Cos(-roll / 2), s3 = MathF.Sin(-roll / 2);
        float x = c1 * s2 * c3 - s1 * c2 * s3, y = s1 * c2 * c3 + c1 * s2 * s3;
        float z = -(c1 * c2 * s3 + s1 * s2 * c3), w = c1 * c2 * c3 - s1 * s2 * s3;
        Vector3 ax = new(1 - 2 * (y * y + z * z), 2 * (x * y + z * w), 2 * (x * z - y * w));
        Vector3 ay = new(2 * (x * y - z * w), 1 - 2 * (x * x + z * z), 2 * (y * z + x * w));
        Vector3 az = new(2 * (x * z + y * w), 2 * (y * z - x * w), 1 - 2 * (x * x + y * y));
        scale = Vector3.Max(scale, new Vector3(0.01f));
        Vector3 low = new(float.MaxValue), high = new(float.MinValue);
        for (int corner = 0; corner < 8; corner++)
        {
            Vector3 p = new((block.X + ((corner & 1) != 0 ? block.Width : 0)) * Cell, (corner & 2) != 0 ? block.High : block.Low,
                (block.Z + ((corner & 4) != 0 ? block.Depth : 0)) * Cell);
            p *= scale;
            Vector3 world = at + ax * p.X + ay * p.Y + az * p.Z;
            low = Vector3.Min(low, world); high = Vector3.Max(high, world);
        }
        return new(index, at, ax, ay, az, scale, low, high);
    }

    /// <summary>True when something solid stands between the two points. Glass and wire mesh count only for bodies.</summary>
    public bool Blocks(Vector3 from, Vector3 to, bool body = false, bool wheels = false)
    {
        Vector3 along = to - from;
        float length = along.Length();
        if (!(length > 0.01f) || _placed.Length == 0) return false;
        // Grid walk: only the 8 m squares the line really crosses.
        float ox = (from.X + Half) / GridMetres, oz = (from.Z + Half) / GridMetres;
        float vx = along.X / GridMetres, vz = along.Z / GridMetres;
        int x = Grid(from.X), z = Grid(from.Z), ex = Grid(to.X), ez = Grid(to.Z);
        int sx = vx >= 0 ? 1 : -1, sz = vz >= 0 ? 1 : -1;
        float dx = MathF.Abs(vx) < 1e-6f ? float.PositiveInfinity : 1 / MathF.Abs(vx);
        float dz = MathF.Abs(vz) < 1e-6f ? float.PositiveInfinity : 1 / MathF.Abs(vz);
        float nx = float.IsInfinity(dx) ? dx : (sx > 0 ? x + 1 - ox : ox - x) * dx;
        float nz = float.IsInfinity(dz) ? dz : (sz > 0 ? z + 1 - oz : oz - z) * dz;
        Vector3 inverse = Vector3.One / along;
        for (int guard = Math.Abs(ex - x) + Math.Abs(ez - z) + 1; guard > 0; guard--)
        {
            int cell = z * GridCells + x;
            for (int i = _cellStart[cell]; i < _cellStart[cell + 1]; i++)
            {
                ref readonly Placed p = ref _placed[_cellItems[i]];
                Vector3 a = (p.Low - from) * inverse, b = (p.High - from) * inverse;
                Vector3 near = Vector3.Min(a, b), far = Vector3.Max(a, b);
                if (MathF.Max(0, MathF.Max(near.X, MathF.Max(near.Y, near.Z))) > MathF.Min(1, MathF.Min(far.X, MathF.Min(far.Y, far.Z)))) continue;
                ref readonly Block block = ref _blocks[p.Block];
                if (!body && block.SeeThrough || wheels && block.Surface) continue;
                if (Clip(from, along, p.Low, p.High, out float t0, out float t1)
                    && Hits(p, block, from + along * t0, from + along * t1)) return true;
            }
            if (nx <= nz) { x += sx; nx += dx; } else { z += sz; nz += dz; }
            if ((uint)x >= GridCells || (uint)z >= GridCells) return false;
        }
        return false;
    }

    private static bool Clip(Vector3 from, Vector3 along, Vector3 low, Vector3 high, out float t0, out float t1)
    {
        t0 = 0; t1 = 1;
        for (int axis = 0; axis < 3; axis++)
        {
            float d = along[axis], o = from[axis];
            if (MathF.Abs(d) < 1e-7f) { if (o < low[axis] || o > high[axis]) return false; continue; }
            float a = (low[axis] - o) / d, b = (high[axis] - o) / d;
            if (a > b) (a, b) = (b, a);
            t0 = MathF.Max(t0, a); t1 = MathF.Min(t1, b);
            if (t0 > t1) return false;
        }
        return true;
    }

    private static Vector3 Local(in Placed p, Vector3 world)
    {
        Vector3 d = world - p.At;
        return new Vector3(Vector3.Dot(d, p.X), Vector3.Dot(d, p.Y), Vector3.Dot(d, p.Z)) / p.Scale;
    }

    private bool Hits(in Placed p, in Block block, Vector3 from, Vector3 to)
    {
        Vector3 a = Local(p, from), b = Local(p, to);
        a.X = a.X / Cell - block.X; b.X = b.X / Cell - block.X;
        a.Z = a.Z / Cell - block.Z; b.Z = b.Z / Cell - block.Z;
        a.Y /= Unit; b.Y /= Unit;
        Vector3 d = b - a;
        int x = (int)MathF.Floor(a.X), z = (int)MathF.Floor(a.Z), ex = (int)MathF.Floor(b.X), ez = (int)MathF.Floor(b.Z);
        int sx = d.X >= 0 ? 1 : -1, sz = d.Z >= 0 ? 1 : -1;
        float dx = MathF.Abs(d.X) < 1e-6f ? float.PositiveInfinity : 1 / MathF.Abs(d.X);
        float dz = MathF.Abs(d.Z) < 1e-6f ? float.PositiveInfinity : 1 / MathF.Abs(d.Z);
        float nx = float.IsInfinity(dx) ? dx : (sx > 0 ? x + 1 - a.X : a.X - x) * dx;
        float nz = float.IsInfinity(dz) ? dz : (sz > 0 ? z + 1 - a.Z : a.Z - z) * dz;
        float t = 0;
        for (int guard = Math.Abs(ex - x) + Math.Abs(ez - z) + 2; guard > 0; guard--)
        {
            float next = MathF.Min(1, MathF.Min(nx, nz));
            if ((uint)x < block.Width && (uint)z < block.Depth)
            {
                float y0 = a.Y + d.Y * t, y1 = a.Y + d.Y * next;
                if (y0 > y1) (y0, y1) = (y1, y0);
                int column = block.Columns + z * block.Width + x;
                for (int s = _first[column]; s < _first[column + 1]; s++)
                    if (_spans[s * 2] <= y1 && _spans[s * 2 + 1] >= y0) return true;
            }
            if (next >= 1) return false;
            t = next;
            if (nx <= nz) { x += sx; nx += dx; } else { z += sz; nz += dz; }
        }
        return false;
    }

    /// <summary>Reports every solid (low, high) over a square of world columns. Tilt is taken as a shear, which holds for fences on slopes.</summary>
    public void Fill(float x0, float z0, int size, float step, Action<int, float, float> solid)
    {
        float edge = size * step;
        for (int gz = Grid(z0); gz <= Grid(z0 + edge); gz++)
            for (int gx = Grid(x0); gx <= Grid(x0 + edge); gx++)
            {
                int cell = gz * GridCells + gx;
                // A piece spanning several grid cells is met more than once; its spans merge to the same result.
                for (int i = _cellStart[cell]; i < _cellStart[cell + 1]; i++)
                {
                    ref readonly Placed p = ref _placed[_cellItems[i]];
                    if (p.High.X < x0 || p.Low.X > x0 + edge || p.High.Z < z0 || p.Low.Z > z0 + edge) continue;
                    if (gx != Math.Max(Grid(p.Low.X), Grid(x0)) || gz != Math.Max(Grid(p.Low.Z), Grid(z0))) continue;
                    FillPiece(p, x0, z0, size, step, solid);
                }
            }
    }

    private void FillPiece(in Placed p, float x0, float z0, int size, float step, Action<int, float, float> solid)
    {
        ref readonly Block block = ref _blocks[p.Block];
        float a = p.X.X * p.Scale.X, b = p.Z.X * p.Scale.Z, c = p.X.Z * p.Scale.X, d = p.Z.Z * p.Scale.Z;
        float det = a * d - b * c;
        if (MathF.Abs(det) < 0.05f * p.Scale.X * p.Scale.Z || p.Y.Y < 0.3f) return;   // lies on its side
        int xa = Math.Max(0, (int)((p.Low.X - x0) / step)), xb = Math.Min(size - 1, (int)((p.High.X - x0) / step));
        int za = Math.Max(0, (int)((p.Low.Z - z0) / step)), zb = Math.Min(size - 1, (int)((p.High.Z - z0) / step));
        float up = p.Y.Y * p.Scale.Y * Unit;
        for (int z = za; z <= zb; z++)
            for (int x = xa; x <= xb; x++)
                for (int sub = 0; sub < 4; sub++)
                {
                    float wx = x0 + (x + ((sub & 1) != 0 ? 0.75f : 0.25f)) * step - p.At.X;
                    float wz = z0 + (z + ((sub & 2) != 0 ? 0.75f : 0.25f)) * step - p.At.Z;
                    float lx = (wx * d - wz * b) / det, lz = (wz * a - wx * c) / det;
                    int cx = (int)MathF.Floor(lx / Cell) - block.X, cz = (int)MathF.Floor(lz / Cell) - block.Z;
                    if ((uint)cx >= block.Width || (uint)cz >= block.Depth) continue;
                    int column = block.Columns + cz * block.Width + cx;
                    float bottom = p.At.Y + p.X.Y * p.Scale.X * lx + p.Z.Y * p.Scale.Z * lz;
                    for (int s = _first[column]; s < _first[column + 1]; s++)
                        solid(z * size + x, bottom + _spans[s * 2] * up, bottom + _spans[s * 2 + 1] * up);
                }
    }
}
