using System.Numerics;

namespace Terrain.Tests;

/// <summary>Rivers, their bridges and the land beyond the map.</summary>
public class SceneryTests
{
    static T Load<T>(string path) where T : new() =>
        LevelJson.Deserialize<T>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", path)));

    static (GenerationResult Result, LayoutDefinition Layout, List<FoliageSetDefinition> Beyond) Generate(string id, uint? seed = null)
    {
        var level = Load<LevelDefinition>($"levels/{id}.json");
        level.Seed = seed ?? level.Seed;
        var layout = Load<LayoutDefinition>($"layouts/{level.Layout}.json");
        var result = LevelGenerator.Generate(level, layout, Load<PaletteDefinition>($"palettes/{level.Palette}.json"),
            level.Foliage.Select(s => Load<FoliageSetDefinition>($"foliage/sets/{s}.json")).ToList());
        return (result, layout, layout.Surround.Foliage.Select(s => Load<FoliageSetDefinition>($"foliage/sets/{s}.json")).ToList());
    }

    [Test]
    public async Task DeepwoodComesOutAsAuthoredOverManySeeds()
    {
        var issues = Enumerable.Range(1, 8).AsParallel().AsOrdered().Select(seed =>
        {
            var (result, _, _) = Generate("deepwood", (uint)seed);
            return $"seed {seed}: " + string.Join("; ", result.Issues);
        }).ToList();
        await Assert.That(issues).IsEquivalentTo(Enumerable.Range(1, 8).Select(seed => $"seed {seed}: "));
    }

    [Test]
    public async Task RealmComesOutAsAuthored() => await Assert.That(Generate("realm").Result.Issues).IsEmpty();

    [Test]
    public async Task RiverHoldsWaterAlongItsWholeCourse()
    {
        var w = Generate("deepwood").Result.World;
        foreach (var p in w.Rivers[0].Course.Where(p => p.X >= 0f && p.Y >= 0f && p.X <= w.Size && p.Y <= w.Size))
            await Assert.That(w.HeightAt(p.X, p.Y)).IsLessThan(-0.5f);
    }

    [Test]
    public async Task BridgeSpansTheWaterAndMeetsBothBanks()
    {
        var (result, _, _) = Generate("deepwood");
        var w = result.World;
        var bridge = result.Placements.Single(p => p.Id.StartsWith("brook_bridge", StringComparison.Ordinal));
        var middle = new Vector2(bridge.Cell[0] + bridge.Cells[0] * 0.5f, bridge.Cell[1] + bridge.Cells[1] * 0.5f) * w.CellSize;
        float turn = bridge.Rotation * MathF.PI / 180f, reach = w.Rivers[0].River.Width * 0.5f + 3f;
        var along = new Vector2(MathF.Cos(turn), -MathF.Sin(turn));
        await Assert.That(w.HeightAt(middle.X, middle.Y)).IsLessThan(0f);
        foreach (var bank in new[] { middle + along * reach, middle - along * reach })
            await Assert.That(MathF.Abs(w.HeightAt(bank.X, bank.Y) - bridge.Elevation.Value)).IsLessThan(0.7f);
    }

    [Test]
    [Arguments(90f, 0)]
    [Arguments(50f, 0)]
    [Arguments(30f, 1)]
    public async Task SlantedRoadStillGetsADryBridge(float degrees, int issues)
    {
        var w = new WorldData(121, 1f, 2) { Plan = new GraphPlan() };
        Array.Fill(w.Height, 2f);
        w.Rivers = [(new RiverDefinition { Id = "r", Width = 10f, Bridge = new PlacementDefinition { Cells = [7, 2] } },
            [.. Enumerable.Range(0, 13).Select(i => new Vector2(60f, i * 10f))])];
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180f);
        var road = new PlannedPath { From = "a", To = "b", Road = 3f };
        road.Points.AddRange(Enumerable.Range(-10, 21).Select(i => new Vector2(60.5f + i * 5f * sin, 60.5f + i * 5f * cos)));
        w.Plan.Paths.Add(road);
        var found = new List<string>();
        var bridge = RiverStage.Run(w, found).Single();
        await Assert.That(bridge.Elevation ?? 0f).IsGreaterThan(1f);
        await Assert.That(found.Count).IsEqualTo(issues);
        await Assert.That(GraphStage.Reachable(w, road.Points[1], road.Points[^2])).IsTrue();
    }

    [Test]
    public async Task RiverCutsTheWayWhereNoBridgeCarriesIt()
    {
        var w = Generate("deepwood").Result.World;
        Vector2 south = w.Plan.Place("south_road").Centre, glade = w.Plan.Place("glade").Centre;
        await Assert.That(GraphStage.Reachable(w, south, glade)).IsTrue();
        Array.Clear(w.Bridge);
        await Assert.That(GraphStage.Reachable(w, south, glade)).IsFalse();
    }

    [Test]
    [Arguments("deepwood")]
    [Arguments("realm")]
    public async Task RingStartsOnTheFinerLandsEdge(string id)
    {
        var w = Generate(id).Result.World;
        var ring = w.Surround;
        var fine = w.Apron;
        float gap = 0f, above = 0f;
        for (int k = ring.Hole.From; k <= ring.Hole.To; k++)
            foreach (var (x, z) in new[] { (k, ring.Hole.From), (k, ring.Hole.To), (ring.Hole.From, k), (ring.Hole.To, k) })
            {
                float edge = fine.HeightAt(ring.Origin + x * ring.SampleSpacing, ring.Origin + z * ring.SampleSpacing);
                float d = ring.H(x, z) - edge;
                (gap, above) = (MathF.Max(gap, -d), MathF.Max(above, d));
            }
        // WHY: it may lie under that edge, by what the ground bends within one coarse step, but never over it
        await Assert.That(above).IsLessThan(0.01f);
        await Assert.That(gap).IsLessThan(ring.SampleSpacing);
    }

    [Test]
    public async Task ShortSurroundKeepsARingOutsideItsApron()
    {
        var w = new WorldData(161, 1f, 2);
        var def = new SurroundDefinition { Reach = 40f, Spacing = 8f, FoliageReach = 120f };
        SurroundStage.Run(w, def, Load<PaletteDefinition>("palettes/realm.json"), 7);
        await Assert.That(w.Apron).IsNotNull();
        await Assert.That(w.Surround.Hole.From).IsGreaterThan(0);
        await Assert.That(w.Surround.Hole.To).IsLessThan(w.Surround.Samples - 1);
    }

    [Test]
    public async Task PaintAndPlantsCarryOnPastTheEdge()
    {
        var (result, layout, beyond) = Generate("realm");
        var w = result.World;
        var ring = w.Surround;
        var palette = Load<PaletteDefinition>("palettes/realm.json");
        var ids = Load<TextureSetDefinition>($"ground/{palette.Textures}.json").Textures.Select((t, i) => (t.Id, i))
            .ToDictionary(t => t.Id, t => t.i);
        var level = Load<LevelDefinition>("levels/realm.json");
        var sets = level.Foliage.Select(s => Load<FoliageSetDefinition>($"foliage/sets/{s}.json")).ToList();
        var fine = w.Apron;
        var grown = FoliageStage.Run(fine, sets, level.Seed);
        var plants = SurroundStage.Plant(w, layout.Surround, beyond, 7);
        var paint = GroundMaps.Build(ring, palette, ids, 7);
        var mapPaint = GroundMaps.Build(fine, palette, ids, 7);
        SurroundStage.Match(ring, paint, fine, mapPaint, (plants, grown));
        int edge = ring.Index(ring.Hole.From, ring.Hole.From + 20);
        int same = fine.Index(0, (int)MathF.Round(20 * ring.SampleSpacing / w.SampleSpacing));
        await Assert.That(Vector3.Distance(paint.Tint[edge], mapPaint.Tint[same])).IsLessThan(0.01f);
        await Assert.That(plants.CoverAmount[edge]).IsEqualTo(grown.CoverAmount[same]);
        await Assert.That(plants.Count).IsGreaterThan(500);
        await Assert.That(plants.ByMesh.Values.SelectMany(l => l)
            .Any(f => fine.Past(f.X, f.Z) <= 0f)).IsFalse();
    }

    [Test]
    [Arguments("deepwood")]
    [Arguments("realm")]
    public async Task ApronHoldsTheMapAndGoesOnFromItsEdge(string id)
    {
        var w = Generate(id).Result.World;
        var apron = w.Apron;
        int margin = (int)MathF.Round(-apron.Origin / w.SampleSpacing), last = w.Samples - 1;
        float moved = 0f, bend = 0f, inside = 0f;
        for (int z = 0; z <= last; z++)
            for (int x = 0; x <= last; x++)
                moved = MathF.Max(moved, MathF.Abs(apron.H(x + margin, z + margin) - w.H(x, z)));
        // WHY: a step or a kink at the edge is what shows: how far the slope turns there, against inside the map
        float Turn(int x, int z) => MathF.Abs(apron.H(x - 1, z) - 2f * apron.H(x, z) + apron.H(x + 1, z));
        for (int k = 0; k <= last; k++)
        {
            bend += Turn(margin, margin + k) + Turn(margin + last, margin + k);
            inside += Turn(margin + 20, margin + k) + Turn(margin + last - 20, margin + k);
        }
        await Assert.That(moved).IsEqualTo(0f);
        await Assert.That(bend).IsLessThan(inside * 1.5f);
    }

    [Test]
    public async Task ApronLeavesTheMapsPlantsAndPaintAsTheyWere()
    {
        var w = Generate("realm").Result.World;
        var palette = Load<PaletteDefinition>("palettes/realm.json");
        var ids = Load<TextureSetDefinition>($"ground/{palette.Textures}.json").Textures.Select((t, i) => (t.Id, i))
            .ToDictionary(t => t.Id, t => t.i);
        var level = Load<LevelDefinition>("levels/realm.json");
        var sets = level.Foliage.Select(s => Load<FoliageSetDefinition>($"foliage/sets/{s}.json")).ToList();
        HashSet<FoliageInstance> Middle(FoliageResult r) => [.. r.ByMesh.Values.SelectMany(l => l).Where(f => w.Past(f.X, f.Z) < -20f)];
        var alone = Middle(FoliageStage.Run(w, sets, level.Seed));
        var wider = Middle(FoliageStage.Run(w.Apron, sets, level.Seed));
        // WHY: positions counted from another corner round differently, so places are compared, not every bit
        var places = wider.Select(f => (MathF.Round(f.X, 1), MathF.Round(f.Z, 1))).ToHashSet();
        int kept = alone.Count(f => places.Contains((MathF.Round(f.X, 1), MathF.Round(f.Z, 1))));
        await Assert.That(kept).IsGreaterThan((int)(alone.Count * 0.98f));
        var (own, all) = (GroundMaps.Build(w, palette, ids, 7, sets), GroundMaps.Build(w.Apron, palette, ids, 7, sets));
        int m = w.Index(200, 150), a = w.Apron.Index(w.Apron.Nearest(200 * w.SampleSpacing), w.Apron.Nearest(150 * w.SampleSpacing));
        await Assert.That(Vector3.Distance(own.Tint[m], all.Tint[a])).IsLessThan(0.01f);
    }
}
