using System.Numerics;

namespace Terrain;

/// <summary>
/// Carves a layout's rivers down to sea level, where the water already is, and bridges them where roads cross.
/// </summary>
public static class RiverStage
{
    /// <summary>Metres from the water's edge to the bed's full depth.</summary>
    const float Shelf = 2.5f;
    /// <summary>Metres of bank per metre of height: high ground opens into a valley instead of a cliff.</summary>
    const float BankRun = 2.6f;
    /// <summary>Metres of bank under a road, which runs out level to the bridge on an embankment.</summary>
    const float Abutment = 1.5f;
    /// <summary>Metres a bridge model's deck rises to its middle (tools/blender/make_bridge.py).</summary>
    const float Hump = 0.5f;

    /// <summary>
    /// A road over the river: where, the road's direction, half its width, and how much longer its way over is than square.
    /// </summary>
    readonly record struct Ford(Vector2 At, Vector2 Along, float Half, float Slant);

    /// <summary>Where each river runs on this seed's map, turned with the layout: known before the graph is laid out.</summary>
    public static List<(RiverDefinition River, List<Vector2> Course)> Plot(float size, IReadOnlyList<RiverDefinition> rivers,
        int turns, bool mirrored, uint seed)
    {
        var plotted = new List<(RiverDefinition, List<Vector2>)>();
        foreach (var river in rivers)
        {
            var points = river.Points.Where(p => p.Length == 2)
                .Select(p => GraphPlanner.Turn(new Vector2(p[0], p[1]), turns, mirrored) * size).ToList();
            for (int round = 0; round < 4 && points.Count > 1; round++) points = GraphPlanner.CutCorners(points);
            var noise = new Noise(Seeds.Derive(seed, "river:" + river.Id));
            plotted.Add((river, points.ConvertAll(p => p + river.Wander * 2f
                * new Vector2(noise.Fbm(p.X * 0.03f, p.Y * 0.03f, 2), noise.Fbm(p.X * 0.03f + 31f, p.Y * 0.03f, 2)))));
        }
        return plotted;
    }

    /// <returns>A bridge per crossing, as decor placements.</returns>
    public static List<PlacementDefinition> Run(WorldData w, List<string> issues)
    {
        var bridges = new List<PlacementDefinition>();
        foreach (var (river, course) in w.Rivers)
        {
            if (course.Count < 2)
            {
                issues.Add($"river '{river.Id}' needs at least two points");
                continue;
            }
            var fords = Fords(w, course);
            Carve(w, river, course, fords);
            if (river.Bridge is { } model)
                foreach (var ford in fords)
                {
                    bridges.Add(Bridge(w, river, model, ford, $"{river.Id}_bridge{bridges.Count + 1}"));
                    if (river.Width * ford.Slant > model.Cells[0] * w.CellSize)
                        issues.Add($"river '{river.Id}' is crossed at too flat an angle for its bridge");
                }
            foreach (var place in w.Plan?.Places ?? [])
                if (GraphPlanner.DistanceToPolyline(place.Centre, course) < place.Radius * 0.7f + river.Width * 0.5f)
                    issues.Add($"river '{river.Id}' runs through '{place.Id}'");
        }
        return bridges;
    }

    static List<Ford> Fords(WorldData w, List<Vector2> course)
    {
        var fords = new List<Ford>();
        foreach (var path in w.Plan?.Paths.Where(p => p.Road > 0) ?? [])
            for (int i = 1; i < path.Points.Count; i++)
                for (int j = 1; j < course.Count; j++)
                {
                    if (Crossing(path.Points[i - 1], path.Points[i], course[j - 1], course[j]) is not { } at) continue;
                    // WHY: over a few points of the road, so one kinked step doesn't turn the bridge
                    var along = Vector2.Normalize(path.Points[Math.Min(path.Points.Count - 1, i + 2)]
                        - path.Points[Math.Max(0, i - 3)]);
                    var flow = Vector2.Normalize(course[Math.Min(course.Count - 1, j + 2)] - course[Math.Max(0, j - 3)]);
                    float across = MathF.Abs(along.X * flow.Y - along.Y * flow.X);
                    fords.Add(new Ford(at, along, path.Road * 0.5f, 1f / MathF.Max(0.3f, across)));
                }
        return fords;
    }

    static void Carve(WorldData w, RiverDefinition river, List<Vector2> course, List<Ford> fords)
    {
        float half = MathF.Max(1f, river.Width * 0.5f), widest = MathF.Max(1f, river.Bank) * 3f, reach = half + widest;
        var min = course.Aggregate(Vector2.Min) - new Vector2(reach);
        var max = course.Aggregate(Vector2.Max) + new Vector2(reach);
        float shelf = MathF.Min(Shelf, half);
        for (int z = 0; z < w.Samples; z++)
            for (int x = 0; x < w.Samples; x++)
            {
                var p = new Vector2(x, z) * w.SampleSpacing;
                if (p.X < min.X || p.Y < min.Y || p.X > max.X || p.Y > max.Y) continue;
                float edge = GraphPlanner.DistanceToPolyline(p, course) - half;
                if (edge >= widest) continue;
                int i = w.Index(x, z);
                float bank = Math.Clamp(w.Height[i] * BankRun, river.Bank, widest);
                foreach (var ford in fords)
                {
                    var (along, side) = Beside(ford, p);
                    if (along < reach) bank = Maths.Lerp(Abutment, bank, Maths.SmoothStep(ford.Half + 1f, ford.Half + 5f, side));
                }
                float up = Maths.SmoothStep(0f, bank, edge), bed = -river.Depth * Maths.SmoothStep(0f, -shelf, edge);
                w.Height[i] = MathF.Min(w.Height[i], Maths.Lerp(bed, w.Height[i], up));
                w.Ridge[i] *= up;
            }
    }

    /// <summary>Lays the bridge level with the road's ends on both banks, and marks the ground it carries the road over.</summary>
    static PlacementDefinition Bridge(WorldData w, RiverDefinition river, PlacementDefinition model, Ford ford, string id)
    {
        int sx = model.Cells[0], sz = model.Cells[1];
        float reach = (river.Width * 0.5f + Abutment) * ford.Slant, half = sx * 0.5f * w.CellSize;
        Vector2 a = ford.At + ford.Along * (reach + 1f), b = ford.At - ford.Along * (reach + 1f);
        float level = (w.HeightAt(a.X, a.Y) + w.HeightAt(b.X, b.Y)) * 0.5f + (model.Elevation ?? 0f);
        for (int z = 0; z < w.Samples; z++)
            for (int x = 0; x < w.Samples; x++)
            {
                var (along, side) = Beside(ford, new Vector2(x, z) * w.SampleSpacing);
                if (along > reach + w.SampleSpacing || side > ford.Half) continue;
                int i = w.Index(x, z);
                w.Bridge[i] = true;
                w.Deck[i] = MathF.Max(w.Height[i], level + Hump * MathF.Max(0f, 1f - along * along / (half * half)));
            }
        return new PlacementDefinition
        {
            Id = id, Scene = model.Scene, Cells = [sx, sz], Fit = model.Fit, Fill = model.Fill, Water = model.Water, Decor = true,
            Cell = [(int)MathF.Round(ford.At.X / w.CellSize - sx * 0.5f), (int)MathF.Round(ford.At.Y / w.CellSize - sz * 0.5f)],
            Elevation = level,
            Rotation = MathF.Atan2(-ford.Along.Y, ford.Along.X) * 180f / MathF.PI,
        };
    }

    /// <summary>Metres from the crossing along the road and to its side.</summary>
    static (float Along, float Side) Beside(Ford ford, Vector2 p)
    {
        var d = p - ford.At;
        return (MathF.Abs(Vector2.Dot(d, ford.Along)), MathF.Abs(d.X * ford.Along.Y - d.Y * ford.Along.X));
    }

    static Vector2? Crossing(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        var r = b - a;
        var s = d - c;
        float cross = r.X * s.Y - r.Y * s.X;
        if (MathF.Abs(cross) < 1e-6f) return null;
        float t = ((c.X - a.X) * s.Y - (c.Y - a.Y) * s.X) / cross, u = ((c.X - a.X) * r.Y - (c.Y - a.Y) * r.X) / cross;
        // WHY: half-open, so a crossing on a shared point counts once
        return t is >= 0f and < 1f && u is >= 0f and < 1f ? a + r * t : null;
    }
}
