namespace Terrain.Tests;

public class PaintedLandTests
{
    static T Load<T>(string path) where T : new() => LevelJson.Deserialize<T>(File.ReadAllText(Data(path)));
    static string Data(string path) => Path.Combine(AppContext.BaseDirectory, "data", path);

    static (GenerationResult Result, PaintedLand Land, LayoutDefinition Layout) Painted()
    {
        var level = Load<LevelDefinition>("levels/painted_sample.json");
        var layout = Load<LayoutDefinition>($"layouts/{level.Layout}.json");
        if (layout.Land == null) throw new InvalidOperationException("the level has no painted land");
        var land = PaintedLand.Parse(layout.Land, File.ReadAllBytes(Data($"layouts/{level.Layout}.land")));
        var palette = Load<PaletteDefinition>($"palettes/{level.Palette}.json");
        return (LevelGenerator.Generate(level, layout, palette, land: land), land, layout);
    }

    [Test]
    public async Task TheLandIsTakenAsItWasPainted()
    {
        var (result, land, layout) = Painted();
        await Assert.That(string.Join("\n", result.Issues)).IsEqualTo("");
        await Assert.That(result.World.Height.SequenceEqual(land.Height)).IsTrue();
        await Assert.That(result.Placements.Count).IsEqualTo(layout.Land?.Placements.Count);
        await Assert.That(result.Instances.Count).IsEqualTo(layout.Land?.Instances.Count);
    }

    [Test]
    public async Task TheLandStaysDry()
    {
        var (result, _, _) = Painted();
        await Assert.That(result.World.Height.Min()).IsGreaterThan(0f);
    }

    [Test]
    public async Task EverythingStandsOnTheMap()
    {
        var (result, _, _) = Painted();
        float size = result.World.Size;
        var places = result.Placements.Select(p => p.At).Concat(result.Instances.Select(i => i.At));
        await Assert.That(places.All(at => at is [var x, var z] && x >= 0 && z >= 0 && x <= size && z <= size)).IsTrue();
    }

    [Test]
    public async Task TheFieldIsClearToBuildOn()
    {
        var (result, _, _) = Painted();
        var w = result.World;
        await Assert.That(string.Join("\n", result.Issues)).IsEqualTo("");
        await Assert.That(w.CellZone.Count(zone => zone >= 0)).IsBetween(40, 72);
        await Assert.That(result.Instances.Any(i => w.IsPlayable((int)(i.At[0] / w.CellSize), (int)(i.At[1] / w.CellSize)))).IsFalse();
    }

    [Test]
    public async Task TheWoodGoesOnPastTheEdge()
    {
        var (result, _, layout) = Painted();
        var ring = result.World.Surround ?? throw new InvalidOperationException("no land beyond the map");
        var meshes = Load<FoliageMeshSetDefinition>("foliage/meshes.json").Meshes.Select(m => m.Id).ToHashSet();
        var sets = layout.Surround.Foliage.Select(s => Load<FoliageSetDefinition>($"foliage/sets/{s}.json")).ToList();
        var plants = SurroundStage.Plant(ring, layout.Surround, sets, 7);
        float size = result.World.Size;
        var trees = plants.ByMesh.Values.SelectMany(l => l).ToList();
        int[] sides = [trees.Count(f => f.X < 0), trees.Count(f => f.X > size), trees.Count(f => f.Z < 0), trees.Count(f => f.Z > size)];
        await Assert.That(sides.Min()).IsGreaterThan(50);
        await Assert.That(plants.ByMesh.Keys.Where(m => !meshes.Contains(m))).IsEmpty();
        await Assert.That(trees.Any(f => f.X > 0 && f.Z > 0 && f.X < size && f.Z < size)).IsFalse();
    }

    [Test]
    public async Task ALandOfAnotherSizeIsRefused()
    {
        var def = new LandDefinition { Samples = 3, Texels = 2 };
        await Assert.That(() => PaintedLand.Parse(def, new byte[10])).Throws<ArgumentException>();
        var land = PaintedLand.Parse(def, new byte[3 * 3 * 5 + 2 * 2 * 3]);
        var level = new LevelDefinition { Layout = "x", Palette = "x", Size = 8, SampleSpacing = 1, CellSize = 2 };
        await Assert.That(() => LevelGenerator.Generate(level, new LayoutDefinition { Land = def }, new PaletteDefinition(), land: land))
            .Throws<ArgumentException>();
        await Assert.That(() => LevelGenerator.Generate(level, new LayoutDefinition { Land = def }, new PaletteDefinition()))
            .Throws<ArgumentException>();
    }
}
