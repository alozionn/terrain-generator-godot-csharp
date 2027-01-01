using System.Numerics;

namespace Terrain;

/// <summary>
/// By ground texture: whether blades grow on it, its average linear colour. By sample: how high the lawn's mound stands.
/// And where the board is, which the definition may keep clear.
/// </summary>
public sealed record GrassPaint(bool[] Grows, Vector3[] Colour, float[] Lift, PlayableField Board, GrassDefinition Def, uint Seed);

/// <summary>What the blades read, four bytes a sample: the grass field's textures.</summary>
public sealed class GrassMaps
{
    /// <summary>Tall grass height is stored as a share of this many metres.</summary>
    public const float MaxHeight = 2f;

    /// <summary>
    /// How thick the grass is, the share of it that is tall, the tall blades' height, how high its mound stands.
    /// </summary>
    public required byte[] Field { get; init; }
    /// <summary>The ground's linear colour, square-rooted so dark greens keep their steps.</summary>
    public required byte[] Ground { get; init; }
    /// <summary>The cover colour the ground shader fades in with distance, and how much of it.</summary>
    public required byte[] Cover { get; init; }
    /// <summary>The tall blades' own linear colour, square-rooted.</summary>
    public required byte[] Tall { get; init; }

    /// <summary>Meshes the blades stand in for: the generated grass clumps, and those the palette names.</summary>
    public static HashSet<string> Replaced(GrassDefinition def, FoliageMeshSetDefinition meshes) =>
        [.. meshes.Meshes.Where(m => m.Scene == "procedural:grass" || def.Replaces.Contains(m.Id)).Select(m => m.Id)];

    public static GrassMaps Build(WorldData w, GroundMaps ground, FoliageResult foliage, GrassPaint paint, FoliageMeshSetDefinition meshes)
    {
        int n = w.Samples;
        var (share, height, colour) = TallGrass(w, foliage, meshes);
        var maps = new GrassMaps
        {
            Field = new byte[n * n * 4], Ground = new byte[n * n * 4], Cover = new byte[n * n * 4], Tall = new byte[n * n * 4],
        };
        var drifts = new Noise(Seeds.Derive(paint.Seed, "drifts"));
        var clusters = paint.Def.Clusters;
        for (int i = 0; i < n * n; i++)
        {
            float x = w.Origin + i % n * w.SampleSpacing, z = w.Origin + i / n * w.SampleSpacing;
            float grows = 0;
            var c = Vector3.Zero;
            for (int k = 0; k < paint.Grows.Length; k++)
            {
                float weight = ground.Weight(i, k);
                if (paint.Grows[k]) grows += weight;
                c += paint.Colour[k] * weight;
            }
            grows = Maths.SmoothStep(0.4f, 0.9f, grows);
            c *= Maths.ToLinear(ground.Tint[i]);
            if (w.Land is { } land) (grows, c) = (land.Green[i] / 255f, land.ColourAt(x / w.Size, z / w.Size));
            float keep = Maths.Lerp(paint.Def.PlayableDensity, 1f, paint.Board.Open(x, z, paint.Def.PlayableFade));
            if (clusters.Threshold > -1f)
                keep *= Maths.SmoothStep(clusters.Threshold, clusters.Threshold + MathF.Max(1e-3f, clusters.Softness),
                    drifts.Fbm(x * clusters.Frequency, z * clusters.Frequency, 2));
            // WHY: blades end with the finely sampled land, so they thin out towards its edge; the ground there is painted as grass
            if (w.Origin < 0f) keep *= Maths.SmoothStep(0f, -w.Origin * 0.5f, -w.Past(x, z));
            maps.Field[i * 4] = Maths.ToByte(grows * keep);
            maps.Field[i * 4 + 1] = Maths.ToByte(share[i]);
            maps.Field[i * 4 + 2] = Maths.ToByte(height[i] / MaxHeight);
            maps.Field[i * 4 + 3] = Maths.ToByte(paint.Lift[i]);
            Put(maps.Ground, i, Vector3.SquareRoot(Vector3.Max(Vector3.Zero, c)));
            Put(maps.Tall, i, Vector3.SquareRoot(colour[i]));
            if (foliage.CoverAmount.Length == 0) continue;
            Put(maps.Cover, i, foliage.CoverColor[i]);
            maps.Cover[i * 4 + 3] = Maths.ToByte(foliage.CoverAmount[i]);
        }
        return maps;
    }

    /// <summary>Where the foliage sets placed clumps of tall grass, as a field: its share of the blades, height and colour.</summary>
    static (float[] share, float[] height, Vector3[] colour) TallGrass(WorldData w, FoliageResult foliage, FoliageMeshSetDefinition meshes)
    {
        const float tallFrom = 0.3f, fullBlades = 18f;
        int n = w.Samples;
        float area = w.SampleSpacing * w.SampleSpacing;
        var (blades, height, colour) = (new float[n * n], new float[n * n], new Vector3[n * n]);
        foreach (var def in meshes.Meshes)
        {
            float h = Maths.Lerp(def.BladeHeight, 0.5f);
            if (def.Scene != "procedural:grass" || h < tallFrom || !foliage.ByMesh.TryGetValue(def.Id, out var placed)) continue;
            var own = Maths.ToLinear(LevelJson.ParseColor(def.Color));
            foreach (var f in placed)
            {
                int i = w.Index(w.Nearest(f.X), w.Nearest(f.Z));
                float b = def.Blades * f.Scale * f.Scale / area;
                blades[i] += b;
                height[i] += h * f.Scale * b;
                colour[i] += own * b;
            }
        }
        // WHY: a clump lands on one sample; spread over its neighbours, tall grass is a drift with soft edges, not dots
        for (int pass = 0; pass < 2; pass++)
        {
            Maths.BoxBlur(n, 1, blades);
            Maths.BoxBlur(n, 1, height);
            Maths.BoxBlur(n, 1, colour);
        }
        var share = new float[n * n];
        for (int i = 0; i < n * n; i++)
        {
            float b = MathF.Max(blades[i], 1e-4f);
            share[i] = Math.Clamp(blades[i] / fullBlades, 0f, 1f);
            height[i] /= b;
            colour[i] /= b;
        }
        return (share, height, colour);
    }

    static void Put(byte[] map, int i, Vector3 c) =>
        (map[i * 4], map[i * 4 + 1], map[i * 4 + 2]) = (Maths.ToByte(c.X), Maths.ToByte(c.Y), Maths.ToByte(c.Z));
}
