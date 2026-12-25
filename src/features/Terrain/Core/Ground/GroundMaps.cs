using System.Numerics;

namespace Terrain;

/// <summary>
/// Per-sample ground painting: how much of each texture shows, and a tint. The height bands blend into each other;
/// biome patches, the cliff texture on steep ground, scree down erosion creases and roads then each lay their texture
/// over what is there by an amount, so a texture fades in and out with what drives it instead of switching from one
/// sample to the next. The renderer decides how to blend; this only says what goes where.
/// </summary>
public sealed class GroundMaps
{
    /// <summary>
    /// Textures a sample can hold, by texture id: the ground shader blends this many. Ids past it are left out.
    /// </summary>
    public const int Slots = 8;
    /// <summary>
    /// A texture showing less than this is dropped from a sample: the height blend would never show it.
    /// </summary>
    const float MinWeight = 0.02f;
    /// <summary>
    /// Samples the slope and erosion fields are smoothed over (box radius) before they lay textures. They are
    /// derivatives of the height, so they wobble from one sample to the next; unsmoothed, one sample a little less
    /// steep
    /// than its neighbours shows the band under the cliff as a hard-edged polygon (the triangles round it).
    /// </summary>
    const int Smoothing = 1;
    /// <summary>
    /// The fewest samples an area showing one texture may cover; smaller ones take the paint round them.
    /// </summary>
    const int MinArea = 12;
    /// <summary>Metres round a sample that count as its surroundings when asking whether it sits in a cliff.</summary>
    const float CliffReach = 3f;
    /// <summary>
    /// Samples across a road's edge over which its paint fades. The paint is interpolated across each triangle, so a
    /// fade narrower than a sample turns every sample into road or not and the crisp height blend draws the edge as a
    /// zigzag along the triangles; over a few samples each triangle holds the true distance and the edge follows the
    /// road.
    /// </summary>
    const float RoadRamp = 2.5f;

    /// <summary>How much of each texture shows: <see cref="Slots"/> per sample, by texture id, summing to 1.</summary>
    public required float[] Weights { get; init; }
    /// <summary>Linear-ish multiplier, 1 = untouched texture.</summary>
    public required Vector3[] Tint { get; init; }

    public float Weight(int sample, int texture) => Weights[sample * Slots + texture];

    /// <summary>The texture showing most at a sample.</summary>
    public int Shows(int sample) => TopTwo(sample).first;

    /// <summary>
    /// The two textures showing most at a sample and the second's share of the pair (0 with only one texture): for
    /// renderers that blend two per sample, like Terrain3D's control map.
    /// </summary>
    public (int first, int second, float blend) TopTwo(int sample)
    {
        var w = Weights.AsSpan(sample * Slots, Slots);
        int a = 0, b = -1;
        for (int k = 1; k < Slots; k++)
        {
            if (w[k] > w[a]) (a, b) = (k, a);
            else if (b < 0 || w[k] > w[b]) b = k;
        }
        return w[b] > 0 ? (a, b, w[b] / (w[a] + w[b])) : (a, a, 0f);
    }

    /// <param name="textureIds">Texture id → GPU index, from the texture set's order.</param>
    /// <param name="sets">The level's foliage sets: regional ones tint the ground of their regions and lay patches
    /// (dirt, litter). Tint and patch strength blend across region borders over the regions' blend width.</param>
    public static GroundMaps Build(WorldData w, PaletteDefinition palette, IReadOnlyDictionary<string, int> textureIds,
        uint seed,
        IReadOnlyList<FoliageSetDefinition>? sets = null)
    {
        var bands = palette.Bands.OrderBy(b => b.From).ToArray();
        int n = w.Height.Length;
        var maps = new GroundMaps { Weights = new float[n * Slots], Tint = new Vector3[n] };
        if (bands.Length == 0) return maps;

        int Known(string tex) => textureIds.TryGetValue(tex ?? "", out int id) && id is >= 0 and < Slots ? id : -1;
        // WHY: a band or cliff naming a texture the set lacks paints texture 0
        int Id(string tex) => Math.Max(0, Known(tex));
        var biome = BiomeFields(w, sets, Known, bands);
        var patchNoise = new Noise(Seeds.Derive(seed, "patches"));
        var bandTex = bands.Select(b => Id(b.Tex)).ToArray();
        var bandTint = bands.Select(b => LevelJson.ParseColor(b.Tint)).ToArray();
        int cliffTex = Id(palette.Cliff.Tex);
        bool hasCliff = !string.IsNullOrEmpty(palette.Cliff.Tex);
        var cliffTint = LevelJson.ParseColor(palette.Cliff.Tint);
        float blend = MathF.Max(1e-3f, palette.Blend);
        var macro = new Noise(Seeds.Derive(seed, "macro"));
        var lawnNoise = new Noise(Seeds.Derive(seed, "lawn"));
        var lawn = palette.Grass is { PatchTint.Length: > 0 } g ? g : null;
        var lawnTint = LevelJson.ParseColor(lawn?.PatchTint ?? "");
        int[] lawnTex = [.. (lawn?.Textures ?? []).Select(Known).Where(k => k >= 0)];
        var ero = palette.Erosion ?? new ErosionPaintDefinition();
        int creaseTex = Known(ero.Crease);
        var road = palette.Path ?? new PathPaintDefinition();
        int roadTex = Known(road.Tex);
        var roadTint = LevelJson.ParseColor(road.Tint);
        var roadNoise = new Noise(Seeds.Derive(seed, "road-edge"));
        int vergeTex = Known(road.Verge);
        var vergeNoise = new Noise(Seeds.Derive(seed, "road-verge"));
        Vector3? vergeTint = string.IsNullOrEmpty(road.VergeTint) ? null : LevelJson.ParseColor(road.VergeTint);
        int borderTex = Known(road.Border);
        var edgeBand = bands.Select(b => road.EdgeBands.Count == 0 || road.EdgeBands.Contains(b.Name)).ToArray();
        var borderNoise = new Noise(Seeds.Derive(seed, "road-border"));
        // WHY: the border keeps the narrowest fade, so its stones still show where the road fades out wider
        float borderRamp = RoadRamp * w.SampleSpacing, roadRamp = MathF.Max(borderRamp, road.Fade);
        // WHY: farthest past a road's edge any of its paint reaches
        float roadReach = roadRamp * 0.5f + MathF.Abs(road.Ragged)
            + (vergeTex >= 0 ? 2f * MathF.Max(0f, road.VergeWidth) : 0f);
        var (steep, around, crest, crease) = Steepness(w, palette.Cliff);

        Span<float> paint = stackalloc float[Slots];
        for (int z = 0; z < w.Samples; z++)
            for (int x = 0; x < w.Samples; x++)
            {
                int i = w.Index(x, z);
                float h = w.Height[i];
                int b = w.Band[i];

                // WHY: blend toward whichever neighbouring band is within reach
                int lower = b, upper = b;
                float t = 0;
                if (b + 1 < bands.Length && h > bands[b + 1].From - blend)
                {
                    upper = b + 1;
                    t = Maths.SmoothStep(bands[upper].From - blend, bands[upper].From + blend, h);
                }
                else if (b > 0 && h < bands[b].From + blend)
                {
                    lower = b - 1;
                    t = Maths.SmoothStep(bands[b].From - blend, bands[b].From + blend, h);
                }
                paint.Clear();
                paint[bandTex[lower]] += 1f - t;
                paint[bandTex[upper]] += t;
                var tint = Vector3.Lerp(bandTint[lower], bandTint[upper], t);
                // WHY: erosion: bare rock on gully crests, softer ground down the creases
                float c = hasCliff ? Math.Clamp(steep[i] + ero.CrestRock * crest[i] - ero.CreaseSoften * crease[i], 0f,
                    1f) : 0f;

                if (biome != null)
                {
                    int bi = w.BiomeAt(x, z);
                    var mask = bi >= 0 ? biome.Bands[bi] : null;
                    float applies = mask == null ? 0f : (mask[lower] ? 1f - t : 0f) + (mask[upper] ? t : 0f);
                    applies *= 1f - c;
                    tint *= Vector3.Lerp(Vector3.One, biome.Tint[i], applies);
                    if (bi >= 0 && biome.PatchTex[bi] >= 0)
                    {
                        float px = x * w.SampleSpacing, pz = z * w.SampleSpacing, f = biome.Frequency[i];
                        float p = biome.Amount[i] * applies
                                * Maths.SmoothStep(biome.Threshold[i], biome.Threshold[i] + 0.25f,
                                    patchNoise.Fbm(px * f, pz * f, 3));
                        if (w.IsPlayable(Math.Min(w.Cells - 1, x / w.SamplesPerCell),
                            Math.Min(w.Cells - 1, z / w.SamplesPerCell))) p *= biome.Playable[i];
                        Lay(paint, biome.PatchTex[bi], p);
                        // WHY: patch textures carry their own colour; the band tint (green for grass) would muddy them
                        tint = Vector3.Lerp(tint, Vector3.One, p);
                    }
                }

                if (hasCliff)
                {
                    Lay(paint, cliffTex, c);
                    tint = Vector3.Lerp(tint, cliffTint, c);
                }
                if (creaseTex >= 0)
                {
                    // WHY: scree and soil collect in the creases, and fill the gullies cut into cliffs, whose gentler
                    // floors would otherwise show the band under them (grass running down the cliff)
                    float gully = ero.Gullies * Maths.SmoothStep(0.02f, 0.2f, crease[i])
                        * Maths.SmoothStep(0.25f, 0.6f, around[i]);
                    float amount = ero.CreaseAmount * MathF.Max(Maths.SmoothStep(0.1f, 0.7f, crease[i]), gully);
                    Lay(paint, creaseTex, amount);
                    tint = Vector3.Lerp(tint, Vector3.One, amount);
                }
                if (roadTex >= 0 && w.RoadEdge[i] < roadReach)
                {
                    // WHY: layout graph roads, laid last so nothing breaks them up: the road texture down the middle,
                    // fading straight across its edge (which noise moves in and out) so the edge follows the road
                    float px = x * w.SampleSpacing, pz = z * w.SampleSpacing;
                    float edge = w.RoadEdge[i] + road.Ragged * roadNoise.Fbm(px * 0.2f, pz * 0.2f, 2);
                    float onBoard = w.IsPlayable(Math.Min(w.Cells - 1, x / w.SamplesPerCell),
                        Math.Min(w.Cells - 1, z / w.SamplesPerCell)) ? road.Playable : 1f;
                    // WHY: how much the border and verge belong here, by the bands under them
                    float sides = (edgeBand[lower] ? 1f - t : 0f) + (edgeBand[upper] ? t : 0f);
                    if (vergeTex >= 0 && sides > 0f)
                    {
                        // WHY: worn ground along its sides, under the road's edge and out past it, wider in some places
                        // than others, so the road wears into the ground beside it
                        float width = road.VergeWidth
                            * Math.Clamp(1f + 1.5f * vergeNoise.Fbm(px * 0.08f, pz * 0.08f, 2), 0f, 2f);
                        float vAcross = Math.Clamp(0.5f - (edge - width) / roadRamp, 0f, 1f);
                        float v = road.VergeAmount * onBoard * vAcross * sides;
                        Lay(paint, vergeTex, v);
                        if (vergeTint is { } vt) tint =
                            Vector3.Lerp(tint, vt, v * Maths.SmoothStep(0.25f, 0.75f, vAcross));
                    }
                    float across = Math.Clamp(0.5f - edge / roadRamp, 0f, 1f);
                    float r = road.Amount * across * onBoard, inner = across;
                    if (borderTex >= 0 && sides > 0f)
                    {
                        // WHY: a band along each side, inside the edge. Its outer side is the road's edge, which
                        // wanders, so the band is wide in some places and nearly gone in others; its inner side keeps
                        // to the road's true distance, so the road texture down the middle doesn't narrow with the edge
                        float bw = road.BorderWidth
                            * (1f + 0.2f * Math.Clamp(2f * borderNoise.Fbm(px * 0.15f, pz * 0.15f, 2), -1f, 1f));
                        Lay(paint, borderTex,
                            road.Amount * Math.Clamp(0.5f - edge / borderRamp, 0f, 1f) * onBoard * sides);
                        // WHY: where there is no border the road texture reaches the edge
                        inner = Maths.Lerp(across, Math.Clamp(0.5f - (w.RoadEdge[i] + bw) / borderRamp, 0f, 1f), sides);
                    }
                    Lay(paint, roadTex, road.Amount * inner * onBoard);
                    // WHY: one tint per sample, so it changes over a narrower band than the paint: a wide one would
                    // tint the road green and the grass road-coloured for metres either side of the edge. With a verge
                    // it keeps to where the road shows fully, so the verge between the edge stones isn't tinted like
                    // the road (a glow along the edge); the edge stones take the verge's tint instead, like moss
                    var (from, to) = vergeTex >= 0 ? (0.6f, 0.95f) : (0.25f, 0.75f);
                    tint = Vector3.Lerp(tint, roadTint, r * Maths.SmoothStep(from, to, across));
                }
                tint *= 1f + ero.Shade * w.Ridge[i];

                float m = 1f + palette.Macro.Amount
                    * macro.Fbm(x * w.SampleSpacing * palette.Macro.Frequency,
                    z * w.SampleSpacing * palette.Macro.Frequency, 3);
                Settle(paint);
                paint.CopyTo(maps.Weights.AsSpan(i * Slots, Slots));
                if (lawn != null)
                {
                    float grassy = 0f, at = 1f / MathF.Max(1f, lawn.PatchSize);
                    foreach (int k in lawnTex) grassy += paint[k];
                    float patch = Maths.SmoothStep(-0.1f, 0.35f, lawnNoise.Fbm(x * w.SampleSpacing * at, z * w.SampleSpacing * at, 2));
                    tint *= Vector3.Lerp(Vector3.One, lawnTint, patch * Math.Clamp(grassy, 0f, 1f));
                }
                maps.Tint[i] = tint * m;
            }
        // WHY: mending a speck can leave a neighbour on its own, so a few rounds
        for (int round = 0; round < 4 && Despeckle(w, maps) > 0; round++) { }
        MendIslands(w, maps);
        return maps;
    }

    /// <summary>Lays a texture over the paint by an amount: everything under it shows that much less.</summary>
    static void Lay(Span<float> paint, int texture, float amount)
    {
        if (texture < 0 || amount <= 0) return;
        amount = MathF.Min(amount, 1f);
        for (int k = 0; k < paint.Length; k++) paint[k] *= 1f - amount;
        paint[texture] += amount;
    }

    /// <summary>Drops the textures too faint to show and scales the rest back to a sum of 1.</summary>
    static void Settle(Span<float> paint)
    {
        float sum = 0;
        for (int k = 0; k < paint.Length; k++)
        {
            if (paint[k] < MinWeight) paint[k] = 0;
            sum += paint[k];
        }
        if (sum > 0)
            for (int k = 0; k < paint.Length; k++) paint[k] /= sum;
    }

    /// <summary>
    /// How much of the cliff the slope asks for, and the erosion ridge map split into crests and creases, each
    /// smoothed over <see cref="Smoothing"/> samples; and how much of the slope round a sample, over
    /// <see cref="CliffReach"/>, is cliff.
    /// </summary>
    static (float[] steep, float[] around, float[] crest, float[] crease) Steepness(WorldData w, CliffDefinition cliff)
    {
        int n = w.Height.Length;
        var steep = new float[n];
        var crest = new float[n];
        var crease = new float[n];
        float cosStart = MathF.Cos(cliff.SlopeStart * MathF.PI / 180f),
            cosFull = MathF.Cos(cliff.SlopeFull * MathF.PI / 180f);
        for (int z = 0; z < w.Samples; z++)
            for (int x = 0; x < w.Samples; x++)
            {
                int i = w.Index(x, z);
                steep[i] = Maths.SmoothStep(cosStart, cosFull, w.NormalY(x, z));
                crest[i] = MathF.Max(0f, w.Ridge[i]);
                crease[i] = MathF.Max(0f, -w.Ridge[i]);
            }
        var around = (float[])steep.Clone();
        Maths.BoxBlur(w.Samples, Math.Max(1, (int)MathF.Round(CliffReach / w.SampleSpacing)), around);
        foreach (var field in new[] { steep, crest, crease }) Maths.BoxBlur(w.Samples, Smoothing, field);
        return (steep, around, crest, crease);
    }

    /// <summary>
    /// The renderer blends the paint per vertex over square quads cut into triangles, about six round each vertex, so
    /// a sample showing another texture than its neighbours paints a hexagon, sharp-edged with a crisp blend. Samples
    /// sharing the texture they show with at most one of their eight neighbours (specks, and thin arms of larger
    /// areas) take the paint of the neighbour whose texture most of them show.
    /// </summary>
    /// <returns>How many samples were mended.</returns>
    static int Despeckle(WorldData w, GroundMaps maps)
    {
        int n = w.Samples, mended = 0;
        var shows = new int[maps.Tint.Length];
        for (int i = 0; i < shows.Length; i++) shows[i] = maps.Shows(i);
        Span<int> votes = stackalloc int[Slots];
        for (int z = 1; z < n - 1; z++)
            for (int x = 1; x < n - 1; x++)
            {
                int i = w.Index(x, z), same = 0;
                votes.Clear();
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int s = shows[w.Index(x + dx, z + dz)];
                        if (s == shows[i]) same++;
                        votes[s]++;
                    }
                if (same > 1) continue;
                int most = 0;
                for (int k = 1; k < Slots; k++) if (votes[k] > votes[most]) most = k;
                foreach (int j in new[] { i - 1, i + 1, i - n, i + n, i - n - 1, i - n + 1, i + n - 1, i + n + 1 })
                {
                    if (shows[j] != most) continue;
                    maps.Weights.AsSpan(j * Slots, Slots).CopyTo(maps.Weights.AsSpan(i * Slots, Slots));
                    maps.Tint[i] = maps.Tint[j];
                    mended++;
                    break;
                }
            }
        return mended;
    }

    /// <summary>
    /// A few samples showing another texture than everything round them paint a small hard-edged polygon the same way.
    /// An area showing one texture over fewer than <see cref="MinArea"/> samples (8-connected) takes the paint of the
    /// texture it borders most, from its rim inward.
    /// </summary>
    /// <returns>How many samples were mended.</returns>
    static int MendIslands(WorldData w, GroundMaps maps)
    {
        int n = w.Samples, total = maps.Tint.Length, mended = 0;
        var shows = new int[total];
        for (int i = 0; i < total; i++) shows[i] = maps.Shows(i);
        var area = new int[total];
        Array.Fill(area, -1);
        // WHY: 0 untouched, 1 queued, 2 mended
        var state = new byte[total];
        var members = new List<int>();
        var open = new Stack<int>();
        var rim = new Queue<int>();
        Span<int> votes = stackalloc int[Slots];
        Span<int> around = stackalloc int[8];

        int Around(int i, Span<int> into)
        {
            int x = i % n, z = i / n, count = 0;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    if ((dx != 0 || dz != 0) && x + dx >= 0 && x + dx < n && z + dz >= 0 && z + dz < n)
                        into[count++] = (z + dz) * n + x + dx;
            return count;
        }

        for (int start = 0; start < total; start++)
        {
            if (area[start] >= 0) continue;
            members.Clear();
            open.Push(start);
            area[start] = start;
            while (open.Count > 0)
            {
                int i = open.Pop();
                members.Add(i);
                for (int k = Around(i, around) - 1; k >= 0; k--)
                {
                    int j = around[k];
                    if (area[j] >= 0 || shows[j] != shows[start]) continue;
                    area[j] = start;
                    open.Push(j);
                }
            }
            if (members.Count >= MinArea) continue;

            votes.Clear();
            foreach (int i in members)
                for (int k = Around(i, around) - 1; k >= 0; k--)
                    if (area[around[k]] != start) votes[shows[around[k]]]++;
            int most = 0;
            for (int k = 1; k < Slots; k++) if (votes[k] > votes[most]) most = k;
            if (votes[most] == 0) continue;
            bool Source(int j) => shows[j] == most && (area[j] != start || state[j] == 2);

            foreach (int i in members)
                for (int k = Around(i, around) - 1; k >= 0; k--)
                    if (Source(around[k]) && state[i] == 0) { state[i] = 1; rim.Enqueue(i); }
            while (rim.Count > 0)
            {
                int i = rim.Dequeue();
                int count = Around(i, around);
                for (int k = 0; k < count; k++)
                {
                    int j = around[k];
                    if (!Source(j)) continue;
                    maps.Weights.AsSpan(j * Slots, Slots).CopyTo(maps.Weights.AsSpan(i * Slots, Slots));
                    maps.Tint[i] = maps.Tint[j];
                    break;
                }
                state[i] = 2;
                shows[i] = most;
                mended++;
                for (int k = 0; k < count; k++)
                {
                    int j = around[k];
                    if (area[j] == start && state[j] == 0) { state[j] = 1; rim.Enqueue(j); }
                }
            }
        }
        return mended;
    }

    sealed class Biomes
    {
        public required bool[]?[] Bands;
        /// <summary>Per biome, its patch texture (-1: none).</summary>
        public required int[] PatchTex;
        public required Vector3[] Tint;
        public required float[] Amount, Frequency, Threshold, Playable;
    }

    /// <summary>
    /// Per-biome band masks and patch textures, and per-sample ground settings blurred across region borders.
    /// </summary>
    static Biomes? BiomeFields(WorldData w, IReadOnlyList<FoliageSetDefinition>? sets, Func<string, int> textureId,
        BandDefinition[] bands)
    {
        if (sets == null || w.BiomeIds.Length == 0) return null;
        var defs = w.BiomeIds.Select(id => sets.FirstOrDefault(s => s.Id == id)?.Ground).ToArray();
        if (defs.All(d => d == null)) return null;

        int n = w.Height.Length;
        var f = new Biomes
        {
            Bands = defs.Select(d => d == null ? null
                : bands.Select(b => d.Bands.Count == 0 || d.Bands.Contains(b.Name)).ToArray()).ToArray(),
            PatchTex = defs.Select(d => d == null ? -1 : textureId(d.Patches)).ToArray(),
            Tint = new Vector3[n], Amount = new float[n], Frequency = new float[n], Threshold = new float[n],
                Playable = new float[n],
        };
        for (int i = 0; i < n; i++)
        {
            int r = w.Region[i];
            int b = r >= 0 && r < w.RegionBiome.Length ? w.RegionBiome[r] : -1;
            var d = b >= 0 ? defs[b] : null;
            f.Tint[i] = d == null ? Vector3.One : LevelJson.ParseColor(d.Tint);
            f.Amount[i] = d == null || f.PatchTex[b] < 0 ? 0f : d.PatchAmount;
            f.Frequency[i] = d?.PatchFrequency ?? 0.06f;
            f.Threshold[i] = d?.PatchThreshold ?? 1f;
            f.Playable[i] = d?.PlayablePatches ?? 1f;
        }
        int radius = Math.Max(1, (int)MathF.Round(w.RegionBlend / w.SampleSpacing));
        Maths.BoxBlur(w.Samples, radius, f.Tint);
        foreach (var field in new[] { f.Amount, f.Frequency, f.Threshold, f.Playable }) Maths.BoxBlur(w.Samples,
            radius, field);
        return f;
    }

    /// <summary>
    /// Terrain3D control-map pixel (uint32, MSB first): base id bits 31-27, overlay 26-22, blend 21-14.
    /// Autoshader, hole and navigation bits stay 0.
    /// </summary>
    public static uint EncodeTerrain3D(byte baseId, byte overlayId, float blend) =>
        (uint)(baseId & 0x1F) << 27 | (uint)(overlayId & 0x1F) << 22 | (uint)Math.Clamp((int)MathF.Round(blend * 255f),
            0, 255) << 14;
}
