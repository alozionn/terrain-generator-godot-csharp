using System;

namespace Terrain.Core.Generation;

/// <summary>Seeded 2D gradient noise and fBm. Plain C# so the generator gives the same result in tests and in Godot.</summary>
public readonly struct Noise
{
    readonly uint _seed;

    public Noise(uint seed) => _seed = seed;

    /// <summary>Gradient noise, roughly -1..1.</summary>
    public float Sample(float x, float y)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        return Cell(ix, ix + 1, iy, iy + 1, x - ix, y - iy);
    }

    /// <summary><see cref="Sample"/> repeating every <paramref name="period"/> units in x and y.</summary>
    public float SampleTiled(float x, float y, int period)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        return Cell(Wrap(ix, period), Wrap(ix + 1, period), Wrap(iy, period), Wrap(iy + 1, period), x - ix, y - iy);
    }

    /// <summary><see cref="Fbm"/> at lacunarity 2, repeating every <paramref name="period"/> units: each octave tiles at its own scale.</summary>
    public float FbmTiled(float x, float y, int period, int octaves, float gain = 0.5f)
    {
        float sum = 0, amp = 1, norm = 0;
        for (int i = 0; i < Math.Max(1, octaves); i++)
        {
            int f = 1 << i;
            sum += amp * SampleTiled(x * f + i * 17.31f, y * f - i * 11.73f, period * f);
            norm += amp;
            amp *= gain;
        }
        return sum / norm;
    }

    // one lattice cell: the gradients at its corners (x0..x1, y0..y1), blended at the offset (fx, fy) inside it
    float Cell(int x0, int x1, int y0, int y1, float fx, float fy)
    {
        float a = Dot(x0, y0, fx, fy), b = Dot(x1, y0, fx - 1, fy);
        float c = Dot(x0, y1, fx, fy - 1), d = Dot(x1, y1, fx - 1, fy - 1);
        float ux = Fade(fx), uy = Fade(fy);
        return 1.4142135f * Lerp(Lerp(a, b, ux), Lerp(c, d, ux), uy);
    }

    static int Wrap(int i, int period) => (i % period + period) % period;

    /// <summary>Fractal sum normalised to roughly -1..1.</summary>
    public float Fbm(float x, float y, int octaves, float lacunarity = 2f, float gain = 0.5f)
    {
        float sum = 0, amp = 1, norm = 0, f = 1;
        for (int i = 0; i < Math.Max(1, octaves); i++)
        {
            // each octave is offset so the lattices never line up
            sum += amp * Sample(x * f + i * 17.31f, y * f - i * 11.73f);
            norm += amp;
            amp *= gain;
            f *= lacunarity;
        }
        return sum / norm;
    }

    float Dot(int ix, int iy, float dx, float dy)
    {
        float angle = Seeds.Hash(ix, iy, _seed) * (MathF.Tau / 4294967296f);
        return MathF.Cos(angle) * dx + MathF.Sin(angle) * dy;
    }

    static float Fade(float t) => t * t * t * (t * (t * 6 - 15) + 10);
    static float Lerp(float a, float b, float t) => a + (b - a) * t;

    public static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3 - 2 * t);
    }
}
