#nullable enable
namespace Terrain;

/// <summary>Hills, spurs and ridges: noise whose finer octaves fade where the coarser ones are already steep, so
/// flanks come out clean and crests and hollows rough, as weathered land does.</summary>
// REF: https://iquilezles.org/articles/morenoise/ (fbm damped by its own accumulated slope)
public static class ReliefStage
{
    // WHY: a 3-4-5 rotation per octave, so the lattices never line up into a grid
    const float Cos = 0.8f, Sin = 0.6f;
    /// <summary>How far from its crease a ridge is rounded, in noise units; 0 would be a knife edge.</summary>
    const float RidgeRounding = 0.06f;

    public static void Run(WorldData w, ReliefDefinition r, uint seed)
    {
        if (r is not { Height: > 0 } || r.Octaves <= 0) return;
        var noise = new Noise(seed);
        var warp = new Noise(Seeds.Mix(seed + 1));
        Parallel.For(0, w.Samples, Row);

        void Row(int z)
        {
            for (int x = 0; x < w.Samples; x++)
            {
                int i = w.Index(x, z);
                float ground = w.Height[i];
                // WHY: the coast keeps the line and the beach the layout drew
                float shore = Maths.SmoothStep(r.Shore[0], r.Shore[1], ground) * w.LandMask[i];
                // WHY: a layout graph draws its own floors and roads; only the walls beside them are wild land
                if (w.Plan != null) shore *= w.Wall[i];
                if (shore <= 0) continue;
                float high = Maths.SmoothStep(r.Uplands[0], r.Uplands[1], ground);
                float px = x * w.SampleSpacing * r.Frequency, pz = z * w.SampleSpacing * r.Frequency;
                float wx = px + r.Warp * r.Frequency * warp.Fbm(px * 0.7f, pz * 0.7f, 2);
                float wz = pz + r.Warp * r.Frequency * warp.Fbm(px * 0.7f + 5.2f, pz * 0.7f + 1.3f, 2);
                float shape = Weathered(noise, wx, wz, r, r.Ridges * high);
                // WHY: it only lifts, so it never opens ponds in the authored land; low ground lifts only where the
                // noise is up, so hills stand on flats instead of the whole plain rising
                float lift = Maths.SmoothStep(Maths.Lerp(-0.3f, -0.7f, high), 0.8f, shape);
                w.Height[i] += r.Height * Maths.Lerp(r.Lowland, 1f, high) * shore * lift;
            }
        }
    }

    /// <summary>The damped sum, about -1..1.</summary>
    /// <param name="ridges">0 rolling .. 1 every octave folded into ridges.</param>
    static float Weathered(Noise noise, float x, float z, ReliefDefinition r, float ridges)
    {
        float sum = 0, norm = 0, amp = 1, slopeX = 0, slopeZ = 0, c = 1, s = 0;
        for (int o = 0; o < r.Octaves; o++)
        {
            var (n, dx, dz) = noise.WithSlope(x, z);
            if (ridges > 0)
            {
                float round = MathF.Sqrt(n * n + RidgeRounding * RidgeRounding);
                float fold = Maths.Lerp(1f, -2f * n / round, ridges);
                n = Maths.Lerp(n, 1f - 2f * round, ridges);
                (dx, dz) = (dx * fold, dz * fold);
            }
            // WHY: turned back into the map's axes before adding up; each octave doubles the frequency and halves the
            // height, so its share of the slope is the same as the first one's
            slopeX += c * dx + s * dz;
            slopeZ += -s * dx + c * dz;
            sum += amp * n / (1f + r.Damping * (slopeX * slopeX + slopeZ * slopeZ));
            norm += amp;
            amp *= 0.5f;
            (x, z) = (2f * (Cos * x - Sin * z), 2f * (Sin * x + Cos * z));
            (c, s) = (c * Cos - s * Sin, s * Cos + c * Sin);
        }
        // WHY: the damping eats about half the height
        return sum / norm * (1f + r.Damping * 0.5f);
    }
}
