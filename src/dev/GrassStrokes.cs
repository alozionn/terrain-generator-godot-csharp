using System.Numerics;

namespace Terrain;

/// <summary>
/// Paints a lawn seen from above as brush strokes: overlapping tufts of leaning blades, dark at the root and light at the
/// tip. The picture is square and tiles.
/// </summary>
internal sealed class GrassStrokes(int size, int seed)
{
    /// <summary>Tufts across the picture. A repeat of 3 to 4 m makes one about as wide as a tuft of real blades.</summary>
    const int Tufts = 15, Blades = 34;

    readonly record struct Stroke(Vector2 Root, float Angle, float Length, float Width, float Bend, float Tone, float Order);

    readonly Vector3[] _colour = Filled(size, new Vector3(0.5f));
    readonly float[] _height = new float[size * size];
    readonly int[] _touched = new int[size * size];
    int _stroke;

    /// <summary>Light and dark only, as grey; its height; its normal (OpenGL).</summary>
    public (Vector3[] Colour, Vector3[] Height, Vector3[] Normal) Paint()
    {
        foreach (var s in Strokes().OrderBy(s => s.Order))
        {
            var shift = new Vector2(0.0022f, 0.0030f) * size;
            Draw(s with { Root = s.Root + shift, Width = s.Width * 1.25f }, shadow: true);
            Draw(s, shadow: false);
        }
        var normal = new Vector3[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Height(x + 2, y) - Height(x - 2, y), dy = Height(x, y + 2) - Height(x, y - 2);
                normal[y * size + x] = Vector3.Normalize(new Vector3(-dx * 2f, dy * 2f, 1f)) * 0.5f + new Vector3(0.5f);
            }
        return (_colour, [.. _height.Select(h => new Vector3(h))], normal);
    }

    static Vector3[] Filled(int size, Vector3 value)
    {
        var pixels = new Vector3[size * size];
        Array.Fill(pixels, value);
        return pixels;
    }

    float Height(int x, int y) => _height[(y + size) % size * size + (x + size) % size];

    List<Stroke> Strokes()
    {
        var random = new Random(seed);
        float Next(float from, float to) => from + (to - from) * random.NextSingle();
        var strokes = new List<Stroke>();
        // WHY: a low, dim layer first, or the gaps between the tufts would show as flat holes
        for (int i = 0; i < 2 * Tufts * Tufts; i++)
        {
            bool under = i < Tufts * Tufts;
            var at = new Vector2(i % Tufts + Next(0f, 1f), i / Tufts % Tufts + Next(0f, 1f)) / Tufts;
            // WHY: whole waves across the picture, so the way the grass is combed tiles too
            float flow = 0.7f * MathF.Sin(MathF.Tau * (at.X + at.Y)) + 0.5f * MathF.Sin(MathF.Tau * (2f * at.Y - at.X) + 1.3f);
            float lean = flow + Next(-0.5f, 0.5f), rank = under ? 0f : random.NextSingle();
            float grown = 0.65f + 0.45f * rank + (rank > 0.85f ? 0.45f : 0f);
            float tone = (under ? 0.66f : 0.76f) + 0.22f * rank + Next(-0.05f, 0.05f);
            for (int b = 0; b < Blades; b++)
            {
                float across = Next(-1f, 1f), along = Next(-1f, 1f);
                var side = new Vector2(-MathF.Sin(lean), MathF.Cos(lean));
                var ahead = new Vector2(MathF.Cos(lean), MathF.Sin(lean));
                strokes.Add(new Stroke((at + (side * across * 0.6f + ahead * along * (under ? 0.7f : 0.35f)) / Tufts) * size,
                    lean + across * 0.55f + Next(-0.2f, 0.2f), Next(0.7f, 1.2f) * grown * size / Tufts,
                    Next(0.8f, 1.25f) * (0.6f + 0.4f * grown) * size * 0.0045f, Next(-0.5f, 0.5f) + across * 0.4f,
                    tone + Next(-0.07f, 0.07f), rank - 0.12f * along + Next(0f, 0.1f) - (under ? 1f : 0f)));
            }
        }
        return strokes;
    }

    void Draw(Stroke s, bool shadow)
    {
        _stroke++;
        int steps = (int)(s.Length * 1.5f), half = (int)MathF.Ceiling(s.Width * 1.5f);
        var at = s.Root;
        for (int i = 0; i <= steps; i++)
        {
            float t = i / (float)steps, angle = s.Angle + s.Bend * t;
            var ahead = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            at += ahead * (s.Length / steps);
            float width = s.Width * MathF.Sqrt(1f - t) * (0.6f + 0.9f * t);
            for (int k = -half; k <= half; k++)
            {
                float across = k / (float)half;
                if (MathF.Abs(across) * half > width * 1.5f) continue;
                Dab(at + new Vector2(-ahead.Y, ahead.X) * across * width, t, across, s, shadow);
            }
        }
    }

    void Dab(Vector2 at, float t, float across, Stroke s, bool shadow)
    {
        int x = ((int)MathF.Floor(at.X) % size + size) % size, y = ((int)MathF.Floor(at.Y) % size + size) % size, i = y * size + x;
        // WHY: a stroke's own samples overlap: painting a pixel twice would show them as beads
        if (_touched[i] == _stroke) return;
        _touched[i] = _stroke;
        float cover = Maths.SmoothStep(0f, 0.45f, t);
        if (shadow)
        {
            _colour[i] *= 1f - 0.16f * cover;
            return;
        }
        float light = s.Tone * (0.5f + 0.5f * t) + 0.05f * across;
        _colour[i] = Vector3.Lerp(_colour[i], new Vector3(light), cover);
        _height[i] = Maths.Lerp(_height[i], 0.35f * MathF.Max(s.Order, 0f) + 0.65f * t, cover);
    }
}
