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
            [.. textures.Select(t => Maths.ToLinear(LevelJson.ParseColor(t.Procedural[0])))]);
        return (GrassMaps.Build(world, ground, foliage, paint, meshes), world, ground, palette.Grass, meshes, ids["grass"]);
    }

    [Test]
    public async Task BladesGrowWhereTheGroundShowsGrassAndNowhereElse()
    {
        var (maps, _, ground, _, _, grass) = Village.Value;
        var samples = Enumerable.Range(0, ground.Tint.Length).ToList();
        await Assert.That(samples.Where(i => ground.Weight(i, grass) >= 0.95f).All(i => maps.Field[i * 4] == 255)).IsTrue();
        await Assert.That(samples.Where(i => ground.Weight(i, grass) <= 0.35f).All(i => maps.Field[i * 4] == 0)).IsTrue();
        await Assert.That(samples.Count(i => maps.Field[i * 4] == 255)).IsGreaterThan(1000);
    }

    [Test]
    public async Task TheBoardIsALawnThroughout()
    {
        // WHY: from the board camera the playable cells used to be bare: every one with grass under it must grow blades
        var (maps, w, ground, _, _, grass) = Village.Value;
        int bare = 0, cells = 0;
        for (int cz = 0; cz < w.Cells; cz++)
            for (int cx = 0; cx < w.Cells; cx++)
            {
                int i = w.Index(cx * w.SamplesPerCell + w.SamplesPerCell / 2, cz * w.SamplesPerCell + w.SamplesPerCell / 2);
                if (!w.IsPlayable(cx, cz) || ground.Weight(i, grass) < 0.95f) continue;
                cells++;
                if (maps.Field[i * 4] < 255) bare++;
            }
        await Assert.That(cells).IsGreaterThan(300);
        await Assert.That(bare).IsEqualTo(0);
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
    public async Task PatchesTintTheLawnAndNothingElse()
    {
        var (_, world, ground, _, _, grass) = Village.Value;
        string Read(string p) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", p));
        var palette = LevelJson.Deserialize<PaletteDefinition>(Read("palettes/meadow_flat.json"));
        var level = LevelJson.Deserialize<LevelDefinition>(Read("levels/harbour_village.json"));
        var ids = LevelJson.Deserialize<TextureSetDefinition>(Read($"ground/{palette.Textures}.json")).Textures
            .Select((t, i) => (t.Id, i)).ToDictionary(p => p.Id, p => p.i);
        var sets = level.Foliage.Select(id => LevelJson.Deserialize<FoliageSetDefinition>(Read($"foliage/sets/{id}.json"))).ToList();
        palette.Grass.PatchTint = "";
        var plain = GroundMaps.Build(world, palette, ids, level.Seed, sets);
        var all = Enumerable.Range(0, ground.Tint.Length).ToList();
        int tinted = all.Count(i => ground.Tint[i] != plain.Tint[i]);
        int lawn = all.Count(i => ground.Weight(i, grass) >= 0.95f);
        await Assert.That(tinted).IsBetween(lawn / 10, lawn);
        await Assert.That(all.Where(i => ground.Weight(i, grass) == 0f).All(i => ground.Tint[i] == plain.Tint[i])).IsTrue();
    }
}
