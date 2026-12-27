using System.Numerics;

namespace Terrain;

/// <summary>
/// The land beyond the map: a coarse world of its own around it, so its ground is painted and planted by the same
/// rules as the map's. It starts on the map's edge heights (a river running off the map runs on) and turns into hills.
/// </summary>
public static class SurroundStage
{
    /// <summary>Metres the ring's samples under the map lie below its edge, so the two never fight for a pixel.</summary>
    const float Tuck = 2f;

    /// <summary>Metres the sea past the map deepens to.</summary>
    const float SeaBed = -25f;

    /// <summary>Metres above and below the water that a coast is flattened over.</summary>
    const float Beach = 3f;

    /// <returns>Null for a layout without land beyond its map.</returns>
    public static WorldData? Run(WorldData map, SurroundDefinition? def, PaletteDefinition palette, uint seed)
    {
        if (def is not { Reach: > 0 }) return null;
        // WHY: whole steps across the map, so a row of samples lies exactly on each of its edges
        int across = Math.Max(2, (int)MathF.Round(map.Size / MathF.Max(1f, def.Spacing)));
        float spacing = map.Size / across;
        int margin = Math.Max(2, (int)MathF.Ceiling(def.Reach / spacing));
        var ring = new WorldData(across + 2 * margin + 1, spacing, 1)
        {
            Origin = -margin * spacing, Hole = (margin, margin + across),
        };

        Array.Fill(ring.Wall, 1f);
        var noise = new Noise(Seeds.Derive(seed, "surround"));
        for (int z = 0; z < ring.Samples; z++)
            for (int x = 0; x < ring.Samples; x++)
            {
                float px = ring.Origin + x * spacing, pz = ring.Origin + z * spacing;
                float dx = MathF.Max(MathF.Max(-px, px - map.Size), 0f), dz = MathF.Max(MathF.Max(-pz, pz - map.Size), 0f);
                float off = MathF.Sqrt(dx * dx + dz * dz);
                bool under = x > ring.Hole.From && x < ring.Hole.To && z > ring.Hole.From && z < ring.Hole.To;
                // WHY: farther out it takes a longer stretch of the edge, or every bump of it would run on as a furrow
                float edge = 0f;
                for (int tap = -2; tap <= 2; tap++) edge += Edge(map, px + tap * off * 0.3f, pz + tap * off * 0.3f, spacing) / 5f;
                // WHY: past the map a coast wanders on instead of running out square to its edge
                float sway = off * 1.2f * noise.Fbm(px * 0.012f + 57f, pz * 0.012f, 3);
                float land = map.Sample(map.LandMask, px + sway, pz + sway);
                // WHY: valleys between the hills, but never down to the water
                float hill = def.Hills * Math.Clamp(0.45f + 0.75f * noise.Fbm(px * def.Frequency, pz * def.Frequency, 4), 0.08f, 1f);
                float t = Maths.SmoothStep(0f, MathF.Max(1f, def.Blend), off);
                float crowns = def.Canopy * (0.75f + 0.5f * Seeds.Unit(Seeds.Hash(x, z, seed)))
                    * Maths.SmoothStep(def.FoliageReach * 0.5f, def.FoliageReach, off);
                int i = ring.Index(x, z);
                // WHY: where the map's edge is sea, the sea goes on
                ring.LandMask[i] = land;
                float high = Maths.Lerp(edge, Maths.Lerp(SeaBed, hill, land), t) + crowns * land;
                // WHY: ground close to the water flattens into a beach, away from the edge it has to match
                float beach = MathF.Min(1f, MathF.Abs(high) / Beach);
                ring.Height[i] = under ? edge - Tuck : high * Maths.Lerp(1f, beach, Maths.SmoothStep(0f, 80f, off));
            }
        BandStage.Run(ring, palette);
        return ring;
    }

    /// <summary>
    /// The map's nearest edge height, lowered by as much as a straight line to the next coarse sample would stand above
    /// the map's finer edge.
    /// </summary>
    static float Edge(WorldData map, float px, float pz, float spacing)
    {
        float cx = Math.Clamp(px, 0f, map.Size), cz = Math.Clamp(pz, 0f, map.Size), here = map.HeightAt(cx, cz), over = 0f;
        var (ax, az) = px <= 0f || px >= map.Size ? (0f, 1f) : (1f, 0f);
        foreach (float way in new[] { -spacing, spacing })
        {
            float next = map.HeightAt(cx + ax * way, cz + az * way);
            for (float t = 0f; t <= spacing; t += map.SampleSpacing * 0.5f)
            {
                float part = t / spacing * way;
                over = MathF.Max(over, Maths.Lerp(here, next, t / spacing) - map.HeightAt(cx + ax * part, cz + az * part));
            }
        }
        return here - over;
    }

    /// <summary>
    /// Plants the ring within reach of the map, in the map's own metres; what they paint on the ground stays on all of it.
    /// </summary>
    public static FoliageResult Plant(WorldData ring, SurroundDefinition def, IReadOnlyList<FoliageSetDefinition> sets,
        uint seed)
    {
        var all = FoliageStage.Run(ring, sets, Seeds.Derive(seed, "surround"));
        float size = (ring.Hole.To - ring.Hole.From) * ring.SampleSpacing;
        // WHY: under the trees next to the map its ground must match the map's, which no crown colour covers
        for (int z = 0; z < ring.Samples; z++)
            for (int x = 0; x < ring.Samples; x++)
                all.CoverAmount[ring.Index(x, z)] *= Maths.SmoothStep(def.FoliageReach * 0.4f, def.FoliageReach,
                    Past(ring.Origin + x * ring.SampleSpacing, ring.Origin + z * ring.SampleSpacing, size));
        foreach (var (mesh, list) in all.ByMesh)
            all.ByMesh[mesh] = [.. list.Select(f => f with { X = f.X + ring.Origin, Z = f.Z + ring.Origin })
                .Where(f => Drawn(f, size, def.FoliageReach))];
        return all;
    }

    /// <summary>Carries the paint of the map's edge on past it and lets it fade, so no line shows where the two meet.</summary>
    /// <param name="cover">What the plants of the ring and of the map paint on their ground.</param>
    public static void Match(WorldData ring, GroundMaps paint, WorldData map, GroundMaps mapPaint,
        (FoliageResult Ring, FoliageResult Map) cover)
    {
        const float fade = 45f;
        var (outer, inner) = cover;
        for (int z = 0; z < ring.Samples; z++)
            for (int x = 0; x < ring.Samples; x++)
            {
                float px = ring.Origin + x * ring.SampleSpacing, pz = ring.Origin + z * ring.SampleSpacing;
                float own = Maths.SmoothStep(0f, fade, Past(px, pz, map.Size));
                if (own >= 1f) continue;
                int i = ring.Index(x, z), m = map.Index(Nearest(map, px), Nearest(map, pz));
                paint.Tint[i] = Vector3.Lerp(mapPaint.Tint[m], paint.Tint[i], own);
                for (int s = 0; s < GroundMaps.Slots; s++)
                    paint.Weights[i * GroundMaps.Slots + s] = Maths.Lerp(mapPaint.Weights[m * GroundMaps.Slots + s],
                        paint.Weights[i * GroundMaps.Slots + s], own);
                float amount = inner.CoverAmount[m];
                outer.CoverColor[i] = amount <= 0f ? outer.CoverColor[i]
                    : outer.CoverAmount[i] <= 0f ? inner.CoverColor[m]
                    : Vector3.Lerp(inner.CoverColor[m], outer.CoverColor[i], own);
                outer.CoverAmount[i] = Maths.Lerp(amount, outer.CoverAmount[i], own);
            }
    }

    static int Nearest(WorldData map, float metres) =>
        Math.Clamp((int)MathF.Round(metres / map.SampleSpacing), 0, map.Samples - 1);

    static bool Drawn(FoliageInstance f, float size, float reach)
    {
        float past = Past(f.X, f.Z, size), draw = Seeds.Unit(Seeds.Hash((int)(f.X * 8f), (int)(f.Z * 8f), 0x5bd1e995u));
        return past > 0f && draw > Maths.SmoothStep(reach * 0.5f, reach, past);
    }

    /// <summary>Metres past the map's nearest edge; 0 or less on the map.</summary>
    static float Past(float x, float z, float size) =>
        MathF.Max(MathF.Max(-x, x - size), MathF.Max(-z, z - size));
}
