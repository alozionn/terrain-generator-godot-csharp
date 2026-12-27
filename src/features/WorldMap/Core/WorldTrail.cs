using System.Numerics;

namespace Terrain;

/// <summary>A way over the map as evenly spaced steps on the ground, and over the decks of its bridges.</summary>
public sealed class WorldTrail
{
    /// <summary>Metres between steps.</summary>
    const float Step = 1f;
    /// <summary>Metres a bridge's deck stands over the straight line between its banks, at its middle.</summary>
    const float Hump = 0.55f;

    readonly List<Vector3> _steps = [];

    public WorldTrail(WorldData w, IReadOnlyList<Vector2> way)
    {
        var flat = new List<Vector2>();
        float left = 0f;
        for (int i = 1; i < way.Count; i++)
        {
            float length = Vector2.Distance(way[i - 1], way[i]);
            for (; left < length; left += Step) flat.Add(Vector2.Lerp(way[i - 1], way[i], left / length));
            left -= length;
        }
        if (way.Count > 0) flat.Add(way[^1]);
        for (int i = 0; i < flat.Count; i++)
        {
            if (i == 0 || !OnBridge(w, flat[i]))
            {
                _steps.Add(new Vector3(flat[i].X, w.HeightAt(flat[i].X, flat[i].Y), flat[i].Y));
                continue;
            }
            int end = i;
            while (end < flat.Count - 1 && OnBridge(w, flat[end])) end++;
            float a = _steps[^1].Y, b = w.HeightAt(flat[end].X, flat[end].Y);
            for (int k = i; k < end; k++)
            {
                float t = (k - i + 1f) / (end - i + 1f);
                _steps.Add(new Vector3(flat[k].X, a + (b - a) * t + Hump * 4f * t * (1f - t), flat[k].Y));
            }
            i = end - 1;
        }
    }

    public IReadOnlyList<Vector3> Steps => _steps;
    public float Length => MathF.Max(0f, (_steps.Count - 1) * Step);

    /// <summary>Where one stands after walking this many metres.</summary>
    public Vector3 At(float metres)
    {
        float t = Math.Clamp(metres / Step, 0f, _steps.Count - 1);
        int i = Math.Min((int)t, _steps.Count - 1), j = Math.Min(i + 1, _steps.Count - 1);
        return Vector3.Lerp(_steps[i], _steps[j], t - i);
    }

    static bool OnBridge(WorldData w, Vector2 p) =>
        w.Bridge[w.Index(Math.Clamp((int)MathF.Round(p.X / w.SampleSpacing), 0, w.Samples - 1),
            Math.Clamp((int)MathF.Round(p.Y / w.SampleSpacing), 0, w.Samples - 1))];
}
