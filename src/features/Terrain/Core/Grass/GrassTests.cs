namespace Terrain.Tests;

public class GrassTests
{
    static readonly Lazy<(GrassMaps Maps, WorldData World, GroundMaps Ground, GrassDefinition Def,
        FoliageMeshSetDefinition Meshes, int Grass)>
        Village = new(Build);

    static (GrassMaps, WorldData, GroundMaps, GrassDefinition, FoliageMeshSetDefinition, int) Build()
    {
        string Read(string p) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", p));
        var level = LevelJson.Deserialize<LevelDefinition>(Read("levels/harbour_village.json"));
        var layout = LevelJson.Deserialize<LayoutDefinition>(Read($"layouts/{level.Layout}.json"));
        var palette = LevelJson.Deserialize<PaletteDefinition>(Read($"palettes/{level.Palette}.json"));
        var sets = level.Foliage.Select(id => LevelJson.Deserialize<FoliageSetDefinition>(Read($"foliage/sets/{id}.json"))).ToList();
        var textures = LevelJson.Deserialize<TextureSetDefinition>(Read($"ground/{palette.Textures}.json")).Textures;
        var meshes = LevelJson.Deserialize<FoliageMeshSetDefinition>(Read("foliage/meshes.json"));
        var world = LevelGenerator.Generate(level, layout, palette, sets).World;
        var ids = textures.Select((t, i) => (t.Id, i)).ToDictionary(p => p.Id, p => p.i);
        var ground = GroundMaps.Build(world, palette, ids, level.Seed, sets);
        var foliage = FoliageStage.Run(world, sets, level.Seed);
        var paint = new GrassPaint([.. textures.Select(t => palette.Grass.Textures.Contains(t.Id))],
            [.. textures.Select(t => Maths.ToLinear(LevelJson.ParseColor(t.Procedural[0])))], new float[world.Samples * world.Samples],
            new PlayableField(world, level.Seed), palette.Grass, level.Seed);
        return (GrassMaps.Build(world, ground, foliage, paint, meshes), world, ground, palette.Grass, meshes, ids["grass"]);
    }

    [Test]
    public async Task BladesGrowWhereTheGroundShowsGrassAndNowhereElse()
    {
        var (maps, _, ground, _, _, grass) = Village.Value;
        var samples = Enumerable.Range(0, ground.Tint.Length).ToList();
        await Assert.That(samples.Where(i => ground.Weight(i, grass) <= 0.35f).All(i => maps.Field[i * 4] == 0)).IsTrue();
        await Assert.That(samples.Count(i => maps.Field[i * 4] == 255)).IsGreaterThan(1000);
    }

    [Test]
    public async Task TheBoardStaysClearAndGrassGathersInDriftsAroundIt()
    {
        var (maps, w, ground, _, _, grass) = Village.Value;
        var board = new PlayableField(w, 1);
        var onBoard = new List<byte>();
        var far = new List<byte>();
        for (int i = 0; i < ground.Tint.Length; i++)
        {
            float off = board.At(i % w.Samples * w.SampleSpacing, i / w.Samples * w.SampleSpacing);
            if (off <= 1f) onBoard.Add(maps.Field[i * 4]);
            else if (off > 12f && ground.Weight(i, grass) >= 0.95f) far.Add(maps.Field[i * 4]);
        }
        await Assert.That(onBoard.Count).IsGreaterThan(1000);
        await Assert.That(onBoard.All(b => b == 0)).IsTrue();
        await Assert.That(far.Count).IsGreaterThan(1000);
        // WHY: open ground between the drifts is the point: a field that is all grass drowns the board
        await Assert.That(far.Count(b => b == 255)).IsBetween(far.Count / 6, far.Count * 6 / 10);
        await Assert.That(far.Count(b => b == 0)).IsBetween(far.Count / 6, far.Count * 7 / 10);
    }

    [Test]
    public async Task TheClearMarginIsTheSameOnEverySideOfTheBoard()
    {
        var w = Village.Value.World;
        var board = new PlayableField(w, 1);
        int c = w.Cells / 2, z = Enumerable.Range(0, w.Cells).First(z => w.IsPlayable(c, z));
        while (w.IsPlayable(c, z)) z++;
        int first = Enumerable.Range(0, w.Cells).First(z => w.IsPlayable(c, z));
        float x = (c + 0.5f) * w.CellSize;
        await Assert.That(board.At(x, z * w.CellSize)).IsEqualTo(0f);
        await Assert.That(board.At(x, z * w.CellSize + 1f)).IsEqualTo(board.At(x, first * w.CellSize - 1f)).Within(0.01f);
    }

    [Test]
    public async Task TheVillageSetsKeepTheirGrassOffTheBoard()
    {
        string[] grassy = ["forest_grass", "forest_blades", "golden_grass", "short_grass",
            "tall_grass", "tufts", "clover", "wisps"];
        var (_, w, _, _, _, _) = Village.Value;
        foreach (var name in new[] { "meadow", "forest", "heath", "pinewood" })
        {
            var set = LevelJson.Deserialize<FoliageSetDefinition>(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", $"foliage/sets/kenney_{name}.json")));
            set.Species.RemoveAll(s => !grassy.Contains(s.Id));
            var placed = FoliageStage.Run(w, [set], 7).ByMesh.Values.SelectMany(l => l).ToList();
            await Assert.That(placed.Count).IsGreaterThan(0);
            await Assert.That(placed.Any(f => w.IsPlayable((int)(f.X / w.CellSize), (int)(f.Z / w.CellSize)))).IsFalse();
        }
    }

    [Test]
    public async Task TallGrassFollowsTheClumpsTheSetsPlaced()
    {
        var maps = Village.Value.Maps;
        var tall = Enumerable.Range(0, maps.Field.Length / 4).Where(i => maps.Field[i * 4 + 1] > 128).ToList();
        await Assert.That(tall.Count).IsGreaterThan(100);
        await Assert.That(tall.All(i => maps.Field[i * 4 + 2] / 255f * GrassMaps.MaxHeight is > 0.3f and < 1.5f)).IsTrue();
    }

    [Test]
    public async Task TheBladesReplaceTheClumpsAndTheMeshesThePaletteNames()
    {
        var (_, _, _, def, meshes, _) = Village.Value;
        var replaced = GrassMaps.Replaced(def, meshes);
        await Assert.That(replaced).Contains("grass_tall");
        await Assert.That(replaced).Contains("k_grass");
        await Assert.That(replaced).DoesNotContain("k_grass_leafs");
        await Assert.That(replaced).DoesNotContain("flowers_gold");
        await Assert.That(replaced).DoesNotContain("k_oak");
    }

    [Test]
    public async Task PaintShadesAndLightsTheLawnAndNothingElse()
    {
        var (_, world, ground, def, _, grass) = Village.Value;
        int n = ground.Tint.Length;
        var painted = new GroundMaps { Weights = ground.Weights, Tint = [.. Enumerable.Repeat(System.Numerics.Vector3.One, n)] };
        var cover = new FoliageResult { CoverColor = [.. Enumerable.Repeat(System.Numerics.Vector3.One, n)] };
        var light = new LawnLight(new(0.6f, 0.7f, 0.3f), 7, [grass], new PlayableField(world, 7));
        var lift = LawnPaint.Apply(world, painted, cover, def, light);
        var all = Enumerable.Range(0, n).ToList();
        var lawn = all.Where(i => ground.Weight(i, grass) >= 0.95f).ToList();
        await Assert.That(all.Where(i => ground.Weight(i, grass) == 0f)
            .All(i => painted.Tint[i] == System.Numerics.Vector3.One && cover.CoverColor[i] == System.Numerics.Vector3.One)).IsTrue();
        await Assert.That(lawn.Count(i => painted.Tint[i].X < 0.8f)).IsBetween(lawn.Count / 10, lawn.Count / 2);
        await Assert.That(lawn.Count(i => painted.Tint[i].X > 1.05f)).IsBetween(lawn.Count / 10, lawn.Count / 2);
        await Assert.That(lift.All(l => l is >= 0f and <= 1f)).IsTrue();
        await Assert.That(lift.Max() - lift.Min()).IsGreaterThan(0.6f);
    }

    [Test]
    public async Task PatchesDriftTheLawnBetweenWarmAndCoolAndLeaveTheRest()
    {
        var (_, world, ground, _, _, grass) = Village.Value;
        int n = ground.Tint.Length;
        var one = System.Numerics.Vector3.One;
        var painted = new GroundMaps { Weights = ground.Weights, Tint = [.. Enumerable.Repeat(one, n)] };
        var def = new GrassDefinition
        {
            ShadeTint = "#ffffff", LightTint = "#ffffff", LightGain = 1f,
            Patches = new LawnPatches { Size = 30f, Warm = "#ff8000", Cool = "#0080ff" },
        };
        var light = new LawnLight(new(0.6f, 0.7f, 0.3f), 7, [grass], new PlayableField(world, 7));
        LawnPaint.Apply(world, painted, new FoliageResult(), def, light);
        var lawn = Enumerable.Range(0, n).Where(i => ground.Weight(i, grass) >= 0.95f).ToList();
        await Assert.That(lawn.Count(i => painted.Tint[i].Z < 0.8f)).IsGreaterThan(lawn.Count / 10);
        await Assert.That(lawn.Count(i => painted.Tint[i].X < 0.8f)).IsGreaterThan(lawn.Count / 10);
        await Assert.That(Enumerable.Range(0, n).Where(i => ground.Weight(i, grass) == 0f).All(i => painted.Tint[i] == one)).IsTrue();
        // WHY: a hard edge between two colours is what the patches must not have
        int s = world.Samples;
        await Assert.That(lawn.Where(i => i % s < s - 1 && ground.Weight(i + 1, grass) >= 0.95f)
            .Max(i => (painted.Tint[i + 1] - painted.Tint[i]).Length())).IsLessThan(0.25f);
    }
}
