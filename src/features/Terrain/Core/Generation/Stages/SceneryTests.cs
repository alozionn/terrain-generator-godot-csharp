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
    public async Task LandBeyondStartsOnTheMapsEdge(string id)
    {
        var w = Generate(id).Result.World;
        var ring = w.Surround;
        float gap = 0f, above = 0f;
        for (int k = ring.Hole.From; k <= ring.Hole.To; k++)
            foreach (var (x, z) in new[] { (k, ring.Hole.From), (k, ring.Hole.To), (ring.Hole.From, k), (ring.Hole.To, k) })
            {
                float edge = w.HeightAt(ring.Origin + x * ring.SampleSpacing, ring.Origin + z * ring.SampleSpacing);
                float d = ring.H(x, z) - edge;
                above = MathF.Max(above, d);
                // WHY: the sea bed may drop in a cliff at the edge; only on land would the step show
                if (edge > 0f) gap = MathF.Max(gap, -d);
            }
        // WHY: it may lie under the map's edge, by what the ground falls within one coarse step, but never over it
        await Assert.That(above).IsLessThan(0.01f);
        // WHY: a mountainside at the edge falls up to two metres per metre
        await Assert.That(gap).IsLessThan(ring.SampleSpacing * 2f);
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
        var grown = FoliageStage.Run(w, sets, level.Seed);
        var plants = SurroundStage.Plant(ring, layout.Surround, beyond, 7);
        var paint = GroundMaps.Build(ring, palette, ids, 7);
        var mapPaint = GroundMaps.Build(w, palette, ids, 7);
        SurroundStage.Match(ring, paint, w, mapPaint, (plants, grown));
        int edge = ring.Index(ring.Hole.From, ring.Hole.From + 20);
        int same = w.Index(0, (int)MathF.Round(20 * ring.SampleSpacing / w.SampleSpacing));
        await Assert.That(Vector3.Distance(paint.Tint[edge], mapPaint.Tint[same])).IsLessThan(0.001f);
        await Assert.That(plants.CoverAmount[edge]).IsEqualTo(grown.CoverAmount[same]);
        await Assert.That(plants.Count).IsGreaterThan(500);
        await Assert.That(plants.ByMesh.Values.SelectMany(l => l)
            .Any(f => f.X > 0f && f.Z > 0f && f.X < w.Size && f.Z < w.Size)).IsFalse();
    }
}
