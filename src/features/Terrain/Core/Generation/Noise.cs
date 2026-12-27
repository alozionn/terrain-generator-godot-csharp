namespace Terrain;

/// <summary>
/// Seeded 2D gradient noise and fBm. Plain C# so the generator gives the same result in tests and in Godot.
/// </summary>
public readonly struct Noise(uint seed)
{
    /// <summary>Brings 2D gradient noise to about -1..1.</summary>
    const float Scale = 1.4142135f;

    readonly uint _seed = seed;

    /// <summary>Gradient noise, roughly -1..1.</summary>
    public float Sample(float x, float y)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        return Cell(ix, ix + 1, iy, iy + 1, x - ix, y - iy);
    }

    /// <summary><see cref="Sample"/> with its exact slope along x and y.</summary>
    public (float value, float dx, float dy) WithSlope(float x, float y)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float fx = x - ix, fy = y - iy;
        var (ax, ay) = Gradient(ix, iy);
        var (bx, by) = Gradient(ix + 1, iy);
        var (cx, cy) = Gradient(ix, iy + 1);
        var (ex, ey) = Gradient(ix + 1, iy + 1);
        float a = ax * fx + ay * fy, b = bx * (fx - 1) + by * fy;
        float c = cx * fx + cy * (fy - 1), e = ex * (fx - 1) + ey * (fy - 1);
        float ux = Fade(fx), uy = Fade(fy);
        float dux = 30f * fx * fx * (fx - 1) * (fx - 1), duy = 30f * fy * fy * (fy - 1) * (fy - 1);
        float value = Maths.Lerp(Maths.Lerp(a, b, ux), Maths.Lerp(c, e, ux), uy);
        float dx = Maths.Lerp(Maths.Lerp(ax, bx, ux), Maths.Lerp(cx, ex, ux), uy) + dux * Maths.Lerp(b - a, e - c, uy);
        float dy = Maths.Lerp(Maths.Lerp(ay, by, ux), Maths.Lerp(cy, ey, ux), uy)
            + duy * (Maths.Lerp(c, e, ux) - Maths.Lerp(a, b, ux));
        return (Scale * value, Scale * dx, Scale * dy);
    }

    /// <summary><see cref="Sample"/> repeating every <paramref name="period"/> units in x and y.</summary>
    public float SampleTiled(float x, float y, int period)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        return Cell(Wrap(ix, period), Wrap(ix + 1, period), Wrap(iy, period), Wrap(iy + 1, period), x - ix, y - iy);
    }

    /// <summary>
    /// <see cref="Fbm"/> at lacunarity 2, repeating every <paramref name="period"/> units: each octave tiles at its own
    /// scale.
    /// </summary>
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

    // WHY: one lattice cell: the gradients at its corners (x0..x1, y0..y1), blended at the offset (fx, fy) inside it
    float Cell(int x0, int x1, int y0, int y1, float fx, float fy)
    {
        float a = Dot(x0, y0, fx, fy), b = Dot(x1, y0, fx - 1, fy);
        float c = Dot(x0, y1, fx, fy - 1), d = Dot(x1, y1, fx - 1, fy - 1);
        float ux = Fade(fx), uy = Fade(fy);
        return Scale * Maths.Lerp(Maths.Lerp(a, b, ux), Maths.Lerp(c, d, ux), uy);
    }

    static int Wrap(int i, int period) => (i % period + period) % period;

    /// <summary>Fractal sum normalised to roughly -1..1.</summary>
    public float Fbm(float x, float y, int octaves, float lacunarity = 2f, float gain = 0.5f)
    {
        float sum = 0, amp = 1, norm = 0, f = 1;
        for (int i = 0; i < Math.Max(1, octaves); i++)
        {
            // WHY: each octave is offset so the lattices never line up
            sum += amp * Sample(x * f + i * 17.31f, y * f - i * 11.73f);
            norm += amp;
            amp *= gain;
            f *= lacunarity;
        }
        return sum / norm;
    }

    /// <summary>Smooth 3D value noise, 0..1: a random value per lattice point, eased between them.</summary>
    public float Value(float x, float y, float z)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y), iz = (int)MathF.Floor(z);
        float fx = Maths.Smooth(x - ix), fy = Maths.Smooth(y - iy), fz = Maths.Smooth(z - iz);
        uint seed = _seed;
        float V(int dx, int dy, int dz) => Seeds.Unit(Seeds.Hash(ix + dx, (iy + dy) * 7919 + (iz + dz) * 104729, seed));
        float x00 = Maths.Lerp(V(0, 0, 0), V(1, 0, 0), fx), x10 = Maths.Lerp(V(0, 1, 0), V(1, 1, 0), fx);
        float x01 = Maths.Lerp(V(0, 0, 1), V(1, 0, 1), fx), x11 = Maths.Lerp(V(0, 1, 1), V(1, 1, 1), fx);
        return Maths.Lerp(Maths.Lerp(x00, x10, fy), Maths.Lerp(x01, x11, fy), fz);
    }

    float Dot(int ix, int iy, float dx, float dy)
    {
        var (gx, gy) = Gradient(ix, iy);
        return gx * dx + gy * dy;
    }

    (float x, float y) Gradient(int ix, int iy)
    {
        float angle = Seeds.Hash(ix, iy, _seed) * (MathF.Tau / 4294967296f);
        return (MathF.Cos(angle), MathF.Sin(angle));
    }

    static float Fade(float t) => t * t * t * (t * (t * 6 - 15) + 10);
}
