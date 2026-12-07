using System.Numerics;
using System.Runtime.InteropServices;

namespace Terrain;

/// <summary>
/// The small maths the generator shares: one copy of each, so a fix or a faster version lands everywhere.
/// </summary>
public static class Maths
{
    public static float Lerp(float a, float b, float t) => a + (b - a) * t;

    /// <summary>Between a range's first and last value (the data's [min, max] pairs); 0 for an empty range.</summary>
    public static float Lerp(float[] range, float t) => range is { Length: > 0 } ? Lerp(range[0], range[^1], t) : 0f;

    /// <summary>Bilinear blend of four corners: a, b along x at the near row, c, d at the far one.</summary>
    public static float Bilinear(float a, float b, float c, float d, float tx, float tz) =>
        (a * (1 - tx) + b * tx) * (1 - tz) + (c * (1 - tx) + d * tx) * tz;

    /// <summary>An sRGB colour (as written in the data) to linear, the gamma-2.2 approximation.</summary>
    public static Vector3 ToLinear(Vector3 srgb) =>
        new(MathF.Pow(srgb.X, 2.2f), MathF.Pow(srgb.Y, 2.2f), MathF.Pow(srgb.Z, 2.2f));

    /// <summary>The smoothstep curve over 0..1, unclamped.</summary>
    public static float Smooth(float t) => t * t * (3 - 2 * t);

    public static float SmoothStep(float edge0, float edge1, float x) =>
        Smooth(Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f));

    /// <summary>0..1 to a pixel byte, rounded.</summary>
    public static byte ToByte(float v) => (byte)(Math.Clamp(v, 0f, 1f) * 255f + 0.5f);

    /// <summary>Box blur over an n x n field, in place: along rows, then columns (2r + 1 reads a sample each way, not
    /// (2r + 1)²), clamped at the edges.</summary>
    public static void BoxBlur(int n, int radius, float[] field) => BoxBlur(n, radius, field.AsSpan(), 1);

    /// <summary>
    /// <see cref="BoxBlur(int, int, float[])"/> per component: a vector field is three floats a sample.
    /// </summary>
    public static void BoxBlur(int n, int radius, Vector3[] field) =>
        BoxBlur(n, radius, MemoryMarshal.Cast<Vector3, float>(field.AsSpan()), 3);

    static void BoxBlur(int n, int radius, Span<float> field, int channels)
    {
        var tmp = new float[field.Length];
        float count = 2 * radius + 1;
        for (int pass = 0; pass < 2; pass++)
        {
            Span<float> src = pass == 0 ? field : tmp, dst = pass == 0 ? tmp : field;
            int step = (pass == 0 ? 1 : n) * channels, across = (pass == 0 ? n : 1) * channels;
            for (int a = 0; a < n; a++)
                for (int b = 0; b < n; b++)
                    for (int c = 0; c < channels; c++)
                    {
                        float sum = 0;
                        for (int k = -radius; k <= radius; k++) sum += src[a * across + Math.Clamp(b + k, 0, n - 1)
                            * step + c];
                        dst[a * across + b * step + c] = sum / count;
                    }
        }
    }
}
