#nullable disable
using System.Numerics;

namespace Terrain;

/// <summary>
/// After the routes: pockets branching off the main route, boards and set pieces compiled into zones and placements,
/// and the geometry helpers the planner shares.
/// </summary>
public static partial class GraphPlanner
{
    /// <summary>
    /// Side pockets off the main route (any path when there is no entrance and exit): a point along the middle of a
    /// route, out to one side by the reach, open ground of the radius, a spur leading in. A pocket that finds no room
    /// after a few tries (on land, clear of other places and corridors) is skipped and noted.
    /// </summary>
    static void AddPockets(WorldData w, GraphDefinition g, GraphPlan plan, uint seed, Dictionary<PlannedPlace,
        List<PlacementDefinition>> pieces)
    {
        var pk = g.Pockets;
        if (pk?.Count is not { Length: > 0 }) return;
        int min = Math.Max(0, pk.Count[0]), max = Math.Max(min, pk.Count[^1]);
        int count = Math.Min(max, min + (int)(Unit(seed, 0) * (max - min + 1)));
        var hosts = plan.Paths.Where(p => p.Main).ToList();
        if (hosts.Count == 0) hosts = plan.Paths.ToList();
        if (count == 0 || hosts.Count == 0) return;

        float size = w.Size, wallGap = MathF.Max(4f, plan.Walls.Width * 0.5f), hwSpur = MathF.Max(1f, pk.Width) * 0.5f;
        for (int i = 0; i < count; i++)
        {
            uint s = Seeds.Derive(seed, "pocket:" + i);
            bool placed = false;
            for (int attempt = 0; attempt < 24 && !placed; attempt++)
            {
                int n = attempt * 10;
                var host = hosts[Math.Min(hosts.Count - 1, (int)(Unit(s, n) * hosts.Count))];
                var (q, tangent, hq) = PointAlong(host, 0.2f + 0.6f * Unit(s, n + 1));
                if (plan.Places.Any(p => Vector2.Distance(q, p.Centre) < p.Radius + host.Width)) continue;
                float side = Unit(s, n + 2) < 0.5f ? -1f : 1f;
                var dir = Turned(tangent, side * (MathF.PI * 0.5f + (Unit(s, n + 3) - 0.5f) * 0.9f));
                float radius = Maths.Lerp(pk.Radius, Unit(s, n + 4));
                float reach = MathF.Max(Maths.Lerp(pk.Reach, Unit(s, n + 5)), radius + host.Width * 0.5f + 4f);
                var centre = q + dir * reach;
                if (MathF.Min(MathF.Min(centre.X, centre.Y), MathF.Min(size - centre.X, size - centre.Y)) < radius
                    + Margin) continue;
                if (LandAt(w, centre) < 0.95f || !RingOnLand(w, centre, radius)) continue;
                if (plan.Places.Any(p => Vector2.Distance(centre, p.Centre) < radius + p.Radius + Gap)) continue;
                if (InRiver(w, centre, radius + 4f)) continue;
                if (plan.Paths.Any(p => DistanceToPolyline(centre, p.Points) < radius + p.Width * 0.5f
                    + (p == host ? 3f : wallGap))) continue;

                float rise = Math.Clamp(Maths.Lerp(pk.Rise, Unit(s, n + 6)), -g.MaxGrade * reach, g.MaxGrade * reach);
                var place = new PlannedPlace
                {
                    Id = $"pocket{i + 1}", Role = PlaceRole.Pocket, Centre = centre, Origin = centre, Radius = radius,
                        Height = hq + rise,
                    Forward = dir, Side = Perpendicular(dir, plan.Mirrored),
                };
                // WHY: a spur's road only joins a road
                float road = host.Road > 0 ? MathF.Max(0f, pk.Road) : 0f;
                var spur = new PlannedPath { From = $"{host.From}-{host.To}", To = place.Id,
                    Width = MathF.Max(1f, pk.Width), Road = road, Spur = true };
                Route(spur, q, centre, hq, place.Height, 0f, radius, pk.Wander, 0f, Seeds.Mix(s + (uint)n + 7u));
                bool clear = true;
                foreach (var p in spur.Points)
                {
                    // WHY: where it leaves the route it is beside the route by necessity
                    if (Vector2.Distance(p, q) < host.Width * 0.5f + hwSpur + 3f
                        || Vector2.Distance(p, centre) < radius) continue;
                    if (LandAt(w, p) < 0.8f || InRiver(w, p, hwSpur + 3f)
                        || plan.Places.Any(o => Vector2.Distance(p, o.Centre) < o.Radius + hwSpur + 2f)
                        || plan.Paths.Any(o => DistanceToPolyline(p, o.Points) < o.Width * 0.5f + hwSpur
                            + (o == host ? 1f : wallGap * 0.6f)))
                    {
                        clear = false;
                        break;
                    }
                }
                if (!clear) continue;

                if (pk.Contents.Count > 0)
                {
                    var content = Pick(pk.Contents, Unit(s, n + 8));
                    place.Content = content.Id;
                    place.Biome = content.Biome ?? "";
                    if (content.Placements.Count > 0) pieces[place] = content.Placements;
                }
                plan.Places.Add(place);
                plan.Paths.Add(spur);
                placed = true;
            }
            if (!placed) plan.Notes.Add($"graph: pocket {i + 1} found no room");
        }
    }

    /// <summary>
    /// Boards become zones centred on their places; set pieces become placements on the cells under them.
    /// </summary>
    static void Compile(WorldData w, GraphDefinition g, GraphPlan plan, Dictionary<PlannedPlace,
        List<PlacementDefinition>> pieces)
    {
        float cell = w.CellSize;
        foreach (var def in g.Places)
        {
            var place = plan.Place(def.Id);
            if (place == null || def.Board == null) continue;
            var zone = Copy(def.Board);
            if (string.IsNullOrEmpty(zone.Id)) zone.Id = def.Id;
            zone.Origin =
            [
                (int)MathF.Round(place.Centre.X / cell - zone.Cells[0] * 0.5f),
                (int)MathF.Round(place.Centre.Y / cell - zone.Cells[1] * 0.5f),
            ];
            if (place.Height < zone.Height[0] || place.Height > zone.Height[1])
                plan.Problems.Add($"graph: board '{zone.Id}' has a height window " +
                                  $"[{zone.Height[0]}, {zone.Height[1]}] that misses its place's floor {place.Height}");
            plan.Zones.Add(zone);
        }
        foreach (var (place, list) in pieces)
        {
            bool board = g.Places.Find(d => d.Id == place.Id)?.Board != null;
            foreach (var piece in list)
            {
                var off = piece.Offset is { Length: 2 } ? new Vector2(piece.Offset[0], piece.Offset[1]) : Vector2.Zero;
                var at = place.Origin + place.Forward * off.X + place.Side * off.Y;
                // WHY: the model's +x along the place's frame turned by the piece's rotation; Godot turns +x toward -z
                float r = piece.Rotation * MathF.PI / 180f;
                var x = place.Forward * MathF.Cos(r) - place.Side * MathF.Sin(r);
                int sx = piece.Cells is { Length: 2 } ? piece.Cells[0] : 1,
                    sz = piece.Cells is { Length: 2 } ? piece.Cells[1] : 1;
                plan.Placements.Add(new PlacementDefinition
                {
                    Id = $"{place.Id}_{piece.Id}",
                    Scene = piece.Scene,
                    Cell = [(int)MathF.Round(at.X / cell - sx * 0.5f), (int)MathF.Round(at.Y / cell - sz * 0.5f)],
                    Cells = [sx, sz],
                    Rotation = MathF.Atan2(-x.Y, x.X) * 180f / MathF.PI,
                    Fit = piece.Fit,
                    Fill = piece.Fill,
                    Elevation = piece.Elevation,
                    Water = piece.Water,
                    Decor = piece.Decor || !board,
                });
            }
        }
    }

    /// <summary>
    /// Place ids along the shortest chain of paths (by first-route length) from one place to another; null when none
    /// leads there.
    /// </summary>
    static List<string> ShortestRoute(GraphPlan plan, string from, string to)
    {
        var dist = plan.Places.ToDictionary(p => p.Id, _ => float.MaxValue);
        var prev = new Dictionary<string, string>();
        var open = new HashSet<string>(dist.Keys);
        dist[from] = 0;
        while (open.Count > 0)
        {
            string u = open.MinBy(id => dist[id]);
            if (dist[u] == float.MaxValue || u == to) break;
            open.Remove(u);
            foreach (var path in plan.Paths)
            {
                if (path.Route != 0 || path.Spur) continue;
                string v = path.From == u ? path.To : path.To == u ? path.From : null;
                if (v == null || !open.Contains(v)) continue;
                float d = dist[u] + path.Length;
                if (d < dist[v]) { dist[v] = d; prev[v] = u; }
            }
        }
        if (dist[to] == float.MaxValue) return null;
        var route = new List<string> { to };
        while (route[^1] != from) route.Add(prev[route[^1]]);
        route.Reverse();
        return route;
    }

    /// <summary>Position, unit direction and floor height at a fraction of a route's length.</summary>
    static (Vector2 at, Vector2 tangent, float height) PointAlong(PlannedPath path, float t)
    {
        int i = Math.Clamp((int)MathF.Round(t * (path.Points.Count - 1)), 1, path.Points.Count - 1);
        var d = path.Points[i] - path.Points[i - 1];
        return (path.Points[i], d.LengthSquared() > 1e-8f ? Vector2.Normalize(d) : Vector2.UnitX, path.Heights[i]);
    }

    public static float DistanceToPolyline(Vector2 p, List<Vector2> pts)
    {
        float best = float.MaxValue;
        for (int i = 1; i < pts.Count; i++) best = MathF.Min(best, DistanceToSegment(p, pts[i - 1], pts[i]));
        return pts.Count == 1 ? Vector2.Distance(p, pts[0]) : best;
    }

    static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float t = ab.LengthSquared() > 1e-8f ? Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f) : 0f;
        return Vector2.Distance(p, a + ab * t);
    }

    /// <summary>
    /// The frame's z for a facing: a quarter turn of it, the other way round when the plan is mirrored.
    /// </summary>
    static Vector2 Perpendicular(Vector2 forward, bool mirrored) =>
        mirrored ? new Vector2(forward.Y, -forward.X) : new Vector2(-forward.Y, forward.X);

    static Vector2 Turned(Vector2 d, float angle) =>
        new(d.X * MathF.Cos(angle) - d.Y * MathF.Sin(angle), d.X * MathF.Sin(angle) + d.Y * MathF.Cos(angle));

    static bool RingOnLand(WorldData w, Vector2 centre, float radius)
    {
        for (int k = 0; k < 8; k++)
        {
            float a = k * MathF.Tau / 8;
            if (LandAt(w, centre + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius) < 0.8f) return false;
        }
        return true;
    }

    static bool InRiver(WorldData w, Vector2 p, float margin) =>
        w.Rivers.Any(r => r.Course.Count > 1 && DistanceToPolyline(p, r.Course) < r.River.Width * 0.5f + margin);

    /// <summary>The shape stage's land mask at a position in metres (nearest sample, clamped to the map).</summary>
    static float LandAt(WorldData w, Vector2 p) =>
        w.LandMask[w.Index(Math.Clamp((int)MathF.Round(p.X / w.SampleSpacing), 0, w.Samples - 1),
                           Math.Clamp((int)MathF.Round(p.Y / w.SampleSpacing), 0, w.Samples - 1))];

    static Vector2 Clamp(Vector2 p, float margin, float size) =>
        Vector2.Clamp(p, new Vector2(MathF.Min(margin, size * 0.5f)),
            new Vector2(MathF.Max(size - margin, size * 0.5f)));

    static PocketContentDefinition Pick(List<PocketContentDefinition> pool, float u)
    {
        float total = pool.Sum(c => MathF.Max(0f, c.Weight)), pick = u * total;
        foreach (var c in pool)
        {
            pick -= MathF.Max(0f, c.Weight);
            if (pick < 0) return c;
        }
        return pool[^1];
    }

    static ZoneDefinition Copy(ZoneDefinition z) => new()
    {
        Id = z.Id, Cells = (int[])z.Cells.Clone(), Height = (float[])z.Height.Clone(), Blend = z.Blend, Level = z.Level,
        Smooth = z.Smooth, MaxSlope = z.MaxSlope, Corner = z.Corner, Ragged = z.Ragged, TouchesSea = z.TouchesSea,
        MinBuildable = z.MinBuildable,
    };

    static float Unit(uint seed, int n) => Seeds.Unit(Seeds.Hash(n, 0, seed));
}
