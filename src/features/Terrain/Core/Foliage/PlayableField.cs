namespace Terrain;

/// <summary>
/// Distance in metres to the nearest playable cell, per sample (two-pass chamfer), looked up bilinearly.
/// </summary>
public sealed class PlayableField
{
    readonly WorldData _w;
    readonly float[] _d;
    readonly Noise _edge;

    public PlayableField(WorldData w, uint seed)
    {
        _edge = new Noise(Seeds.Derive(seed, "playable-edge"));
        _w = w;
        int n = w.Samples;
        _d = new float[n * n];
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                // WHY: a sample on the line between cells is on the board if any cell it touches is
                int cx = Math.Min(w.Cells - 1, x / w.SamplesPerCell), cz = Math.Min(w.Cells - 1, z / w.SamplesPerCell);
                int bx = Math.Max(0, x - 1) / w.SamplesPerCell, bz = Math.Max(0, z - 1) / w.SamplesPerCell;
                bool board = w.IsPlayable(cx, cz) || w.IsPlayable(bx, cz) || w.IsPlayable(cx, bz) || w.IsPlayable(bx, bz);
                _d[z * n + x] = board ? 0f : 1e6f;
            }
        const float diag = 1.41421356f;
        for (int pass = 0; pass < 2; pass++)
        {
            int step = pass == 0 ? 1 : -1, start = pass == 0 ? 0 : n - 1;
            for (int zi = 0, z = start; zi < n; zi++, z += step)
                for (int xi = 0, x = start; xi < n; xi++, x += step)
                {
                    int i = z * n + x, px = x - step, pz = z - step, qx = x + step;
                    bool okX = px >= 0 && px < n, okZ = pz >= 0 && pz < n;
                    if (okX) _d[i] = MathF.Min(_d[i], _d[z * n + px] + 1);
                    if (okZ) _d[i] = MathF.Min(_d[i], _d[pz * n + x] + 1);
                    if (okX && okZ) _d[i] = MathF.Min(_d[i], _d[pz * n + px] + diag);
                    if (okZ && qx >= 0 && qx < n) _d[i] = MathF.Min(_d[i], _d[pz * n + qx] + diag);
                }
        }
        for (int i = 0; i < _d.Length; i++) _d[i] *= w.SampleSpacing;
    }

    public float At(float xm, float zm)
    {
        // WHY: a point on a playable cell is on the board even next to a non-playable sample
        int cx = Math.Min(_w.Cells - 1, (int)(xm / _w.CellSize)),
            cz = Math.Min(_w.Cells - 1, (int)(zm / _w.CellSize));
        if (cx >= 0 && cz >= 0 && _w.IsPlayable(cx, cz)) return 0f;
        return _w.Sample(_d, xm, zm);
    }

    /// <summary>0 on the board and a metre past it, so nothing leans over its edge, easing to 1 over about fade metres.</summary>
    public float Open(float xm, float zm, float fade)
    {
        float off = At(xm, zm) - 1f;
        fade = MathF.Max(1e-3f, fade);
        return off <= 0f ? 0f : Maths.SmoothStep(0f, fade, off + Wobble(xm, zm) * fade * 0.6f);
    }

    /// <summary>-1..1, slow: added to the distance, it makes what thins out toward the board follow a wandering line.</summary>
    public float Wobble(float xm, float zm) => Math.Clamp(_edge.Fbm(xm * 0.06f, zm * 0.06f, 2) * 2.2f, -1f, 1f);
}
