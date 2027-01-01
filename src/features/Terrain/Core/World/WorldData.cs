#nullable disable
namespace Terrain;

/// <summary>
/// The generated world: a square grid of height samples plus per-sample and per-cell layers. This is the hub the
/// generator fills, the terrain node draws and gameplay reads. Samples are row-major, index = z * Samples + x;
/// sample (x, z) sits at (x * SampleSpacing, z * SampleSpacing) metres.
/// </summary>
public sealed class WorldData
{
    public WorldData(int samples, float sampleSpacing, int samplesPerCell)
    {
        if (samples < 2 || samplesPerCell < 1) throw new ArgumentOutOfRangeException(nameof(samples));
        Samples = samples;
        SampleSpacing = sampleSpacing;
        SamplesPerCell = samplesPerCell;
        Cells = (samples - 1) / samplesPerCell;
        Height = new float[samples * samples];
        LandMask = new float[samples * samples];
        Band = new byte[samples * samples];
        CellZone = new short[Cells * Cells];
        Array.Fill(CellZone, (short)-1);
        Temperature = new float[samples * samples];
        Moisture = new float[samples * samples];
        Region = new short[samples * samples];
        Ridge = new float[samples * samples];
        Wall = new float[samples * samples];
        Path = new float[samples * samples];
        RoadEdge = new float[samples * samples];
        Bridge = new bool[samples * samples];
        Deck = new float[samples * samples];
        Array.Fill(RoadEdge, float.MaxValue);
    }

    /// <summary>Samples per side.</summary>
    public int Samples { get; }
    public float SampleSpacing { get; }
    public int SamplesPerCell { get; }
    public float CellSize => SamplesPerCell * SampleSpacing;
    /// <summary>Whole cells per side.</summary>
    public int Cells { get; }
    public float Size => (Samples - 1) * SampleSpacing;

    /// <summary>Height in metres; y = 0 is sea level.</summary>
    public float[] Height { get; }
    /// <summary>0 = open sea, 1 = island interior. Written by the shape stage, read by later stages.</summary>
    public float[] LandMask { get; }
    /// <summary>Palette band index per sample.</summary>
    public byte[] Band { get; }
    /// <summary>Zone index per cell, -1 outside every zone (decor).</summary>
    public short[] CellZone { get; }
    public string[] ZoneIds { get; set; } = [];
    public string[] BandNames { get; set; } = [];

    /// <summary>Erosion ridge map per sample: +1 on gully crests, -1 in creases, 0 where nothing was eroded.</summary>
    public float[] Ridge { get; }
    /// <summary>
    /// Layout graph walls per sample: 0 on the plan's open ground, rising to 1 half a wall width into a wall. 0 without
    /// a graph.
    /// </summary>
    public float[] Wall { get; }
    /// <summary>
    /// Layout graph roads per sample: 1 on a road, fading to 0 a few metres past its edge. 0 without a graph.
    /// </summary>
    public float[] Path { get; }
    /// <summary>
    /// Layout graph roads per sample: metres past the nearest road's edge, negative on the road, for painting a road
    /// edge that follows the road and not the sample grid. <see cref="float.MaxValue"/> where no road is near.
    /// </summary>
    public float[] RoadEdge { get; }
    /// <summary>The layout's rivers, each with its course in metres on this map.</summary>
    public IReadOnlyList<(RiverDefinition River, List<System.Numerics.Vector2> Course)> Rivers { get; set; } = [];
    /// <summary>Samples a bridge carries a road over.</summary>
    public bool[] Bridge { get; }
    /// <summary>Height of the bridge's deck, metres, where <see cref="Bridge"/> says there is one.</summary>
    public float[] Deck { get; }
    /// <summary>
    /// Metres from the map's corner to this world's, along x and z: below 0 with land beyond the map. Positions are the map's.
    /// </summary>
    public float Origin { get; init; }
    /// <summary>First and last sample, along x and z, of the square another world fills; nothing is drawn inside it.</summary>
    public (int From, int To) Hole { get; init; }
    /// <summary>
    /// The map with the first metres of the land beyond it, as fine as the map: what is drawn. Null where there is none.
    /// </summary>
    public WorldData Apron { get; set; }
    /// <summary>The coarse land beyond the map; null where there is sea.</summary>
    public WorldData Surround { get; set; }
    /// <summary>The painted land this world was taken from; null for generated ground.</summary>
    public PaintedLand Land { get; set; }
    /// <summary>The layout graph as laid out for this seed; null for a layout without one.</summary>
    public GraphPlan Plan { get; set; }
    /// <summary>0 cold .. 1 hot, per sample.</summary>
    public float[] Temperature { get; }
    /// <summary>0 dry .. 1 wet, per sample.</summary>
    public float[] Moisture { get; }
    /// <summary>Voronoi region per sample.</summary>
    public short[] Region { get; }
    /// <summary>Region centres in metres (before warping).</summary>
    public (float x, float z)[] RegionCentres { get; set; } = [];
    /// <summary>Metres over which neighbouring regions' foliage interleaves.</summary>
    public float RegionBlend { get; set; }
    /// <summary>Mean temperature and moisture of each region's land, or NaN for a region with no land.</summary>
    public (float temperature, float moisture)[] RegionClimate { get; set; } = [];
    /// <summary>Index into <see cref="BiomeIds"/> per region, -1 for none.</summary>
    public short[] RegionBiome { get; set; } = [];
    /// <summary>Regional foliage set ids, in the level's order.</summary>
    public string[] BiomeIds { get; set; } = [];

    /// <summary>Biome at a sample, -1 for none.</summary>
    public int BiomeAt(int x, int z)
    {
        int r = Region[z * Samples + x];
        return r >= 0 && r < RegionBiome.Length ? RegionBiome[r] : -1;
    }

    /// <summary>Biome at a position in metres (nearest sample, clamped to the map).</summary>
    public int BiomeAt(float xm, float zm) =>
        BiomeAt(Nearest(xm), Nearest(zm));

    /// <summary>The sample nearest to a position in metres, along x or z.</summary>
    public int Nearest(float metres) => Math.Clamp((int)MathF.Round((metres - Origin) / SampleSpacing), 0, Samples - 1);

    /// <summary>The cell at a position in metres, along x or z.</summary>
    public int Cell(float metres) => Math.Clamp((int)((metres - Origin) / CellSize), 0, Cells - 1);

    /// <summary>Metres past this world's nearest edge; 0 or less on it.</summary>
    public float Past(float xm, float zm) =>
        MathF.Max(MathF.Max(Origin - xm, xm - Origin - Size), MathF.Max(Origin - zm, zm - Origin - Size));

    public int Index(int x, int z) => z * Samples + x;
    public float H(int x, int z) => Height[z * Samples + x];

    public bool IsPlayable(int cx, int cz) => CellZone[cz * Cells + cx] >= 0;

    /// <summary>Mean height of every sample on and inside the cell's border.</summary>
    public float CellHeight(int cx, int cz)
    {
        int x0 = cx * SamplesPerCell, z0 = cz * SamplesPerCell;
        float sum = 0;
        for (int z = z0; z <= z0 + SamplesPerCell; z++)
            for (int x = x0; x <= x0 + SamplesPerCell; x++)
                sum += Height[z * Samples + x];
        return sum / ((SamplesPerCell + 1) * (SamplesPerCell + 1));
    }

    /// <summary>Lowest and highest sample on the cell, which is what a building footprint has to sit on.</summary>
    public (float min, float max) CellRange(int cx, int cz)
    {
        int x0 = cx * SamplesPerCell, z0 = cz * SamplesPerCell;
        float lo = float.MaxValue, hi = float.MinValue;
        for (int z = z0; z <= z0 + SamplesPerCell; z++)
            for (int x = x0; x <= x0 + SamplesPerCell; x++)
            {
                float h = Height[z * Samples + x];
                lo = MathF.Min(lo, h);
                hi = MathF.Max(hi, h);
            }
        return (lo, hi);
    }

    /// <summary>Per-cell flags for the given footprints (x, z, sizeX, sizeZ, in the map's cells), clipped to this world.</summary>
    public bool[] CellMask(IEnumerable<(int x, int z, int sx, int sz)> footprints)
    {
        var mask = new bool[Cells * Cells];
        int before = (int)MathF.Round(-Origin / CellSize);
        foreach (var (x0, z0, sx, sz) in footprints)
            for (int z = Math.Max(0, before + z0); z < Math.Min(Cells, before + z0 + sz); z++)
                for (int x = Math.Max(0, before + x0); x < Math.Min(Cells, before + x0 + sx); x++)
                    mask[z * Cells + x] = true;
        return mask;
    }

    /// <summary>Lowest and highest ground under a footprint of cells (clipped to the map).</summary>
    public (float min, float max) FootprintRange(int cx, int cz, int sizeX, int sizeZ)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (int z = Math.Max(0, cz); z < Math.Min(Cells, cz + sizeZ); z++)
            for (int x = Math.Max(0, cx); x < Math.Min(Cells, cx + sizeX); x++)
            {
                var (a, b) = CellRange(x, z);
                lo = MathF.Min(lo, a);
                hi = MathF.Max(hi, b);
            }
        return (lo, hi);
    }

    /// <summary>
    /// Band of the cell centre sample (cells span an even number of samples, so the centre may fall between them).
    /// </summary>
    public byte CellBand(int cx, int cz)
    {
        int x = Math.Min(cx * SamplesPerCell + SamplesPerCell / 2, Samples - 1);
        int z = Math.Min(cz * SamplesPerCell + SamplesPerCell / 2, Samples - 1);
        return Band[z * Samples + x];
    }

    /// <summary>Bilinear height at a position in metres, clamped to the map.</summary>
    public float HeightAt(float xm, float zm) => Sample(Height, xm, zm);

    /// <summary>
    /// Bilinear value of a per-sample field (Samples² values, like <see cref="Height"/>) at a position in metres,
    /// clamped to the map.
    /// </summary>
    public float Sample(float[] field, float xm, float zm)
    {
        float fx = Math.Clamp((xm - Origin) / SampleSpacing, 0, Samples - 1.001f);
        float fz = Math.Clamp((zm - Origin) / SampleSpacing, 0, Samples - 1.001f);
        int x = (int)fx, z = (int)fz;
        int i = z * Samples + x;
        return Maths.Bilinear(field[i], field[i + 1], field[i + Samples], field[i + Samples + 1], fx - x, fz - z);
    }

    /// <summary>
    /// Height slope (rise per metre along x and z) at a sample, by central differences, one-sided at the edges.
    /// </summary>
    public (float gx, float gz) Slope(int x, int z)
    {
        int xl = Math.Max(0, x - 1), xr = Math.Min(Samples - 1, x + 1);
        int zu = Math.Max(0, z - 1), zd = Math.Min(Samples - 1, z + 1);
        return ((H(xr, z) - H(xl, z)) / ((xr - xl) * SampleSpacing),
            (H(x, zd) - H(x, zu)) / ((zd - zu) * SampleSpacing));
    }

    /// <summary>Up component of the ground normal at a sample: 1 flat, cos(slope angle) in general.</summary>
    public float NormalY(int x, int z)
    {
        var (dx, dz) = Slope(x, z);
        return 1f / MathF.Sqrt(dx * dx + dz * dz + 1f);
    }
}
