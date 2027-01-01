using System.Numerics;

namespace Terrain;

/// <summary>What a lawn's paint goes by: the direction to the sun, which ground textures are lawn, and the board.</summary>
public sealed record LawnLight(Vector3 ToSun, uint Seed, int[] LawnTextures, PlayableField Board);

/// <summary>
/// Paints a lawn the way clouds are painted: soft rounded mounds, each with a warm lit side and a cool shaded one.
/// </summary>
public static class LawnPaint
{
    /// <summary>Tints the ground and its cover, and returns how high the grass stands on its mound, 0..1 a sample.</summary>
    public static float[] Apply(WorldData w, GroundMaps ground, FoliageResult foliage, GrassDefinition def, LawnLight light)
    {
        int n = w.Samples;
        var lift = new float[n * n];
        Array.Fill(lift, 0.5f);
        if (def.MoundSize <= 0f) return lift;

        var patches = Patches(w, def.Patches, light.Seed);
        var seed = new Noise(Seeds.Derive(light.Seed, "lawn"));
        var mounds = new float[n * n];
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float px = (w.Origin + x * w.SampleSpacing) / def.MoundSize, pz = (w.Origin + z * w.SampleSpacing) / def.MoundSize;
                // WHY: bent coordinates, so mounds are not all round and their edges wander
                float bx = px + 0.35f * seed.Fbm(px * 0.9f, pz * 0.9f, 2), bz = pz + 0.35f * seed.Fbm(px * 0.9f + 51f, pz * 0.9f - 23f, 2);
                mounds[z * n + x] = 0.75f * Mound(seed, bx, bz) + 0.25f * Mound(seed, bx * 2.3f + 7f, bz * 2.3f - 3f);
            }

        var sun = Vector2.Normalize(new Vector2(light.ToSun.X, light.ToSun.Z) + new Vector2(1e-5f, 0f));
        Vector3 shade = LevelJson.ParseColor(def.ShadeTint), lit = LevelJson.ParseColor(def.LightTint) * def.LightGain;
        var tone = new float[n * n];
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                int i = z * n + x;
                float dx = mounds[z * n + Math.Min(n - 1, x + 1)] - mounds[z * n + Math.Max(0, x - 1)];
                float dz = mounds[Math.Min(n - 1, z + 1) * n + x] - mounds[Math.Max(0, z - 1) * n + x];
                float slope = -(dx * sun.X + dz * sun.Y) * def.MoundSize / (2f * w.SampleSpacing);
                tone[i] = mounds[i] + 0.6f * slope;
            }

        // WHY: tones by share of the lawn (about a quarter shaded, a third lit), whatever the mounds' size makes of their slopes;
        // their edges are short, not a gradient, and the blades break them into strokes
        float[] tones = [.. tone], heights = [.. mounds];
        Array.Sort(tones);
        Array.Sort(heights);
        static float At(float[] sorted, float share) => sorted[(int)(share * (sorted.Length - 1))];
        var (dark0, dark1, lit0, lit1) = (At(tones, 0.18f), At(tones, 0.36f), At(tones, 0.62f), At(tones, 0.78f));
        var (low, high) = (At(heights, 0.05f), At(heights, 0.95f));
        for (int i = 0; i < n * n; i++)
        {
            lift[i] = Math.Clamp((mounds[i] - low) / MathF.Max(1e-5f, high - low), 0f, 1f);
            float grassy = 0f;
            foreach (int k in light.LawnTextures) grassy += ground.Weight(i, k);
            if (grassy <= 0f) continue;
            float dark = 1f - Maths.SmoothStep(dark0, dark1, tone[i]), bright = Maths.SmoothStep(lit0, lit1, tone[i]);
            var tint = Vector3.Lerp(Vector3.One, shade, dark) * Vector3.Lerp(Vector3.One, lit, bright);
            if (patches.Length > 0) tint *= patches[i];
            // WHY: strong tones on bare cells would read as a rule of the game, not as light
            float open = light.Board.Open(w.Origin + i % n * w.SampleSpacing, w.Origin + i / n * w.SampleSpacing, def.PlayableFade);
            tint = Vector3.Lerp(Vector3.One, tint, Math.Clamp(grassy, 0f, 1f) * Maths.Lerp(def.PlayablePaint, 1f, open));
            ground.Tint[i] *= tint;
            if (foliage.CoverColor.Length > 0) foliage.CoverColor[i] *= Maths.ToLinear(tint);
        }
        return lift;
    }

    /// <summary>The broad drifts of colour, a tint a sample: smooth, so only the blades give their edges any grain.</summary>
    static Vector3[] Patches(WorldData w, LawnPatches? def, uint seed)
    {
        if (def == null) return [];
        int n = w.Samples;
        var noise = new Noise(Seeds.Derive(seed, "patches"));
        Vector3 warm = LevelJson.ParseColor(def.Warm) * def.Gain, cool = LevelJson.ParseColor(def.Cool) * def.Gain;
        var tints = new Vector3[n * n];
        for (int i = 0; i < n * n; i++)
        {
            float x = (w.Origin + i % n * w.SampleSpacing) / def.Size, z = (w.Origin + i / n * w.SampleSpacing) / def.Size;
            float bent = x + 0.3f * noise.Fbm(x * 1.7f + 11f, z * 1.7f, 2);
            float tone = Math.Clamp(2.4f * noise.Fbm(bent, z, 2), -1f, 1f);
            tints[i] = Vector3.Lerp(Vector3.One, tone > 0f ? warm : cool, Maths.SmoothStep(0f, 1f, MathF.Abs(tone)));
        }
        return tints;
    }

    /// <summary>Height of a field of domes about one unit apart, 0 in the creases between them .. 1 on top.</summary>
    static float Mound(Noise seed, float x, float z)
    {
        int cx = (int)MathF.Floor(x), cz = (int)MathF.Floor(z);
        float top = 0f;
        for (int j = -1; j <= 1; j++)
            for (int i = -1; i <= 1; i++)
            {
                float ox = cx + i + 0.5f + 0.4f * seed.Sample((cx + i) * 0.73f + 0.31f, (cz + j) * 0.73f + 0.17f);
                float oz = cz + j + 0.5f + 0.4f * seed.Sample((cx + i) * 0.73f + 9.4f, (cz + j) * 0.73f + 4.7f);
                float d2 = (x - ox) * (x - ox) + (z - oz) * (z - oz);
                top = MathF.Max(top, 1f - d2 / 0.75f);
            }
        return MathF.Sqrt(top);
    }
}
