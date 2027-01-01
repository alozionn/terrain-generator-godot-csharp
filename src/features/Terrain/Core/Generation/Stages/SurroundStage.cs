using System.Numerics;

namespace Terrain;

/// <summary>
/// The land beyond the map: an apron as fine as the map, planted and painted with it, so no line shows where the map ends; and
/// past that a coarse ring. It starts on the map's edge (a river running off the map runs on) and turns into hills.
/// </summary>
public static class SurroundStage
{
    /// <summary>Metres the ring's samples under finer land lie below it, so the two never fight for a pixel.</summary>
    const float Tuck = 2f;

    /// <summary>Metres the sea past the map deepens to.</summary>
    const float SeaBed = -25f;

    /// <summary>Metres above and below the water that a coast is flattened over.</summary>
    const float Beach = 3f;

    /// <summary>Metres the apron reaches, at most.</summary>
    const float ApronReach = 60f;

    /// <summary>Most metres the apron carries the map's own rise or fall on past its edge.</summary>
    const float Carry = 8f;

    /// <summary>What the heights out there are made of.</summary>
    sealed record Hills(WorldData Map, SurroundDefinition Def, Noise Noise, float Spacing);

    /// <summary>Gives the map its apron and its ring, if its layout has land beyond it.</summary>
    public static void Run(WorldData map, SurroundDefinition? def, PaletteDefinition palette, uint seed)
    {
        if (def is not { Reach: > 0 }) return;
        var (across, steps) = Steps(map, def);
        float spacing = map.Size / across;
        int margin = Math.Max(Math.Max(2, steps + 1), (int)MathF.Ceiling(def.Reach / spacing));
        var hills = new Hills(map, def, new Noise(Seeds.Derive(seed, "surround")), spacing);
        map.Apron = steps == 0 ? null : Apron(hills, (int)MathF.Round(steps * spacing / map.SampleSpacing));
        if (map.Apron != null) BandStage.Run(map.Apron, palette);

        var fine = map.Apron ?? map;
        var ring = new WorldData(across + 2 * margin + 1, spacing, 1)
        {
            Origin = -margin * spacing, Hole = (margin - steps, margin + across + steps),
        };
        Array.Fill(ring.Wall, 1f);
        for (int z = 0; z < ring.Samples; z++)
            for (int x = 0; x < ring.Samples; x++)
            {
                float px = ring.Origin + x * spacing, pz = ring.Origin + z * spacing;
                int i = ring.Index(x, z);
                if (x > ring.Hole.From && x < ring.Hole.To && z > ring.Hole.From && z < ring.Hole.To)
                {
                    ring.Height[i] = fine.HeightAt(px, pz) - Tuck;
                    continue;
                }
                float off = Off(map, px, pz);
                (ring.Height[i], ring.LandMask[i]) = Ground(hills, px, pz);
                float crowns = def.Canopy * (0.75f + 0.5f * Seeds.Unit(Seeds.Hash(x, z, seed)))
                    * Maths.SmoothStep(def.FoliageReach * 0.5f, def.FoliageReach, map.Past(px, pz));
                ring.Height[i] += crowns * ring.LandMask[i] * Shallow(ring.Height[i], off);
                ring.Height[i] -= Dip(fine, px, pz, spacing) * (1f - Maths.SmoothStep(0f, 4f * spacing, Off(fine, px, pz)));
            }
        BandStage.Run(ring, palette);
        map.Surround = ring;
    }

    /// <summary>The ring's steps across the map, and those the apron is wide: 0 past a painted land, which ends with its picture.</summary>
    static (int Across, int Apron) Steps(WorldData map, SurroundDefinition def)
    {
        // WHY: whole steps across the map, so a row of samples lies exactly on each of its edges; the nearest to the spacing
        // asked for that also lets an apron end on both grids
        int asked = Math.Max(2, (int)MathF.Round(map.Size / MathF.Max(1f, def.Spacing)));
        if (map.Land != null) return (asked, 0);
        for (int more = 0; more <= asked / 2; more++)
            foreach (int across in new[] { asked + more, asked - more })
                if (ApronSteps(map, def, map.Size / across) is > 0 and var steps) return (across, steps);
        return (asked, 0);
    }

    static int ApronSteps(WorldData map, SurroundDefinition def, float spacing)
    {
        // WHY: the ring's plants thin out from half their reach on, where its ground starts to rise to their crowns
        float reach = MathF.Min(ApronReach, MathF.Min(def.Reach, def.FoliageReach * 0.5f));
        for (int steps = (int)(reach / spacing); steps * spacing > reach * 0.5f; steps--)
        {
            float cells = steps * spacing / map.CellSize;
            if (MathF.Abs(cells - MathF.Round(cells)) < 1e-3f) return steps;
        }
        return 0;
    }

    static WorldData Apron(Hills hills, int margin)
    {
        var map = hills.Map;
        var apron = new WorldData(map.Samples + 2 * margin, map.SampleSpacing, map.SamplesPerCell)
        {
            Origin = -margin * map.SampleSpacing, Plan = map.Plan, Rivers = map.Rivers, ZoneIds = map.ZoneIds,
            BiomeIds = map.BiomeIds,
            RegionBiome = map.RegionBiome, RegionBlend = map.RegionBlend, RegionClimate = map.RegionClimate,
            RegionCentres = map.RegionCentres,
        };
        int last = map.Samples - 1;
        for (int z = 0; z < apron.Samples; z++)
            for (int x = 0; x < apron.Samples; x++)
            {
                int i = apron.Index(x, z), mx = x - margin, mz = z - margin;
                float px = apron.Origin + x * apron.SampleSpacing, pz = apron.Origin + z * apron.SampleSpacing, off = Off(map, px, pz);
                // WHY: mirrored at the edge its climate and woods run on without a streak; a road goes straight on instead
                int m = map.Index(Mirror(mx, last), Mirror(mz, last));
                int edge = map.Index(Math.Clamp(mx, 0, last), Math.Clamp(mz, 0, last));
                (apron.Height[i], apron.LandMask[i]) = off > 0f ? Ground(hills, px, pz) : (map.Height[m], map.LandMask[m]);
                (apron.Temperature[i], apron.Moisture[i], apron.Region[i]) = (map.Temperature[m], map.Moisture[m], map.Region[m]);
                apron.Ridge[i] = map.Ridge[m] * (1f - Maths.SmoothStep(0f, 20f, off));
                (apron.Wall[i], apron.Path[i], apron.RoadEdge[i]) = (map.Wall[m], map.Path[edge], map.RoadEdge[edge]);
            }
        Array.Fill(apron.CellZone, (short)-1);
        int before = margin / map.SamplesPerCell;
        for (int z = 0; z < map.Cells; z++)
            Array.Copy(map.CellZone, z * map.Cells, apron.CellZone, (z + before) * apron.Cells + before, map.Cells);
        return apron;
    }

    static int Mirror(int sample, int last) => Math.Clamp(sample < 0 ? -sample : sample > last ? 2 * last - sample : sample, 0, last);

    /// <summary>Height, and how much of it is land, at a position beyond the map.</summary>
    static (float Height, float Land) Ground(Hills hills, float px, float pz)
    {
        var (map, def, noise, spacing) = hills;
        float off = Off(map, px, pz);
        // WHY: farther out it takes a longer stretch of the edge, or every bump of it would run on as a furrow
        float edge = 0f;
        for (int tap = -2; tap <= 2; tap++) edge += map.HeightAt(px + tap * off * 0.3f, pz + tap * off * 0.3f) / 5f;
        // WHY: turned about the edge, the map's own ground goes on: a slope keeps its slope and a coast its direction
        float cx = Math.Clamp(px, 0f, map.Size), cz = Math.Clamp(pz, 0f, map.Size);
        float on = map.HeightAt(cx, cz) - map.HeightAt(2f * cx - px, 2f * cz - pz);
        edge += Math.Clamp(on, -Carry, Carry) * (1f - Maths.SmoothStep(0f, ApronReach - spacing, off));
        // WHY: past the map a coast wanders on instead of running out square to its edge
        float sway = off * 1.2f * noise.Fbm(px * 0.012f + 57f, pz * 0.012f, 3);
        float land = map.Sample(map.LandMask, px + sway, pz + sway);
        // WHY: valleys between the hills, but never down to the water
        float hill = def.Hills * Math.Clamp(0.45f + 0.75f * noise.Fbm(px * def.Frequency, pz * def.Frequency, 4), 0.08f, 1f);
        // WHY: where the map's edge is sea, the sea goes on
        float high = Maths.Lerp(edge, Maths.Lerp(SeaBed, hill, land), Maths.SmoothStep(0f, MathF.Max(1f, def.Blend), off));
        return (high * Shallow(high, off), land);
    }

    /// <summary>Ground close to the water flattens into a beach, away from the edge it has to match.</summary>
    static float Shallow(float height, float off) =>
        Maths.Lerp(1f, MathF.Min(1f, MathF.Abs(height) / Beach), Maths.SmoothStep(0f, 80f, off));

    /// <summary>Metres from a position beyond a world to the nearest point of it; 0 on it.</summary>
    static float Off(WorldData w, float px, float pz)
    {
        float end = w.Origin + w.Size;
        float dx = MathF.Max(MathF.Max(w.Origin - px, px - end), 0f), dz = MathF.Max(MathF.Max(w.Origin - pz, pz - end), 0f);
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>How much a straight line to the next coarse sample would stand above the finer land's edge.</summary>
    static float Dip(WorldData fine, float px, float pz, float spacing)
    {
        float end = fine.Origin + fine.Size, cx = Math.Clamp(px, fine.Origin, end), cz = Math.Clamp(pz, fine.Origin, end);
        float here = fine.HeightAt(cx, cz), over = 0f;
        var (ax, az) = px <= fine.Origin || px >= end ? (0f, 1f) : (1f, 0f);
        foreach (float way in new[] { -spacing, spacing })
        {
            float next = fine.HeightAt(cx + ax * way, cz + az * way);
            for (float t = 0f; t <= spacing; t += fine.SampleSpacing * 0.5f)
            {
                float part = t / spacing * way;
                over = MathF.Max(over, Maths.Lerp(here, next, t / spacing) - fine.HeightAt(cx + ax * part, cz + az * part));
            }
        }
        return over;
    }

    /// <summary>The map's ground with the nearest of the land beyond it: what an ocean needs to look the same past the edge.</summary>
    public static WorldData Floor(WorldData map)
    {
        if (map.Surround is not { } ring) return map;
        var fine = map.Apron ?? map;
        float spacing = MathF.Max(1f, map.SampleSpacing);
        int margin = (int)(MathF.Min(160f, -ring.Origin) / spacing);
        var floor = new WorldData((int)(map.Size / spacing) + 2 * margin + 1, spacing, 1) { Origin = -margin * spacing };
        for (int z = 0; z < floor.Samples; z++)
            for (int x = 0; x < floor.Samples; x++)
            {
                float px = floor.Origin + x * spacing, pz = floor.Origin + z * spacing;
                floor.Height[floor.Index(x, z)] = (fine.Past(px, pz) <= 0f ? fine : ring).HeightAt(px, pz);
            }
        return floor;
    }

    /// <summary>Across the apron the map's own plants give way to those that grow farther out; the map keeps its own.</summary>
    public static void Blend(WorldData map, FoliageResult grown, FoliageResult wild)
    {
        if (map.Apron is not { } apron) return;
        float reach = -apron.Origin;
        float Turned(FoliageInstance f) => Maths.SmoothStep(reach * 0.1f, reach, map.Past(f.X, f.Z));
        foreach (string mesh in grown.ByMesh.Keys.Union(wild.ByMesh.Keys).ToList())
            grown.ByMesh[mesh] = [.. grown.ByMesh.GetValueOrDefault(mesh, []).Where(f => Draw(f) >= Turned(f)),
                .. wild.ByMesh.GetValueOrDefault(mesh, []).Where(f => Draw(f) < Turned(f))];
    }

    /// <summary>
    /// Plants the ring within reach of the map, in the map's own metres; what they paint on the ground stays on all of it.
    /// </summary>
    public static FoliageResult Plant(WorldData map, SurroundDefinition def, IReadOnlyList<FoliageSetDefinition> sets, uint seed)
    {
        var (ring, fine) = (map.Surround ?? throw new ArgumentException("no land beyond this map"), map.Apron ?? map);
        var all = FoliageStage.Run(ring, sets, Seeds.Derive(seed, "surround"));
        // WHY: under the trees next to the map its ground must match the map's, which no crown colour covers
        for (int z = 0; z < ring.Samples; z++)
            for (int x = 0; x < ring.Samples; x++)
                all.CoverAmount[ring.Index(x, z)] *= Maths.SmoothStep(def.FoliageReach * 0.4f, def.FoliageReach,
                    map.Past(ring.Origin + x * ring.SampleSpacing, ring.Origin + z * ring.SampleSpacing));
        foreach (var (mesh, list) in all.ByMesh)
            all.ByMesh[mesh] = [.. list.Where(f => fine.Past(f.X, f.Z) > 0f
                && Draw(f) > Maths.SmoothStep(def.FoliageReach * 0.5f, def.FoliageReach, map.Past(f.X, f.Z)))];
        return all;
    }

    /// <summary>
    /// Carries the paint of the finer land's edge on past it and lets it fade; that edge in turn takes the ring's coarser paint.
    /// </summary>
    /// <param name="cover">What the plants of the ring and of the finer land paint on their ground.</param>
    public static void Match(WorldData ring, GroundMaps paint, WorldData fine, GroundMaps finePaint,
        (FoliageResult Ring, FoliageResult Fine) cover)
    {
        const float fade = 45f;
        var (outer, inner) = cover;
        for (int z = 0; z < ring.Samples; z++)
            for (int x = 0; x < ring.Samples; x++)
            {
                float px = ring.Origin + x * ring.SampleSpacing, pz = ring.Origin + z * ring.SampleSpacing;
                float own = Maths.SmoothStep(0f, fade, fine.Past(px, pz));
                if (own >= 1f) continue;
                int i = ring.Index(x, z), m = fine.Index(fine.Nearest(px), fine.Nearest(pz));
                paint.Tint[i] = Vector3.Lerp(finePaint.Tint[m], paint.Tint[i], own);
                for (int s = 0; s < GroundMaps.Slots; s++)
                    paint.Weights[i * GroundMaps.Slots + s] = Maths.Lerp(finePaint.Weights[m * GroundMaps.Slots + s],
                        paint.Weights[i * GroundMaps.Slots + s], own);
                float amount = inner.CoverAmount[m];
                outer.CoverColor[i] = amount <= 0f ? outer.CoverColor[i]
                    : outer.CoverAmount[i] <= 0f ? inner.CoverColor[m]
                    : Vector3.Lerp(inner.CoverColor[m], outer.CoverColor[i], own);
                outer.CoverAmount[i] = Maths.Lerp(amount, outer.CoverAmount[i], own);
            }
        Ease(ring, paint, fine, finePaint);
    }

    // WHY: between the ring's samples a beach's edge runs straight, metres off where the finer land has it: a step in the sand
    static void Ease(WorldData ring, GroundMaps paint, WorldData fine, GroundMaps finePaint)
    {
        const float over = 12f;
        for (int z = 0; z < fine.Samples; z++)
            for (int x = 0; x < fine.Samples; x++)
            {
                float px = fine.Origin + x * fine.SampleSpacing, pz = fine.Origin + z * fine.SampleSpacing;
                float t = Maths.SmoothStep(-over, 0f, fine.Past(px, pz));
                if (t <= 0f) continue;
                float rx = (px - ring.Origin) / ring.SampleSpacing, rz = (pz - ring.Origin) / ring.SampleSpacing;
                int i = fine.Index(x, z), a = ring.Index((int)rx, (int)rz), c = a + ring.Samples;
                float tx = rx - (int)rx, tz = rz - (int)rz;
                var north = Vector3.Lerp(paint.Tint[a], paint.Tint[a + 1], tx);
                var south = Vector3.Lerp(paint.Tint[c], paint.Tint[c + 1], tx);
                finePaint.Tint[i] = Vector3.Lerp(finePaint.Tint[i], Vector3.Lerp(north, south, tz), t);
                for (int s = 0; s < GroundMaps.Slots; s++)
                    finePaint.Weights[i * GroundMaps.Slots + s] = Maths.Lerp(finePaint.Weights[i * GroundMaps.Slots + s],
                        Maths.Bilinear(paint.Weight(a, s), paint.Weight(a + 1, s), paint.Weight(c, s), paint.Weight(c + 1, s), tx, tz), t);
            }
    }

    /// <summary>A plant's lot, 0..1, the same each time.</summary>
    static float Draw(FoliageInstance f) => Seeds.Unit(Seeds.Hash((int)(f.X * 8f), (int)(f.Z * 8f), 0x5bd1e995u));
}
