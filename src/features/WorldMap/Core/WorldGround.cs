using System.Numerics;

namespace Terrain;

/// <summary>Where a traveller can walk on a level: dry land that isn't too steep, and bridges, but not through buildings.</summary>
public sealed class WorldGround
{
    /// <summary>Metres of rise per metre that still can be climbed.</summary>
    const float Climb = 1.1f;
    /// <summary>Metres above the sea where the dry land starts, so the feet stay out of the surf.</summary>
    const float Dry = 0.25f;
    /// <summary>Metres kept from the map's edge.</summary>
    const float Border = 4f;

    static readonly float[] _turns = [0f, 0.4f, -0.4f, 0.8f, -0.8f, 1.2f, -1.2f];
    readonly WorldData _world;
    readonly bool[] _open;

    public WorldGround(WorldData w, IReadOnlyList<PlacementDefinition> placements)
    {
        (_world, _open) = (w, new bool[w.Height.Length]);
        for (int z = 0; z < w.Samples; z++)
            for (int x = 0; x < w.Samples; x++)
            {
                int i = w.Index(x, z);
                float edge = MathF.Min(MathF.Min(x, z), w.Samples - 1 - MathF.Max(x, z)) * w.SampleSpacing;
                var (sx, sz) = w.Slope(x, z);
                _open[i] = edge >= Border && (w.Bridge[i] || (w.Height[i] > Dry && sx * sx + sz * sz < Climb * Climb));
            }
        foreach (var p in placements.Where(p => p.Elevation == null))
        {
            var centre = new Vector2(p.Cell[0] + p.Cells[0] * 0.5f, p.Cell[1] + p.Cells[1] * 0.5f) * w.CellSize;
            Block(centre, new Vector2(p.Cells[0], p.Cells[1]) * 0.5f * w.CellSize, p.Rotation * MathF.PI / 180f);
        }
    }

    void Block(Vector2 centre, Vector2 half, float turn)
    {
        // WHY: a turn about y runs the other way round seen as x and z
        var unturn = Matrix3x2.CreateRotation(turn);
        for (int i = 0; i < _open.Length; i++)
        {
            var from = Vector2.Abs(Vector2.Transform(Metres(i) - centre, unturn));
            if (from.X < half.X && from.Y < half.Y) _open[i] = false;
        }
    }

    Vector2 Metres(int i) => new Vector2(i % _world.Samples, i / _world.Samples) * _world.SampleSpacing;

    int Sample(Vector2 p) =>
        _world.Index(Math.Clamp((int)MathF.Round(p.X / _world.SampleSpacing), 0, _world.Samples - 1),
            Math.Clamp((int)MathF.Round(p.Y / _world.SampleSpacing), 0, _world.Samples - 1));

    public bool Walkable(Vector2 p) => _open[Sample(p)];

    /// <summary>What one stands on at a point: the ground, or a bridge's deck.</summary>
    public Vector3 Stand(Vector2 p)
    {
        if (!_world.Bridge[Sample(p)]) return new(p.X, _world.HeightAt(p.X, p.Y), p.Y);
        // WHY: blended over the deck's own samples only: the ones beside it are down in the water
        var at = p / _world.SampleSpacing;
        int x0 = Math.Min((int)at.X, _world.Samples - 2), z0 = Math.Min((int)at.Y, _world.Samples - 2);
        float sum = 0f, weights = 0f;
        for (int z = z0; z <= z0 + 1; z++)
            for (int x = x0; x <= x0 + 1; x++)
            {
                int i = _world.Index(x, z);
                float weight = _world.Bridge[i] ? (1f - MathF.Abs(at.X - x)) * (1f - MathF.Abs(at.Y - z)) : 0f;
                (sum, weights) = (sum + _world.Deck[i] * weight, weights + weight);
            }
        return new(p.X, sum / weights, p.Y);
    }

    /// <summary>One step of so many metres, sliding along what is in the way; the same point when there is no way on.</summary>
    public Vector2 Step(Vector2 from, Vector2 direction, float metres)
    {
        if (direction.LengthSquared() < 1e-6f) return from;
        var ahead = Vector2.Normalize(direction);
        // WHY: no longer than half a sample at a time, or a fast traveller would jump over a stream
        for (float left = metres, most = _world.SampleSpacing * 0.5f; left > 1e-4f; left -= most)
        {
            float step = MathF.Min(most, left);
            bool moved = false;
            foreach (float turn in _turns)
            {
                var next = from + Vector2.Transform(ahead, Matrix3x2.CreateRotation(turn)) * step * MathF.Cos(turn);
                if (!Walkable(next)) continue;
                (from, moved) = (next, true);
                break;
            }
            if (!moved) break;
        }
        return from;
    }

    /// <summary>
    /// Corners of the shortest walk (A*) to a point, or to the nearest one that can be reached; the first is the start.
    /// </summary>
    public List<Vector2> Way(Vector2 from, Vector2 to)
    {
        int n = _world.Samples, start = Sample(from), goal = Sample(to), nearest = start;
        var walked = new Dictionary<int, float> { [start] = 0f };
        var came = new Dictionary<int, int>();
        var done = new HashSet<int>();
        var open = new PriorityQueue<int, float>([(start, 0f)]);
        while (nearest != goal && open.TryDequeue(out int here, out _))
        {
            if (!done.Add(here)) continue;
            if (Vector2.DistanceSquared(Metres(here), to) < Vector2.DistanceSquared(Metres(nearest), to)) nearest = here;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    // WHY: the border is never open, so a neighbour can't wrap round to the other side
                    int next = here + dz * n + dx;
                    // WHY: no cutting a corner between two closed samples
                    if (next < 0 || next >= _open.Length || !_open[next] || !_open[here + dx] || !_open[here + dz * n]) continue;
                    float total = walked[here] + (dx != 0 && dz != 0 ? 1.41421356f : 1f);
                    if (total >= walked.GetValueOrDefault(next, float.MaxValue)) continue;
                    (walked[next], came[next]) = (total, here);
                    open.Enqueue(next, total + Vector2.Distance(Metres(next), to) / _world.SampleSpacing);
                }
        }
        var steps = new List<Vector2> { Metres(nearest) };
        while (came.TryGetValue(nearest, out int before)) steps.Add(Metres(nearest = before));
        steps[^1] = from;
        steps.Reverse();
        return Straighten(steps);
    }

    /// <summary>Leaves out every step that can be passed in a straight line.</summary>
    List<Vector2> Straighten(List<Vector2> steps)
    {
        var way = new List<Vector2> { steps[0] };
        for (int i = 1; i < steps.Count; i++)
            if (i == steps.Count - 1 || !Clear(way[^1], steps[i + 1])) way.Add(steps[i]);
        return way;
    }

    bool Clear(Vector2 a, Vector2 b)
    {
        int parts = (int)MathF.Ceiling(Vector2.Distance(a, b) / (_world.SampleSpacing * 0.5f));
        for (int i = 1; i <= parts; i++)
            if (!Walkable(Vector2.Lerp(a, b, i / (float)parts))) return false;
        return true;
    }
}
