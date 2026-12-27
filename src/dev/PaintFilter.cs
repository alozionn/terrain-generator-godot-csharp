using System.Numerics;

namespace Terrain;

/// <summary>Turns a photo-scanned texture into brush strokes. Images are square and tile: every read wraps.</summary>
internal static class PaintFilter
{
    const int Sectors = 8;

    // REF: Papari, Petkov, Campisi 2007, "Artistic edge and corner enhancing smoothing": each pixel takes the mean of
    // the calmest slices of the disc round it, so grain merges into strokes and edges stay sharp
    public static Vector3[] Strokes(Vector3[] source, int size, int radius)
    {
        var disc = new List<(int dx, int dy, int sector)>();
        for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
                if (x * x + y * y <= radius * radius && (x, y) != (0, 0))
                    disc.Add((x, y, (int)((MathF.Atan2(y, x) / MathF.Tau + 1f) * Sectors) % Sectors));
        var result = new Vector3[source.Length];
        Parallel.For(0, size, Row);
        return result;

        void Row(int y)
        {
            Span<Vector3> sum = stackalloc Vector3[Sectors];
            Span<Vector3> squares = stackalloc Vector3[Sectors];
            Span<int> count = stackalloc int[Sectors];
            for (int x = 0; x < size; x++)
            {
                var here = source[y * size + x];
                sum.Fill(here);
                squares.Fill(here * here);
                count.Fill(1);
                foreach (var (dx, dy, sector) in disc)
                {
                    var c = source[(y + dy + size) % size * size + (x + dx + size) % size];
                    sum[sector] += c;
                    squares[sector] += c * c;
                    count[sector]++;
                }
                var total = Vector3.Zero;
                float weights = 0;
                for (int s = 0; s < Sectors; s++)
                {
                    var mean = sum[s] / count[s];
                    var variance = Vector3.Max(squares[s] / count[s] - mean * mean, Vector3.Zero);
                    float deviation = MathF.Sqrt(variance.X + variance.Y + variance.Z) * 255f;
                    float weight = 1f / (1f + MathF.Pow(deviation, 4f));
                    total += mean * weight;
                    weights += weight;
                }
                result[y * size + x] = total / weights;
            }
        }
    }

    /// <summary>
    /// Moves the picture's average to <paramref name="target"/>, keeping its light and dark by
    /// <paramref name="contrast"/> and its differences of hue by <paramref name="hues"/> (1 = as photographed).
    /// </summary>
    public static void Recolour(Vector3[] pixels, Vector3 target, float contrast, float hues)
    {
        var luma = new Vector3(0.299f, 0.587f, 0.114f);
        var mean = pixels.Aggregate(Vector3.Zero, (a, b) => a + b) / pixels.Length;
        var lit = target / MathF.Max(Vector3.Dot(target, luma), 0.05f);
        for (int i = 0; i < pixels.Length; i++)
        {
            var off = pixels[i] - mean;
            float light = Vector3.Dot(off, luma);
            pixels[i] = Vector3.Clamp(target + lit * light * contrast + (off - new Vector3(light)) * hues,
                Vector3.Zero, Vector3.One);
        }
    }

    /// <summary>Stretches a height map to fill 0..1, so sets from different scans blend on the same terms.</summary>
    public static void Stretch(Vector3[] pixels)
    {
        float low = pixels.Min(p => p.X), range = MathF.Max(pixels.Max(p => p.X) - low, 1e-4f);
        for (int i = 0; i < pixels.Length; i++) pixels[i] = new Vector3((pixels[i].X - low) / range);
    }
}
