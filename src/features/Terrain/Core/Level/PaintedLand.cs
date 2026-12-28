using System.Buffers.Binary;
using System.Numerics;

namespace Terrain;

/// <summary>
/// A layout's "land": ground modelled and painted elsewhere (tools/blender/game_level.py) in place of generated ground.
/// </summary>
public sealed class LandDefinition
{
    /// <summary>Height samples a side; the level's size and sample spacing must give the same.</summary>
    public int Samples { get; set; }
    /// <summary>Colour texels a side.</summary>
    public int Texels { get; set; }
    /// <summary>What stands on it, added to the level's own.</summary>
    public List<InstanceDefinition> Instances { get; set; } = [];
    public List<PlacementDefinition> Placements { get; set; } = [];
}

/// <summary>A painted land's data (data/layouts/{id}.land).</summary>
public sealed class PaintedLand
{
    public required float[] Height { get; init; }
    /// <summary>How thick grass grows, 0..255 a sample.</summary>
    public required byte[] Green { get; init; }
    /// <summary>The ground's colours, sRGB, three bytes a texel.</summary>
    public required byte[] Colour { get; init; }
    public required int Texels { get; init; }

    /// <summary>Heights as little-endian floats, then the grass, then the colours; throws when the size is not the definition's.</summary>
    public static PaintedLand Parse(LandDefinition def, ReadOnlySpan<byte> file)
    {
        int n = def.Samples * def.Samples, colours = def.Texels * def.Texels * 3;
        if (n == 0 || colours == 0 || file.Length != n * 5 + colours)
            throw new ArgumentException($"land: {file.Length} bytes, not the {n * 5 + colours} its layout asks for");
        var height = new float[n];
        for (int i = 0; i < n; i++) height[i] = BinaryPrimitives.ReadSingleLittleEndian(file[(i * 4)..]);
        return new PaintedLand
        {
            Height = height, Green = file.Slice(n * 4, n).ToArray(), Colour = file[(n * 5)..].ToArray(), Texels = def.Texels,
        };
    }

    /// <summary>Linear colour at a place on the map (0..1 along x and z): the mean of the texels round it.</summary>
    public Vector3 ColourAt(float u, float v)
    {
        int x = Math.Clamp((int)(u * Texels), 1, Texels - 2), z = Math.Clamp((int)(v * Texels), 1, Texels - 2);
        var sum = Vector3.Zero;
        for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int i = ((z + dz) * Texels + x + dx) * 3;
                sum += Maths.ToLinear(new Vector3(Colour[i], Colour[i + 1], Colour[i + 2]) / 255f);
            }
        return sum / 9f;
    }
}
