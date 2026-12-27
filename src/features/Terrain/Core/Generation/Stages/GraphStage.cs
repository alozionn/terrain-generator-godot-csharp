#nullable disable
using System.Numerics;

namespace Terrain;

/// <summary>
/// Turns a laid-out graph into terrain, the way Path of Exile's outdoor tiles follow their graph's edges, but on a
/// heightmap: a signed distance to the open ground (place discs and path corridors, outline wandered by `ragged`)
/// decides where the floor is and where walls rise. The floor is each place's height, carried along its paths and
/// mixed softly where features meet; walls rise beside it over the wall width to the wall height (varied by noise),
/// so a corridor that climbs has walls that climb with it. Detail noise and erosion then run as for any layout, and
/// <see cref="Settle"/> calms the open ground again. Also writes <see cref="WorldData.Wall"/>,
/// <see cref="WorldData.Path"/> and <see cref="WorldData.RoadEdge"/> for painting and foliage, and pins places' biomes.
/// </summary>
public static class GraphStage
{
    /// <summary>Metres over which the floors of neighbouring features mix.</summary>
    const float FloorBlend = 5f;
    /// <summary>
    /// Metres past a road's edge over which the road field fades, so foliage keeps clear of the road.
    /// </summary>
    const float RoadClearance = 3f;
    /// <summary>
    /// Metres over which roads that meet round into each other (a smooth minimum of their distances): where two
    /// paths leave a place at an angle, the inside of the corner fills in a curve instead of a sharp notch.
    /// </summary>
    const float RoadFillet = 4f;

    /// <summary>After the stamps: open floors and walls.</summary>
    /// <param name="landHeight">The falloff's land height: the graph replaces it with its own floors and walls.</param>
    public static void Shape(WorldData w, GraphPlan plan, float landHeight, uint seed)
    {
        var walls = plan.Walls;
        int n = w.Samples;
        float wallWidth = MathF.Max(1f, walls.Width);
        float reach = wallWidth + walls.Ragged + 4f * FloorBlend;
        var features = Features(plan);
        var dist = new float[n * n];
        var road = new float[n * n];
        Array.Fill(dist, reach);
        Array.Fill(road, float.MaxValue);

        // WHY: pass 1: signed distance to the open ground (negative inside), and distance past the roads' edge: the
        // nearest stretch of each path, then the paths rounded into each other
        var own = new float[n * n];
        Array.Fill(own, float.MaxValue);
        var touched = new List<int>();
        int current = -1;
        void Merge()
        {
            foreach (int i in touched)
            {
                road[i] = SmoothMin(road[i], own[i], RoadFillet);
                own[i] = float.MaxValue;
            }
            touched.Clear();
        }
        foreach (var f in features)
        {
            if (f.Path != current) { Merge(); current = f.Path; }
            Visit(w, f, reach, (i, d, _, roadEdge) =>
            {
                if (d < dist[i]) dist[i] = d;
                if (roadEdge >= own[i]) return;
                if (own[i] == float.MaxValue) touched.Add(i);
                own[i] = roadEdge;
            });
        }
        Merge();

        // WHY: pass 2: floor height, each feature weighted by how much farther it is than the nearest; ground far from
        // every feature takes the mean place height
        float fallback = plan.Places.Count > 0 ? plan.Places.Average(p => p.Height) : landHeight;
        var sumW = new float[n * n];
        var sumH = new float[n * n];
        foreach (var f in features)
            Visit(w, f, reach, (i, d, h, _) =>
            {
                float k = MathF.Exp(-(d - dist[i]) / FloorBlend);
                sumW[i] += k;
                sumH[i] += k * h;
            });

        var edge = new Noise(Seeds.Derive(seed, "edge"));
        var tops = new Noise(Seeds.Derive(seed, "tops"));
        var surface = new float[n * n];
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                int i = w.Index(x, z);
                float px = x * w.SampleSpacing, pz = z * w.SampleSpacing;
                float kf = MathF.Exp(-(reach - dist[i]) / FloorBlend);
                float floor = (sumH[i] + kf * fallback) / (sumW[i] + kf);
                float path = road[i] == float.MaxValue ? 0f : 1f - Maths.SmoothStep(-0.5f, RoadClearance, road[i]);
                // WHY: the outline wanders, but never across a road
                float d = dist[i] + walls.Ragged * Math.Clamp(edge.Fbm(px * 0.05f, pz * 0.05f, 3) * 2f, -1f, 1f)
                    * (1f - path);
                float height = walls.Height
                    * Math.Clamp(1f + walls.Noise * 1.6f * tops.Fbm(px * 0.02f, pz * 0.02f, 3), 0.25f, 1.8f);
                float ground = floor + height * Maths.SmoothStep(0f, wallWidth, d);
                w.Height[i] += w.LandMask[i] * (ground - landHeight);
                w.Wall[i] = Maths.SmoothStep(0f, wallWidth * 0.5f, d);
                w.Path[i] = path;
                w.RoadEdge[i] = road[i];
                surface[i] = w.Height[i];
            }
        plan.Surface = surface;
    }

    /// <summary>
    /// After detail and erosion: the open ground keeps only <c>floorDetail</c> of what they added (roads half that),
    /// easing back to all of it into the walls, and roads lose their erosion paint.
    /// </summary>
    public static void Settle(WorldData w, GraphPlan plan)
    {
        if (plan.Surface == null) return;
        float keepFloor = Math.Clamp(plan.Walls.FloorDetail, 0f, 1f);
        for (int i = 0; i < w.Height.Length; i++)
        {
            float wall = w.Wall[i], path = w.Path[i];
            if (wall >= 1f && path <= 0f) continue;
            float keep = keepFloor * (1f - 0.5f * path) + (1f - keepFloor * (1f - 0.5f * path)) * wall;
            w.Height[i] = plan.Surface[i] + (w.Height[i] - plan.Surface[i]) * keep;
            w.Ridge[i] *= 1f - path;
        }
        plan.Surface = null;
    }

    /// <summary>
    /// After the biomes: the region under each place with a biome, and any region whose centre lies on its open
    /// ground, take that biome whatever their climate.
    /// </summary>
    public static void PinBiomes(WorldData w, GraphPlan plan, List<string> issues)
    {
        foreach (var place in plan.Places)
        {
            if (string.IsNullOrEmpty(place.Biome)) continue;
            int b = Array.IndexOf(w.BiomeIds, place.Biome);
            if (b < 0)
            {
                issues.Add($"graph: place '{place.Id}' wants biome '{place.Biome}', " +
                           "which is not one of the level's regional foliage sets");
                continue;
            }
            int sx = Math.Clamp((int)MathF.Round(place.Centre.X / w.SampleSpacing), 0, w.Samples - 1);
            int sz = Math.Clamp((int)MathF.Round(place.Centre.Y / w.SampleSpacing), 0, w.Samples - 1);
            int r = w.Region[w.Index(sx, sz)];
            if (r >= 0 && r < w.RegionBiome.Length) w.RegionBiome[r] = (short)b;
            for (int k = 0; k < w.RegionCentres.Length && k < w.RegionBiome.Length; k++)
            {
                var (cx, cz) = w.RegionCentres[k];
                if (Vector2.Distance(new Vector2(cx, cz), place.Centre) < place.Radius) w.RegionBiome[k] = (short)b;
            }
        }
    }

    /// <summary>
    /// Whether one can walk from a to b (metres) over open ground: above the sea, off the walls (wall field below
    /// 0.5) and no steeper than <paramref name="maxSlope"/> (rise over run) between neighbouring samples.
    /// </summary>
    public static bool Reachable(WorldData w, Vector2 a, Vector2 b, float maxSlope = 0.6f)
    {
        int n = w.Samples;
        int Sample(Vector2 p) =>
            w.Index(Math.Clamp((int)MathF.Round(p.X / w.SampleSpacing), 0, n - 1),
            Math.Clamp((int)MathF.Round(p.Y / w.SampleSpacing), 0, n - 1));
        bool Open(int i) => w.Bridge[i] || (w.Height[i] > 0.05f && w.Wall[i] < 0.5f);
        int start = Sample(a), goal = Sample(b);
        if (!Open(start) || !Open(goal)) return false;
        var seen = new bool[n * n];
        var queue = new Queue<int>();
        seen[start] = true;
        queue.Enqueue(start);
        float rise = maxSlope * w.SampleSpacing;
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            if (i == goal) return true;
            int x = i % n, z = i / n;
            foreach (int j in new[] { x > 0 ? i - 1 : -1, x < n - 1 ? i + 1 : -1, z > 0 ? i - n : -1,
                z < n - 1 ? i + n : -1 })
            {
                if (j < 0 || seen[j] || !Open(j)) continue;
                if (!w.Bridge[i] && !w.Bridge[j] && MathF.Abs(w.Height[j] - w.Height[i]) > rise) continue;
                seen[j] = true;
                queue.Enqueue(j);
            }
        }
        return false;
    }

    /// <summary>
    /// A disc (a place) or a capsule (a stretch of path): its ends, half-width, floor heights, road half-width (below 0
    /// for none) and which path it belongs to (-1 for a place). A path's stretches come one after another.
    /// </summary>
    readonly record struct Feature(Vector2 A, Vector2 B, float HalfWidth, float HeightA, float HeightB, float RoadHalf,
        int Path);

    static List<Feature> Features(GraphPlan plan)
    {
        var list = new List<Feature>();
        foreach (var p in plan.Places) list.Add(new Feature(p.Centre, p.Centre, p.Radius, p.Height, p.Height, -1f, -1));
        for (int j = 0; j < plan.Paths.Count; j++)
        {
            var path = plan.Paths[j];
            for (int k = 1; k < path.Points.Count; k++)
                list.Add(new Feature(path.Points[k - 1], path.Points[k], path.Width * 0.5f, path.Heights[k - 1],
                    path.Heights[k],
                    path.Road > 0 ? path.Road * 0.5f : -1f, j));
        }
        return list;
    }

    /// <summary>
    /// The smaller of two distances, pulled lower where they are within <paramref name="k"/> of each other (polynomial
    /// smooth minimum), which rounds the corner where two shapes meet. <see cref="float.MaxValue"/> stands for none.
    /// </summary>
    static float SmoothMin(float a, float b, float k)
    {
        if (a == float.MaxValue || b == float.MaxValue) return MathF.Min(a, b);
        float h = MathF.Max(k - MathF.Abs(a - b), 0f) / k;
        return MathF.Min(a, b) - h * h * k * 0.25f;
    }

    /// <summary>
    /// Calls <paramref name="visit"/>(sample, signed distance, floor height, distance past the road edge) for every
    /// sample within reach of a feature.
    /// </summary>
    static void Visit(WorldData w, Feature f, float reach, Action<int, float, float, float> visit)
    {
        float r = f.HalfWidth + reach;
        int x0 = Math.Max(0, (int)MathF.Floor((MathF.Min(f.A.X, f.B.X) - r) / w.SampleSpacing));
        int x1 = Math.Min(w.Samples - 1, (int)MathF.Ceiling((MathF.Max(f.A.X, f.B.X) + r) / w.SampleSpacing));
        int z0 = Math.Max(0, (int)MathF.Floor((MathF.Min(f.A.Y, f.B.Y) - r) / w.SampleSpacing));
        int z1 = Math.Min(w.Samples - 1, (int)MathF.Ceiling((MathF.Max(f.A.Y, f.B.Y) + r) / w.SampleSpacing));
        var ab = f.B - f.A;
        float len2 = ab.LengthSquared();
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                var p = new Vector2(x * w.SampleSpacing, z * w.SampleSpacing);
                float t = len2 > 1e-8f ? Math.Clamp(Vector2.Dot(p - f.A, ab) / len2, 0f, 1f) : 0f;
                float d = Vector2.Distance(p, f.A + ab * t);
                if (d - f.HalfWidth >= reach) continue;
                visit(w.Index(x, z), d - f.HalfWidth, f.HeightA + (f.HeightB - f.HeightA) * t,
                    f.RoadHalf < 0 ? float.MaxValue : d - f.RoadHalf);
            }
    }
}
