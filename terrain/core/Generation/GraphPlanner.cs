#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Terrain.Core.Level;
using Terrain.Core.World;

namespace Terrain.Core.Generation;

/// <summary>
/// Lays a layout graph out on the map for one seed. The whole plan is turned or mirrored, every place moves within its
/// jitter (shore places slide onto the coast), overlapping places are pushed apart, and every path becomes a wandering
/// route (two for a loop). The plan is then checked: paths through other places, corridors running together, paths in
/// the sea, climbs steeper than the grade allows, an entrance that no path leads from to the exit. A plan with problems
/// is tried again with a new sub-seed, the way Dead Cells tries another room until one fits; the attempt with the
/// fewest problems is kept and its problems become level issues. Pockets then branch off the main route where they
/// find room, and boards and set pieces become zones and placements. Random choices are seeded by the place, path or
/// pocket they belong to, so editing one leaves the others where they were.
/// </summary>
public static class GraphPlanner
{
    /// <summary>Metres kept between a place's open ground and the map edge.</summary>
    const float Margin = 6f;
    /// <summary>Metres kept between the open ground of two places.</summary>
    const float Gap = 6f;
    /// <summary>Metres between route points.</summary>
    const float Step = 2f;

    /// <summary>Quarter turns and mirroring for a seed; the generator turns the layout's stamps by the same.</summary>
    public static (int turns, bool mirrored) Orientation(GraphOrient orient, uint seed)
    {
        uint h = Seeds.Mix(seed ^ 0x2545f491u);
        return orient switch
        {
            GraphOrient.Flip => (0, (h & 1) == 1),
            GraphOrient.Any => ((int)(h >> 1 & 3), (h & 1) == 1),
            _ => (0, false),
        };
    }

    /// <summary>A map-fraction position (0..1) turned about the map centre.</summary>
    public static Vector2 Turn(Vector2 at, int turns, bool mirrored) => Rotate(at - new Vector2(0.5f), turns, mirrored) + new Vector2(0.5f);

    /// <summary>Undoes <see cref="Turn"/>: a map-fraction position back to where it is on the authored plan.</summary>
    public static Vector2 Unturn(Vector2 at, int turns, bool mirrored)
    {
        var d = at - new Vector2(0.5f);
        for (int i = 0; i < (4 - turns % 4) % 4; i++) d = new Vector2(-d.Y, d.X);
        if (mirrored) d.X = -d.X;
        return d + new Vector2(0.5f);
    }

    /// <summary>A direction turned like <see cref="Turn"/>: mirrored left-right first, then quarter turns.</summary>
    public static Vector2 Rotate(Vector2 d, int turns, bool mirrored)
    {
        if (mirrored) d.X = -d.X;
        for (int i = 0; i < turns; i++) d = new Vector2(-d.Y, d.X);
        return d;
    }

    /// <param name="w">The world after the shape and stamps: shore places look for the coast in its heights.</param>
    public static GraphPlan Plan(WorldData w, GraphDefinition g, uint seed)
    {
        var (turns, mirrored) = Orientation(g.Orient, seed);
        GraphPlan best = null;
        for (int attempt = 0; attempt < Math.Max(1, g.Attempts); attempt++)
        {
            var plan = TryPlan(w, g, Seeds.Derive(seed, "attempt:" + attempt), turns, mirrored);
            plan.Attempt = attempt;
            if (best == null || plan.Problems.Count < best.Problems.Count) best = plan;
            if (best.Problems.Count == 0) break;
        }
        // set pieces per planned place: the authored ones now, the pockets' as they are picked
        var pieces = new Dictionary<PlannedPlace, List<PlacementDefinition>>();
        foreach (var def in g.Places)
            if (best.Place(def.Id) is { } place && def.Placements.Count > 0) pieces[place] = def.Placements;
        AddPockets(w, g, best, Seeds.Derive(seed, "pockets"), pieces);
        Compile(w, g, best, pieces);
        return best;
    }

    static GraphPlan TryPlan(WorldData w, GraphDefinition g, uint seed, int turns, bool mirrored)
    {
        var plan = new GraphPlan { Turns = turns, Mirrored = mirrored, Walls = g.Walls ?? new WallsDefinition() };
        float size = w.Size;
        var planX = Rotate(Vector2.UnitX, turns, mirrored);
        var planZ = Rotate(Vector2.UnitY, turns, mirrored);

        foreach (var def in g.Places)
        {
            if (plan.Place(def.Id) != null)
            {
                plan.Problems.Add($"graph: place '{def.Id}' is defined twice");
                continue;
            }
            uint s = Seeds.Derive(seed, "place:" + def.Id);
            var at = def.At is { Length: 2 } ? new Vector2(def.At[0], def.At[1]) : new Vector2(0.5f);
            var p = Turn(at, turns, mirrored) * size;
            float angle = Unit(s, 1) * MathF.Tau, r = def.Jitter * size * MathF.Sqrt(Unit(s, 2));
            p += new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * r;
            var place = new PlannedPlace
            {
                Id = def.Id, Role = def.Role, Radius = MathF.Max(1f, def.Radius), Height = def.Height, Shore = def.Shore,
                Biome = def.Biome ?? "", Forward = planX, Side = planZ,
            };
            place.Centre = Clamp(p, place.Radius + Margin, size);
            if (def.Shore && !SnapToCoast(w, place, mirrored)) plan.Problems.Add($"graph: shore place '{def.Id}' found no coast with deep water off it");
            plan.Places.Add(place);
        }
        Relax(plan, size);
        foreach (var place in plan.Places)
        {
            if (place.Shore) continue;
            place.Origin = place.Centre;
            if (LandAt(w, place.Centre) < 0.9f) plan.Problems.Add($"graph: place '{place.Id}' is in the sea");
        }

        foreach (var def in g.Paths)
        {
            var a = plan.Place(def.From);
            var b = plan.Place(def.To);
            if (a == null || b == null)
            {
                plan.Problems.Add($"graph: path {def.From}-{def.To} names a place that doesn't exist");
                continue;
            }
            uint s = Seeds.Derive(seed, $"path:{def.From}:{def.To}");
            int routes = def.Loop > 0 ? 2 : 1;
            for (int route = 0; route < routes; route++)
            {
                var path = new PlannedPath { From = a.Id, To = b.Id, Width = MathF.Max(1f, def.Width), Road = MathF.Max(0f, def.Road), Route = route };
                float bow = routes == 1 ? 0f : route == 0 ? def.Loop : -def.Loop;
                // from shore places the road starts at the coast point, where their jetty is
                Route(path, a.Origin, b.Origin, a.Height, b.Height, a.Radius, b.Radius, def.Wander, bow, Seeds.Mix(s + (uint)route * 7919u));
                plan.Paths.Add(path);
            }
        }
        FaceTheirPaths(g, plan, mirrored);
        JoinRoads(plan);
        CheckPaths(w, g, plan);

        var entrance = plan.Places.Find(p => p.Role == PlaceRole.Entrance);
        var exit = plan.Places.Find(p => p.Role == PlaceRole.Exit);
        if (entrance != null && exit != null)
        {
            var route = ShortestRoute(plan, entrance.Id, exit.Id);
            if (route == null) plan.Problems.Add($"graph: no path leads from '{entrance.Id}' to '{exit.Id}'");
            else
            {
                plan.MainRoute.AddRange(route);
                for (int i = 1; i < route.Count; i++)
                    foreach (var path in plan.Paths)
                        if ((path.From == route[i - 1] && path.To == route[i]) || (path.From == route[i] && path.To == route[i - 1])) path.Main = true;
            }
        }
        return plan;
    }

    /// <summary>
    /// Moves a shore place onto the coast: out from the map centre along its bearing to where the land meets the sea,
    /// then back inland by half its radius. It faces the sea (down the land's slope there) and measures its
    /// placements from the coast point. Fails when there is no coast, or no water a metre deep within 10 m of it.
    /// </summary>
    static bool SnapToCoast(WorldData w, PlannedPlace place, bool mirrored)
    {
        var mid = new Vector2(w.Size * 0.5f);
        var bearing = place.Centre - mid;
        bearing = bearing.LengthSquared() > 1e-4f ? Vector2.Normalize(bearing) : place.Forward;
        for (float t = 0; t < w.Size; t += 0.5f)
        {
            var q = mid + bearing * t;
            if (q.X < 0 || q.Y < 0 || q.X > w.Size || q.Y > w.Size) return false;
            if (w.HeightAt(q.X, q.Y) >= 0f) continue;
            // seaward: down the land mask's slope at the coast, which follows its bays and headlands
            const float e = 4f;
            var down = new Vector2(LandAt(w, q - Vector2.UnitX * e) - LandAt(w, q + Vector2.UnitX * e),
                                   LandAt(w, q - Vector2.UnitY * e) - LandAt(w, q + Vector2.UnitY * e));
            var sea = down.LengthSquared() > 1e-6f ? Vector2.Normalize(Vector2.Normalize(down) + bearing * 0.5f) : bearing;
            place.Origin = q;
            place.Centre = q - sea * place.Radius * 0.5f;
            place.Forward = sea;
            place.Side = Perpendicular(sea, mirrored);
            var off = q + sea * 10f;
            return w.HeightAt(off.X, off.Y) < -1f;
        }
        return false;
    }

    /// <summary>Pushes overlapping places apart; shore places hold their spot on the coast.</summary>
    static void Relax(GraphPlan plan, float size)
    {
        var places = plan.Places;
        for (int it = 0; it < 40; it++)
        {
            bool moved = false;
            for (int i = 0; i < places.Count; i++)
                for (int j = i + 1; j < places.Count; j++)
                {
                    var a = places[i];
                    var b = places[j];
                    if (a.Shore && b.Shore) continue;
                    var d = b.Centre - a.Centre;
                    float len = d.Length(), need = a.Radius + b.Radius + Gap;
                    if (len >= need) continue;
                    var dir = len > 1e-3f ? d / len : Vector2.UnitX;
                    float push = need - len, shareA = a.Shore ? 0f : b.Shore ? 1f : 0.5f;
                    a.Centre = Clamp(a.Centre - dir * push * shareA, a.Radius + Margin, size);
                    b.Centre = Clamp(b.Centre + dir * push * (1f - shareA), b.Radius + Margin, size);
                    moved = true;
                }
            if (!moved) break;
        }
        for (int i = 0; i < places.Count; i++)
            for (int j = i + 1; j < places.Count; j++)
                if (Vector2.Distance(places[i].Centre, places[j].Centre) < places[i].Radius + places[j].Radius + 1f)
                    plan.Problems.Add($"graph: places '{places[i].Id}' and '{places[j].Id}' overlap");
    }

    /// <summary>
    /// A wandering route from a to b: a bow out to one side for a loop, then three rounds of midpoint displacement
    /// (each new midpoint nudged sideways by a share of its segment), two rounds of corner cutting, and points every
    /// <see cref="Step"/> metres. The floor holds each end's height across that end's open ground and climbs between.
    /// </summary>
    static void Route(PlannedPath path, Vector2 a, Vector2 b, float ha, float hb, float ra, float rb, float wander, float bow, uint seed)
    {
        float length = Vector2.Distance(a, b);
        var dir = length > 1e-3f ? (b - a) / length : Vector2.UnitX;
        var pts = new List<Vector2> { a, b };
        int n = 0;
        if (bow != 0) pts.Insert(1, (a + b) * 0.5f + new Vector2(-dir.Y, dir.X) * bow * length + dir * (Unit(seed, n++) - 0.5f) * 0.2f * length);
        float amp = wander;
        for (int level = 0; level < 3; level++, amp *= 0.55f)
        {
            var next = new List<Vector2> { pts[0] };
            for (int i = 1; i < pts.Count; i++)
            {
                var d = pts[i] - pts[i - 1];
                float l = d.Length();
                var side = l > 1e-3f ? new Vector2(-d.Y, d.X) / l : Vector2.Zero;
                next.Add((pts[i - 1] + pts[i]) * 0.5f + side * (Unit(seed, n++) * 2f - 1f) * amp * l);
                next.Add(pts[i]);
            }
            pts = next;
        }
        for (int k = 0; k < 2; k++)
        {
            var next = new List<Vector2> { pts[0] };
            for (int i = 1; i < pts.Count; i++)
            {
                next.Add(Vector2.Lerp(pts[i - 1], pts[i], 0.25f));
                next.Add(Vector2.Lerp(pts[i - 1], pts[i], 0.75f));
            }
            next.Add(pts[^1]);
            pts = next;
        }

        float total = 0;
        for (int i = 1; i < pts.Count; i++) total += Vector2.Distance(pts[i - 1], pts[i]);
        int count = Math.Max(2, (int)MathF.Ceiling(total / Step) + 1);
        float climb = MathF.Max(1f, total - ra - rb);
        int seg = 1;
        float segStart = 0;
        for (int k = 0; k < count; k++)
        {
            float s = total * k / (count - 1);
            while (seg < pts.Count - 1 && segStart + Vector2.Distance(pts[seg - 1], pts[seg]) < s)
            {
                segStart += Vector2.Distance(pts[seg - 1], pts[seg]);
                seg++;
            }
            float segLength = MathF.Max(1e-4f, Vector2.Distance(pts[seg - 1], pts[seg]));
            path.Points.Add(Vector2.Lerp(pts[seg - 1], pts[seg], Math.Clamp((s - segStart) / segLength, 0f, 1f)));
            path.Heights.Add(ha + (hb - ha) * Math.Clamp((s - ra) / climb, 0f, 1f));
        }
    }

    /// <summary>Places that face their path turn their frame to point out along the first path that leaves them.</summary>
    static void FaceTheirPaths(GraphDefinition g, GraphPlan plan, bool mirrored)
    {
        foreach (var def in g.Places)
        {
            if (def.Facing != PlaceFacing.Path || def.Shore || plan.Place(def.Id) is not { } place) continue;
            var path = plan.Paths.Find(p => p.From == place.Id || p.To == place.Id);
            if (path == null) continue;
            var points = path.From == place.Id ? path.Points : Enumerable.Reverse(path.Points).ToList();
            int leave = points.FindIndex(p => Vector2.Distance(p, place.Centre) >= place.Radius);
            var d = points[leave < 0 ? points.Count - 1 : leave] - place.Centre;
            if (d.LengthSquared() < 1e-4f) continue;
            place.Forward = Vector2.Normalize(d);
            place.Side = Perpendicular(place.Forward, mirrored);
        }
    }

    /// <summary>
    /// Roads make one network, so none starts or ends in the middle of nowhere: a road that doesn't join the
    /// entrance's roads through other roads (without an entrance on a road, the biggest network's) is reported and
    /// left out. Its corridor stays.
    /// </summary>
    static void JoinRoads(GraphPlan plan)
    {
        var roads = plan.Paths.Where(p => p.Road > 0).ToList();
        var network = new Dictionary<string, int>();
        int count = 0;
        foreach (var start in roads.SelectMany(r => new[] { r.From, r.To }))
        {
            if (network.ContainsKey(start)) continue;
            var open = new Stack<string>();
            open.Push(start);
            network[start] = count;
            while (open.Count > 0)
            {
                string u = open.Pop();
                foreach (var r in roads)
                {
                    string v = r.From == u ? r.To : r.To == u ? r.From : null;
                    if (v != null && network.TryAdd(v, count)) open.Push(v);
                }
            }
            count++;
        }
        if (count < 2) return;
        var entrance = plan.Places.Find(p => p.Role == PlaceRole.Entrance);
        int keep = entrance != null && network.TryGetValue(entrance.Id, out int e) ? e
            : Enumerable.Range(0, count).MaxBy(k => roads.Count(r => network[r.From] == k));
        string whose = entrance != null && network.ContainsKey(entrance.Id) ? $"'{entrance.Id}'" : "the biggest network's";
        foreach (var group in roads.Where(r => network[r.From] != keep).GroupBy(r => (r.From, r.To)))
        {
            plan.Problems.Add($"graph: the road on path {group.Key.From}-{group.Key.To} doesn't join {whose} roads, so it is left out");
            foreach (var r in group) r.Road = 0f;
        }
    }

    /// <summary>Grades, paths through other places, paths in the sea or off the map, and corridors running together.</summary>
    static void CheckPaths(WorldData w, GraphDefinition g, GraphPlan plan)
    {
        float size = w.Size, wallGap = MathF.Max(4f, plan.Walls.Width * 0.5f);
        foreach (var path in plan.Paths)
        {
            var a = plan.Place(path.From);
            var b = plan.Place(path.To);
            string name = $"{a.Id}-{b.Id}";
            float hw = path.Width * 0.5f;
            float grade = MathF.Abs(b.Height - a.Height) / MathF.Max(1f, path.Length - a.Radius - b.Radius);
            if (grade > g.MaxGrade) plan.Problems.Add($"graph: path {name} climbs {grade:F2}, steeper than {g.MaxGrade:F2}");
            string through = null;
            bool wet = false, edge = false;
            foreach (var p in path.Points)
            {
                foreach (var other in plan.Places)
                    if (other != a && other != b && Vector2.Distance(p, other.Centre) < other.Radius + hw + 1f) through ??= other.Id;
                bool atEnd = Vector2.Distance(p, a.Centre) < a.Radius || Vector2.Distance(p, b.Centre) < b.Radius;
                if (!atEnd && LandAt(w, p) < 0.7f) wet = true;
                if (MathF.Min(MathF.Min(p.X, p.Y), MathF.Min(size - p.X, size - p.Y)) < hw + 2f) edge = true;
            }
            if (through != null) plan.Problems.Add($"graph: path {name} runs through '{through}'");
            if (wet) plan.Problems.Add($"graph: path {name} dips into the sea");
            if (edge) plan.Problems.Add($"graph: path {name} runs off the map");
        }
        for (int i = 0; i < plan.Paths.Count; i++)
            for (int j = i + 1; j < plan.Paths.Count; j++)
            {
                var pa = plan.Paths[i];
                var pb = plan.Paths[j];
                float need = (pa.Width + pb.Width) * 0.5f + wallGap;
                var shared = new[] { pa.From, pa.To }.Intersect(new[] { pb.From, pb.To }).Select(plan.Place).ToArray();
                foreach (var p in pa.Points)
                {
                    // near a place they share the corridors meet anyway
                    if (shared.Any(s => Vector2.Distance(p, s.Centre) < s.Radius + need)) continue;
                    if (DistanceToPolyline(p, pb.Points) >= need) continue;
                    plan.Problems.Add($"graph: paths {pa.From}-{pa.To} and {pb.From}-{pb.To} run together");
                    break;
                }
            }
    }

    /// <summary>
    /// Side pockets off the main route (any path when there is no entrance and exit): a point along the middle of a
    /// route, out to one side by the reach, open ground of the radius, a spur leading in. A pocket that finds no room
    /// after a few tries (on land, clear of other places and corridors) is skipped and noted.
    /// </summary>
    static void AddPockets(WorldData w, GraphDefinition g, GraphPlan plan, uint seed, Dictionary<PlannedPlace, List<PlacementDefinition>> pieces)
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
                float radius = Lerp(pk.Radius, Unit(s, n + 4));
                float reach = MathF.Max(Lerp(pk.Reach, Unit(s, n + 5)), radius + host.Width * 0.5f + 4f);
                var centre = q + dir * reach;
                if (MathF.Min(MathF.Min(centre.X, centre.Y), MathF.Min(size - centre.X, size - centre.Y)) < radius + Margin) continue;
                if (LandAt(w, centre) < 0.95f || !RingOnLand(w, centre, radius)) continue;
                if (plan.Places.Any(p => Vector2.Distance(centre, p.Centre) < radius + p.Radius + Gap)) continue;
                if (plan.Paths.Any(p => DistanceToPolyline(centre, p.Points) < radius + p.Width * 0.5f + (p == host ? 3f : wallGap))) continue;

                float rise = Math.Clamp(Lerp(pk.Rise, Unit(s, n + 6)), -g.MaxGrade * reach, g.MaxGrade * reach);
                var place = new PlannedPlace
                {
                    Id = $"pocket{i + 1}", Role = PlaceRole.Pocket, Centre = centre, Origin = centre, Radius = radius, Height = hq + rise,
                    Forward = dir, Side = Perpendicular(dir, plan.Mirrored),
                };
                // a spur's road only joins a road
                float road = host.Road > 0 ? MathF.Max(0f, pk.Road) : 0f;
                var spur = new PlannedPath { From = $"{host.From}-{host.To}", To = place.Id, Width = MathF.Max(1f, pk.Width), Road = road, Spur = true };
                Route(spur, q, centre, hq, place.Height, 0f, radius, pk.Wander, 0f, Seeds.Mix(s + (uint)n + 7u));
                bool clear = true;
                foreach (var p in spur.Points)
                {
                    // where it leaves the route it is beside the route by necessity
                    if (Vector2.Distance(p, q) < host.Width * 0.5f + hwSpur + 3f || Vector2.Distance(p, centre) < radius) continue;
                    if (LandAt(w, p) < 0.8f
                        || plan.Places.Any(o => Vector2.Distance(p, o.Centre) < o.Radius + hwSpur + 2f)
                        || plan.Paths.Any(o => DistanceToPolyline(p, o.Points) < o.Width * 0.5f + hwSpur + (o == host ? 1f : wallGap * 0.6f)))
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

    /// <summary>Boards become zones centred on their places; set pieces become placements on the cells under them.</summary>
    static void Compile(WorldData w, GraphDefinition g, GraphPlan plan, Dictionary<PlannedPlace, List<PlacementDefinition>> pieces)
    {
        float cell = w.CellSize;
        foreach (var def in g.Places)
        {
            var place = plan.Place(def.Id);
            if (place == null || def.Board == null) continue;
            var zone = Copy(def.Board);
            if (string.IsNullOrEmpty(zone.Id)) zone.Id = def.Id;
            zone.Origin = new[]
            {
                (int)MathF.Round(place.Centre.X / cell - zone.Cells[0] * 0.5f),
                (int)MathF.Round(place.Centre.Y / cell - zone.Cells[1] * 0.5f),
            };
            if (place.Height < zone.Height[0] || place.Height > zone.Height[1])
                plan.Problems.Add($"graph: board '{zone.Id}' has a height window [{zone.Height[0]}, {zone.Height[1]}] that misses its place's floor {place.Height}");
            plan.Zones.Add(zone);
        }
        foreach (var (place, list) in pieces)
        {
            bool board = g.Places.Find(d => d.Id == place.Id)?.Board != null;
            foreach (var piece in list)
            {
                var off = piece.Offset is { Length: 2 } ? new Vector2(piece.Offset[0], piece.Offset[1]) : Vector2.Zero;
                var at = place.Origin + place.Forward * off.X + place.Side * off.Y;
                // the model's +x along the place's frame turned by the piece's rotation; Godot turns +x toward -z
                float r = piece.Rotation * MathF.PI / 180f;
                var x = place.Forward * MathF.Cos(r) - place.Side * MathF.Sin(r);
                int sx = piece.Cells is { Length: 2 } ? piece.Cells[0] : 1, sz = piece.Cells is { Length: 2 } ? piece.Cells[1] : 1;
                plan.Placements.Add(new PlacementDefinition
                {
                    Id = $"{place.Id}_{piece.Id}",
                    Scene = piece.Scene,
                    Cell = new[] { (int)MathF.Round(at.X / cell - sx * 0.5f), (int)MathF.Round(at.Y / cell - sz * 0.5f) },
                    Cells = new[] { sx, sz },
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

    /// <summary>Place ids along the shortest chain of paths (by first-route length) from one place to another; null when none leads there.</summary>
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

    /// <summary>The frame's z for a facing: a quarter turn of it, the other way round when the plan is mirrored.</summary>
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

    /// <summary>The shape stage's land mask at a position in metres (nearest sample, clamped to the map).</summary>
    static float LandAt(WorldData w, Vector2 p) =>
        w.LandMask[w.Index(Math.Clamp((int)MathF.Round(p.X / w.SampleSpacing), 0, w.Samples - 1),
                           Math.Clamp((int)MathF.Round(p.Y / w.SampleSpacing), 0, w.Samples - 1))];

    static Vector2 Clamp(Vector2 p, float margin, float size) =>
        Vector2.Clamp(p, new Vector2(MathF.Min(margin, size * 0.5f)), new Vector2(MathF.Max(size - margin, size * 0.5f)));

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

    static float Unit(uint seed, int n) => (Seeds.Hash(n, 0, seed) >> 8) * (1f / 16777216f);
    static float Lerp(float[] range, float t) => range is { Length: > 0 } ? range[0] + (range[^1] - range[0]) * t : 0f;
}
