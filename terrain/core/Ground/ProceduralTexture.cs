using System;
using System.Numerics;
using System.Threading.Tasks;
using Terrain.Core.Generation;

namespace Terrain.Core.Ground;

/// <summary>
/// The noise stand-in for a ground texture given only colours: tiling fBm between two colours, the noise doubling as
/// the height the ground shader blends by. Plain C# into one RGBA8 buffer, so building it makes no engine calls.
/// </summary>
public static class ProceduralTexture
{
    /// <summary>Noise cells across the tile at the coarsest octave.</summary>
    public const int Cells = 8;
    public const int Octaves = 5;

    /// <summary>Albedo in rgb, height in a: <paramref name="size"/>² pixels, rows top to bottom (Image.Format.Rgba8).</summary>
    public static byte[] AlbedoHeight(Vector3 a, Vector3 b, int size, uint seed)
    {
        var noise = new Noise(seed);
        var pixels = new byte[size * size * 4];
        float step = (float)Cells / size;
        Parallel.For(0, size, y =>
        {
            for (int x = 0; x < size; x++)
            {
                float n = Math.Clamp(noise.FbmTiled(x * step, y * step, Cells, Octaves) * 0.5f + 0.5f, 0f, 1f);
                var c = Vector3.Lerp(a, b, n);
                int o = (y * size + x) * 4;
                pixels[o] = Maths.ToByte(c.X);
                pixels[o + 1] = Maths.ToByte(c.Y);
                pixels[o + 2] = Maths.ToByte(c.Z);
                pixels[o + 3] = Maths.ToByte(n);
            }
        });
        return pixels;
    }
}
