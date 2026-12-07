using System.Numerics;

namespace Terrain.Tests;

public class GraphTests
{
    static T Load<T>(string path) where T : new() =>
        LevelJson.Deserialize<T>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", path)));

    /// <summary>A diagnostic line in the test's own output (shown with its result).</summary>
    static void Log(string line) => TestContext.Current?.OutputWriter.WriteLine(line);

    static (LevelDefinition level, LayoutDefinition layout, PaletteDefinition palette,
        List<FoliageSetDefinition> sets) CoastRoad(uint seed = 1)
    {
        var level = Load<LevelDefinition>("levels/coast_road.json");
        level.Seed = seed;
        return (level, Load<LayoutDefinition>($"layouts/{level.Layout}.json"),
            Load<PaletteDefinition>($"palettes/{level.Palette}.json"),
            level.Foliage.Select(id => Load<FoliageSetDefinition>($"foliage/sets/{id}.json")).ToList());
    }

    static GenerationResult Generate(uint seed)
    {
        var (level, layout, palette, sets) = CoastRoad(seed);
        return LevelGenerator.Generate(level, layout, palette, sets);
    }

    [Test]
    public async Task CoastRoadComesOutAsAuthoredOverManySeeds()
    {
        for (uint seed = 1; seed <= 12; seed++)
        {
            var result = Generate(seed);
            await Assert.That($"seed {seed}: " + string.Join("; ", result.Issues)).IsEqualTo($"seed {seed}: ");
            await Assert.That(result.World.Plan.MainRoute).IsEquivalentTo(["landing", "camp", "pass"]);
        }
    }

    [Test]
    public async Task SameSeedSamePlan()
    {
        var a = Generate(5).World;
        var b = Generate(5).World;
        await Assert.That(a.Height.SequenceEqual(b.Height)).IsTrue();
        await Assert.That(a.Plan.Places.Select(p =>
            p.Centre).SequenceEqual(b.Plan.Places.Select(p => p.Centre))).IsTrue();
    }

    [Test]
    public async Task SeedsTurnAndMoveThePlan()
    {
        var orientations = new HashSet<(int, bool)>();
        var entrances = new List<Vector2>();
        for (uint seed = 1; seed <= 12; seed++)
        {
            var plan = Generate(seed).World.Plan;
            orientations.Add((plan.Turns, plan.Mirrored));
            entrances.Add(plan.Place("landing").Centre);
        }
        await Assert.That(orientations.Count).IsGreaterThanOrEqualTo(4);
        await Assert.That(entrances.Distinct().Count()).IsEqualTo(12);
    }

    [Test]
    public async Task EntranceReachesExitOnFoot()
    {
        for (uint seed = 1; seed <= 6; seed++)
        {
            var w = Generate(seed).World;
            var plan = w.Plan;
            await Assert.That(GraphStage.Reachable(w, plan.Place("landing").Centre,
                plan.Place("pass").Centre)).IsTrue();
            // WHY: and the walls are real: a good share of the map is deep in one
            await Assert.That(w.Wall.Count(v => v >= 1f)).IsGreaterThan(w.Wall.Length / 4);
        }
    }

    [Test]
    public async Task LoopMakesTwoRoutesWithAWallBetween()
    {
        var (_, layout, _, _) = CoastRoad();
        var plan = Generate(3).World.Plan;
        var routes = plan.Paths.Where(p => p.From == "camp" && p.To == "pass").ToList();
        await Assert.That(routes.Count).IsEqualTo(2);
        await Assert.That(routes.All(r => r.Main)).IsTrue();
        // WHY: halfway along, the two routes are at least two corridors and a wall apart
        var mid = routes[0].Points[routes[0].Points.Count / 2];
        await Assert.That(GraphPlanner.DistanceToPolyline(mid, routes[1].Points)).IsGreaterThan(routes[0].Width
            + layout.Graph.Walls.Width * 0.5f);
    }

    [Test]
    public async Task PocketsBranchOffTheMainRoute()
    {
        var (_, layout, _, _) = CoastRoad();
        int total = 0;
        for (uint seed = 1; seed <= 8; seed++)
        {
            var plan = Generate(seed).World.Plan;
            var pockets = plan.Places.Where(p => p.Role == PlaceRole.Pocket).ToList();
            total += pockets.Count;
            await Assert.That(pockets.Count).IsLessThanOrEqualTo(layout.Graph.Pockets.Count[1]);
            foreach (var pocket in pockets)
            {
                var spur = plan.Paths.Single(p => p.Spur && p.To == pocket.Id);
                float fromMain = plan.Paths.Where(p => p.Main).Min(p =>
                    GraphPlanner.DistanceToPolyline(spur.Points[0], p.Points));
                await Assert.That(fromMain).IsLessThan(0.01f);
                await Assert.That(Vector2.Distance(spur.Points[^1], pocket.Centre)).IsLessThan(0.01f);
            }
        }
        // WHY: most seeds find room for at least the minimum
        await Assert.That(total).IsGreaterThanOrEqualTo(8 * layout.Graph.Pockets.Count[0] - 2);
    }

    [Test]
    public async Task BoardBecomesAZoneAndSetPiecesBecomePlacements()
    {
        var result = Generate(2);
        var w = result.World;
        var camp = w.Plan.Place("camp");
        int zone = result.Zones.ToList().FindIndex(z => z.Id == "camp");
        await Assert.That(zone).IsGreaterThanOrEqualTo(0);
        int cx = (int)(camp.Centre.X / w.CellSize), cz = (int)(camp.Centre.Y / w.CellSize);
        await Assert.That((int)w.CellZone[cz * w.Cells + cx]).IsEqualTo(zone);
        await Assert.That(result.Placements.Any(p => p.Id == "camp_shelter_a" && !p.Decor)).IsTrue();
        var stones = result.Placements.Where(p => p.Id.StartsWith("stones_", StringComparison.Ordinal)).ToList();
        await Assert.That(stones.All(p => p.Decor)).IsTrue();
        await Assert.That(stones.Count).IsEqualTo(6);
    }

    [Test]
    public async Task ShorePlaceSitsOnTheCoastFacingTheSea()
    {
        for (uint seed = 1; seed <= 6; seed++)
        {
            var w = Generate(seed).World;
            var landing = w.Plan.Place("landing");
            await Assert.That(w.HeightAt(landing.Centre.X, landing.Centre.Y)).IsGreaterThan(0f);
            var out10 = landing.Origin + landing.Forward * 10f;
            await Assert.That(w.HeightAt(out10.X, out10.Y)).IsLessThan(-1f);
            var in10 = landing.Origin - landing.Forward * 10f;
            await Assert.That(w.HeightAt(in10.X, in10.Y)).IsGreaterThan(0f);
        }
    }

    [Test]
    public async Task RoadsStayClearAndWallsGrowWood()
    {
        var (level, layout, palette, sets) = CoastRoad(4);
        var result = LevelGenerator.Generate(level, layout, palette, sets);
        var w = result.World;
        var foliage = FoliageStage.Run(w, sets, level.Seed);
        string[] trees = ["k_oak", "k_default", "k_detailed", "k_fat", "k_pine_round_a", "k_pine_round_b",
            "k_pine_tall_a"];
        var placed = trees.Where(foliage.ByMesh.ContainsKey).SelectMany(m => foliage.ByMesh[m]).ToList();
        float PathAt(FoliageInstance t) =>
            w.Path[w.Index((int)MathF.Round(t.X / w.SampleSpacing), (int)MathF.Round(t.Z / w.SampleSpacing))];
        float WallAt(FoliageInstance t) =>
            w.Wall[w.Index((int)MathF.Round(t.X / w.SampleSpacing), (int)MathF.Round(t.Z / w.SampleSpacing))];
        await Assert.That(placed.Count(t => PathAt(t) > 0.9f)).IsEqualTo(0);
        // WHY: far more trees per square metre on the walls than on the open ground
        int open = w.Wall.Count(v => v is < 0.1f and >= 0f), walls = w.Wall.Count(v => v >= 0.9f);
        float openDensity = placed.Count(t => WallAt(t) < 0.1f) / (float)open,
            wallDensity = placed.Count(t => WallAt(t) >= 0.9f) / (float)walls;
        await Assert.That(wallDensity).IsGreaterThan(openDensity * 4f);
    }

    [Test]
    public async Task LevelsWithoutAGraphAreUntouched()
    {
        var level = Load<LevelDefinition>("levels/harbour_village.json");
        var result = LevelGenerator.Generate(level, Load<LayoutDefinition>($"layouts/{level.Layout}.json"),
            Load<PaletteDefinition>($"palettes/{level.Palette}.json"));
        await Assert.That(result.World.Plan).IsNull();
        await Assert.That(result.World.Wall.All(v => v == 0f) && result.World.Path.All(v => v == 0f)).IsTrue();
        await Assert.That(result.Zones.Count).IsEqualTo(level.Zones.Count);
        await Assert.That(result.Placements.Count).IsEqualTo(level.Placements.Count);
    }

    [Test]
    public async Task FixedPlanStaysWhereAuthored()
    {
        var (level, layout, palette, sets) = CoastRoad(9);
        layout.Graph.Orient = GraphOrient.Fixed;
        var plan = LevelGenerator.Generate(level, layout, palette, sets).World.Plan;
        var camp = layout.Graph.Places.Single(p => p.Id == "camp");
        var authored = new Vector2(camp.At[0], camp.At[1]) * level.Size;
        await Assert.That(plan.Turns).IsEqualTo(0);
        await Assert.That(plan.Mirrored).IsFalse();
        await Assert.That(Vector2.Distance(plan.Place("camp").Centre, authored)).IsLessThanOrEqualTo(camp.Jitter
            * level.Size + 0.01f);
    }

    [Test]
    public async Task TurnAndMirrorKeepTheMapCentre()
    {
        for (int turns = 0; turns < 4; turns++)
            foreach (bool mirrored in new[] { false, true })
            {
                await Assert.That(Vector2.Distance(GraphPlanner.Turn(new Vector2(0.5f), turns, mirrored),
                    new Vector2(0.5f))).IsLessThan(1e-6f);
                await Assert.That(GraphPlanner.Rotate(Vector2.UnitX, turns,
                    mirrored).Length()).IsEqualTo(1f).Within(1e-6f);
            }
        // WHY: a quarter turn takes the plan's east to its south (z grows down the map)
        await Assert.That(Vector2.Distance(GraphPlanner.Turn(new Vector2(1f, 0.5f), 1, false),
            new Vector2(0.5f, 1f))).IsLessThan(1e-6f);
    }

    static (GroundMaps maps, int road) Paint(GenerationResult result, PaletteDefinition palette,
        List<FoliageSetDefinition> sets, uint seed)
    {
        var set = Load<TextureSetDefinition>($"ground/{palette.Textures}.json");
        var ids = set.Textures.Select((t, i) => (t.Id, i)).ToDictionary(p => p.Id, p => p.i);
        return (GroundMaps.Build(result.World, palette, ids, seed, sets), ids[palette.Path.Tex]);
    }

    [Test]
    public async Task PaintedRoadsMakeOneNetwork()
    {
        for (uint seed = 1; seed <= 6; seed++)
        {
            var (level, layout, palette, sets) = CoastRoad(seed);
            var result = LevelGenerator.Generate(level, layout, palette, sets);
            var w = result.World;
            var (maps, road) = Paint(result, palette, sets, seed);
            bool Road(int i) => w.Path[i] > 0.5f && maps.Shows(i) == road;
            // WHY: flood the painted road from the landing's coast point; every road sample must be reached
            int n = w.Samples, total = Enumerable.Range(0, n * n).Count(Road);
            var seen = new bool[n * n];
            var landing = w.Plan.Place("landing");
            var first = w.Plan.Paths.First(p => p.From == "landing").Points;
            int start = Enumerable.Range(0,
                n * n).Where(Road).MinBy(i => Vector2.Distance(new Vector2(i % n, i / n) * w.SampleSpacing, first[0]));
            var open = new Queue<int>([start]);
            seen[start] = true;
            int reached = 0;
            while (open.Count > 0)
            {
                int i = open.Dequeue();
                reached++;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = i % n + dx, z = i / n + dz, j = z * n + x;
                        if (x < 0 || z < 0 || x >= n || z >= n || seen[j] || !Road(j)) continue;
                        seen[j] = true;
                        open.Enqueue(j);
                    }
            }
            await Assert.That(reached).IsEqualTo(total);
            // WHY: and it reaches the end of every road
            foreach (var path in w.Plan.Paths.Where(p => p.Road > 0))
            {
                var end = path.Points[^1];
                await Assert.That(Enumerable.Range(0,
                    n * n).Where(i => seen[i]).Min(i =>
                    Vector2.Distance(new Vector2(i % n, i / n) * w.SampleSpacing, end))).IsLessThan(2f);
            }
        }
    }

    [Test]
    public async Task RoadPaintFadesAcrossItsEdge()
    {
        // WHY: the paint is interpolated across each triangle: a road going from full to none between two samples draws
        // its edge along the triangles (a zigzag); one fading over a few samples draws it along the road
        for (uint seed = 1; seed <= 3; seed++)
        {
            var (level, layout, palette, sets) = CoastRoad(seed);
            var result = LevelGenerator.Generate(level, layout, palette, sets);
            var w = result.World;
            var (maps, road) = Paint(result, palette, sets, seed);
            int n = w.Samples, pairs = 0, jumps = 0;
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    int i = w.Index(x, z);
                    foreach (int j in new[] { x < n - 1 ? i + 1 : -1, z < n - 1 ? i + n : -1 })
                    {
                        if (j < 0 || (MathF.Abs(w.RoadEdge[i]) > 1f && MathF.Abs(w.RoadEdge[j]) > 1f)) continue;
                        pairs++;
                        if (MathF.Abs(maps.Weight(i, road) - maps.Weight(j, road)) > 0.5f) jumps++;
                    }
                }
            Log($"seed {seed}: {jumps} jumps in {pairs} pairs across road edges");
            await Assert.That(pairs).IsGreaterThan(100);
            await Assert.That(jumps).IsLessThanOrEqualTo(pairs / 100);
        }
    }

    [Test]
    public async Task VergeLiesAlongTheRoadSides()
    {
        var (level, layout, _, sets) = CoastRoad(1);
        var palette = Load<PaletteDefinition>("palettes/meadow_painted.json");
        var result = LevelGenerator.Generate(level, layout, palette, sets);
        var w = result.World;
        var (with, _) = Paint(result, palette, sets, 1);
        string vergeTex = palette.Path.Verge;
        palette.Path.Verge = "";
        var (without, _) = Paint(result, palette, sets, 1);
        int verge = Load<TextureSetDefinition>($"ground/{palette.Textures}.json").Textures.FindIndex(t =>
            t.Id == vergeTex);

        // WHY: just past the edge the verge shows; far from every road nothing changes
        var beside = Enumerable.Range(0, w.Height.Length).Where(i => w.RoadEdge[i] is > 0f and < 1f).ToList();
        float gained = beside.Average(i => with.Weight(i, verge) - without.Weight(i, verge));
        int farChanged = Enumerable.Range(0, w.Height.Length).Count(i => w.RoadEdge[i] > 6f
            && !with.Weights.AsSpan(i * GroundMaps.Slots,
                GroundMaps.Slots).SequenceEqual(without.Weights.AsSpan(i * GroundMaps.Slots, GroundMaps.Slots)));
        Log($"verge gained {gained:F2} over {beside.Count} samples beside the road; {farChanged} changed far off");
        await Assert.That(beside.Count).IsGreaterThan(100);
        await Assert.That(gained).IsGreaterThan(0.3f);
        await Assert.That(farChanged).IsEqualTo(0);

        // WHY: and only on its edge bands: none where the road runs down onto the beach (clear of the band edges, which
        // blend)
        var bands = palette.Bands.OrderBy(b => b.From).ToArray();
        bool OffEdgeBands(int i)
        {
            int b = w.Band[i];
            float h = w.Height[i];
            return !palette.Path.EdgeBands.Contains(bands[b].Name) && h > bands[b].From + palette.Blend
                && (b + 1 >= bands.Length || h < bands[b + 1].From - palette.Blend);
        }
        var beach = Enumerable.Range(0, w.Height.Length).Where(i => w.RoadEdge[i] < 3f && OffEdgeBands(i)).ToList();
        Log($"{beach.Count} samples by the road off its edge bands");
        await Assert.That(beach.Count).IsGreaterThan(10);
        await Assert.That(beach.Count(i => with.Weight(i, verge) > 0.02f)).IsEqualTo(0);
    }

    [Test]
    public async Task BorderLinesTheRoadAndLeavesItsMiddleToTheRoadTexture()
    {
        var (level, layout, _, sets) = CoastRoad(1);
        var palette = Load<PaletteDefinition>("palettes/meadow_painted.json");
        var result = LevelGenerator.Generate(level, layout, palette, sets);
        var w = result.World;
        var (maps, middle) = Paint(result, palette, sets, 1);
        int border = Load<TextureSetDefinition>($"ground/{palette.Textures}.json").Textures.FindIndex(t =>
            t.Id == palette.Path.Border);
        // WHY: the border shows along the sides, just inside the edge, and stays out of the middle, which is the road
        // texture
        var band = Enumerable.Range(0, w.Height.Length).Where(i => w.RoadEdge[i] is > -1f and < 0f).ToList();
        // WHY: the middle: the samples under each road's route, every half metre along it, within half a metre of its
        // centre (a sample can be off the route by 0.7 m)
        var centre = new HashSet<int>();
        foreach (var path in w.Plan.Paths.Where(p => p.Road > 0))
            for (int k = 1; k < path.Points.Count; k++)
            {
                var (a, b) = (path.Points[k - 1], path.Points[k]);
                for (float s = 0; s <= 1f; s += 0.5f / MathF.Max(0.5f, Vector2.Distance(a, b)))
                {
                    var p = Vector2.Lerp(a, b, s) / w.SampleSpacing;
                    int i = w.Index((int)MathF.Round(p.X), (int)MathF.Round(p.Y));
                    if (w.RoadEdge[i] <= 0.5f - path.Road * 0.5f) centre.Add(i);
                }
            }
        float bandBorder = band.Average(i => maps.Weight(i, border)),
            bandMiddle = band.Average(i => maps.Weight(i, middle));
        float centreBorder = centre.Average(i => maps.Weight(i, border)),
            centreMiddle = centre.Average(i => maps.Weight(i, middle));
        Log($"band: border {bandBorder:F2}, road {bandMiddle:F2} ({band.Count}); " +
            $"centre: border {centreBorder:F2}, road {centreMiddle:F2} ({centre.Count})");
        await Assert.That(band.Count).IsGreaterThan(100);
        await Assert.That(centre.Count).IsGreaterThan(100);
        await Assert.That(bandBorder).IsGreaterThan(0.3f);
        await Assert.That(centreMiddle).IsGreaterThan(0.8f);
        // WHY: the shader's height blend scores each texture by its height (0..1) plus twice its weight, so a texture
        // more than 0.5 behind another never shows: no stones may come within that of the road texture in the middle
        int stonesInMiddle = centre.Count(i => maps.Weight(i, middle) - maps.Weight(i, border) < 0.5f);
        Log($"stones could show at {stonesInMiddle} of {centre.Count} samples in the middle");
        await Assert.That(stonesInMiddle).IsLessThanOrEqualTo(centre.Count / 20);
    }

    [Test]
    public async Task RoadsideClutterKeepsToTheRoadEdges()
    {
        var result = Generate(1);
        var w = result.World;
        var set = Load<FoliageSetDefinition>("foliage/sets/kenney_roadside.json");
        // WHY: the set alone, so the meshes it shares with other sets hold only its instances
        var foliage = FoliageStage.Run(w, [set], 1);
        foreach (var sp in set.Species)
        {
            var placed = sp.Meshes.Distinct().SelectMany(m => foliage.ByMesh.TryGetValue(m, out var l) ? l
                : []).ToList();
            // WHY: the rule reads the field bilinearly; the nearest sample is within 0.71 m, and a distance changes by
            // no more than that over it
            int outside = placed.Count(p =>
            {
                float edge = w.RoadEdge[w.Index((int)MathF.Round(p.X / w.SampleSpacing),
                    (int)MathF.Round(p.Z / w.SampleSpacing))];
                return edge < sp.RoadEdge[0] - 0.75f || edge > sp.RoadEdge[1] + 0.75f;
            });
            Log($"{sp.Id}: {placed.Count} placed, {outside} outside [{sp.RoadEdge[0]}, {sp.RoadEdge[1]}]");
            await Assert.That(placed.Count).IsGreaterThan(10);
            await Assert.That(outside).IsEqualTo(0);
        }

        // WHY: a level without a graph has no roads, so nothing grows by them
        var harbour = Load<LevelDefinition>("levels/harbour_village.json");
        var plain = LevelGenerator.Generate(harbour, Load<LayoutDefinition>($"layouts/{harbour.Layout}.json"),
            Load<PaletteDefinition>($"palettes/{harbour.Palette}.json")).World;
        await Assert.That(FoliageStage.Run(plain, [set], harbour.Seed).Count).IsEqualTo(0);
    }

    [Test]
    public async Task GroundPaintHasNoSpecksOrSmallIslands()
    {
        var (level, layout, palette, sets) = CoastRoad(1);
        var result = LevelGenerator.Generate(level, layout, palette, sets);
        var w = result.World;
        var (maps, _) = Paint(result, palette, sets, 1);
        int Shows(int x, int z) => maps.Shows(w.Index(x, z));
        int lone = 0;
        for (int z = 1; z < w.Samples - 1; z++)
            for (int x = 1; x < w.Samples - 1; x++)
            {
                int same = 0;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                        if ((dx != 0 || dz != 0) && Shows(x + dx, z + dz) == Shows(x, z)) same++;
                if (same <= 1) lone++;
            }
        // WHY: a lone sample shows as a hexagon; there were about 250 on this map
        await Assert.That(lone).IsLessThan(15);

        // WHY: nor a few together: areas under 12 samples, 78 of them before the paint was smoothed and mended
        int n = w.Samples, small = 0;
        var seen = new bool[n * n];
        for (int start = 0; start < n * n; start++)
        {
            if (seen[start]) continue;
            int size = 0, tex = maps.Shows(start);
            var open = new Stack<int>([start]);
            seen[start] = true;
            while (open.Count > 0)
            {
                int i = open.Pop();
                size++;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = i % n + dx, z = i / n + dz, j = z * n + x;
                        if (x < 0 || z < 0 || x >= n || z >= n || seen[j] || maps.Shows(j) != tex) continue;
                        seen[j] = true;
                        open.Push(j);
                    }
            }
            if (size < 12) small++;
        }
        await Assert.That(small).IsEqualTo(0);
    }

    [Test]
    public async Task RoadsThatDontJoinAreLeftOut()
    {
        var (level, layout, palette, sets) = CoastRoad();
        // WHY: the stones lose their road from the camp, and a road from the stones to the grove (which has a track
        // only) joins nothing
        layout.Graph.Paths.Single(p => p.From == "camp" && p.To == "stones").Road = 0;
        layout.Graph.Paths.Add(new PathDefinition { From = "stones", To = "grove", Width = 7, Road = 2 });
        var result = LevelGenerator.Generate(level, layout, palette, sets);
        await Assert.That(result.Issues.Any(i => i.Contains("stones-grove") && i.Contains("doesn't join"))).IsTrue();
        await Assert.That(result.World.Plan.Paths.Where(p => p.From == "stones"
            && p.To == "grove").All(p => p.Road == 0)).IsTrue();
        await Assert.That(result.World.Plan.Paths.Single(p => p.From == "landing").Road).IsGreaterThan(0f);
    }

    [Test]
    public async Task PlacesFacingTheirPathPointAlongIt()
    {
        for (uint seed = 1; seed <= 4; seed++)
        {
            var result = Generate(seed);
            var plan = result.World.Plan;
            var pass = plan.Place("pass");
            var route = plan.Paths.First(p => p.To == "pass").Points;
            var leave = route.Last(p => Vector2.Distance(p, pass.Centre) >= pass.Radius);
            await Assert.That(Vector2.Dot(pass.Forward, Vector2.Normalize(leave - pass.Centre))).IsGreaterThan(0.99f);
            // WHY: so the gate stones, 5 m either side of the frame's x, flank the road
            foreach (var id in new[] { "pass_gate_l", "pass_gate_r" })
            {
                var gate = result.Placements.Single(p => p.Id == id);
                var at = new Vector2(gate.Cell[0] + gate.Cells[0] * 0.5f, gate.Cell[1] + gate.Cells[1] * 0.5f)
                    * result.World.CellSize;
                await Assert.That(GraphPlanner.DistanceToPolyline(at, route)).IsGreaterThan(2.5f);
            }
        }
    }

    [Test]
    public async Task CompactJsonReadsBackTheSame()
    {
        var (level, layout, _, _) = CoastRoad();
        string compact = LevelJson.SerializeCompact(layout);
        await Assert.That(LevelJson.Serialize(LevelJson.Deserialize<LayoutDefinition>(compact)))
            .IsEqualTo(LevelJson.Serialize(layout));
        // WHY: defaults are left out and number pairs stay on one line
        await Assert.That(compact.Contains("\"lacunarity\"")).IsFalse();
        await Assert.That(compact.Contains("\"at\": [0.3, 0.86]")).IsTrue();
        await Assert.That(compact.Contains("PoE2's")).IsTrue();
        var harbour = Load<LevelDefinition>("levels/harbour_village.json");
        var harbourBack = LevelJson.Deserialize<LevelDefinition>(LevelJson.SerializeCompact(harbour));
        await Assert.That(LevelJson.Serialize(harbourBack)).IsEqualTo(LevelJson.Serialize(harbour));
        await Assert.That(level.Id).IsEqualTo("coast_road");
    }

    [Test]
    public async Task UnturnUndoesTurn()
    {
        var p = new Vector2(0.3f, 0.86f);
        for (int turns = 0; turns < 4; turns++)
            foreach (bool mirrored in new[] { false, true })
                await Assert.That(Vector2.Distance(GraphPlanner.Unturn(GraphPlanner.Turn(p, turns, mirrored), turns,
                    mirrored), p)).IsLessThan(1e-6f);
    }

    [Test]
    public async Task RenamingAPlaceKeepsItsPaths()
    {
        var (_, layout, _, _) = CoastRoad();
        var g = layout.Graph;
        await Assert.That(g.RenamePlace("camp", "grove")).IsFalse();
        await Assert.That(g.RenamePlace("camp", "village")).IsTrue();
        await Assert.That(g.Paths.Count(p => p.From == "village" || p.To == "village")).IsEqualTo(4);
        await Assert.That(g.FreeId("village")).IsEqualTo("village2");
        g.RemovePlace("village");
        await Assert.That(g.Paths.Count).IsEqualTo(0);
    }

    [Test]
    public async Task BadGraphsAreReported()
    {
        var (level, layout, palette, sets) = CoastRoad();
        layout.Graph.Paths.Add(new PathDefinition { From = "camp", To = "nowhere" });
        layout.Graph.Places.Single(p => p.Id == "stones").Biome = "no_such_biome";
        layout.Graph.Places.Single(p => p.Id == "pass").Height = 30f;
        var issues = LevelGenerator.Generate(level, layout, palette, sets).Issues;
        await Assert.That(issues.Any(i => i.Contains("nowhere"))).IsTrue();
        await Assert.That(issues.Any(i => i.Contains("no_such_biome"))).IsTrue();
        await Assert.That(issues.Any(i => i.Contains("steeper"))).IsTrue();
    }
}
