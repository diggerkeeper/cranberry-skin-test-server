using Cranberry.Zone.Loot;

namespace Cranberry.Zone.Bots;

/// <summary>
/// A 2 m height raster of the whole map. 150 bots are spread over a thousand terrain chunks, far more
/// than the terrain reader keeps inflated, so sight lines and distant walks read this instead.
/// </summary>
public sealed class BotLand
{
    private const int Metres = 2, Side = 4097, Half = 4096;
    private readonly short[] _heights = new short[Side * Side];

    /// <summary>In deep water people swim: the ground there is what keeps the shoulders above it.</summary>
    public const float Draught = 1.35f;

    public static BotLand Build(AirdropTerrain terrain, BotGround? ground = null)
    {
        var land = new BotLand();
        // Chunk by chunk, so every one of them is inflated once only.
        for (int bz = 0; bz < 32; bz++)
            for (int bx = 0; bx < 32; bx++)
                for (int z = bz * 128; z < bz * 128 + (bz == 31 ? 129 : 128); z++)
                    for (int x = bx * 128; x < bx * 128 + (bx == 31 ? 129 : 128); x++)
                        if (terrain.TryGetHeight(x * Metres - Half, z * Metres - Half, out float y))
                        {
                            if (ground?.Water(x * Metres - Half, z * Metres - Half) is float level) y = MathF.Max(y, level - Draught);
                            land._heights[z * Side + x] = (short)MathF.Round(y * 32);
                        }
        return land;
    }

    public float? Height(float x, float z)
    {
        float u = (x + Half) / Metres, v = (z + Half) / Metres;
        if (!(u >= 0 && v >= 0 && u < Side - 1 && v < Side - 1)) return null;
        int i = (int)u, j = (int)v, at = j * Side + i;
        u -= i; v -= j;
        float near = _heights[at] + (_heights[at + 1] - _heights[at]) * u;
        float far = _heights[at + Side] + (_heights[at + Side + 1] - _heights[at + Side]) * u;
        return (near + (far - near) * v) / 32;
    }
}
