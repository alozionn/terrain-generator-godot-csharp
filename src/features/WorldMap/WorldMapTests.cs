using System.Numerics;

namespace Terrain.Tests;

public class WorldMapTests
{
    static T Load<T>(string path) where T : new() =>
        LevelJson.Deserialize<T>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", path)));

    /// <summary>A 100 m meadow at 2 m, cut in two by a 10 m canal at x = 45..55, with a deck over it at z = 78..82.</summary>
    static WorldData Meadow(bool bridge = true)
    {
        var w = new WorldData(101, 1f, 2);
        for (int z = 0; z < w.Samples; z++)
            for (int x = 0; x < w.Samples; x++)
            {
                int i = w.Index(x, z);
                w.Height[i] = x is >= 45 and <= 55 ? -2f : 2f;
                w.Bridge[i] = bridge && x is >= 44 and <= 56 && z is >= 78 and <= 82;
                w.Deck[i] = w.Bridge[i] ? 2.5f : 0f;
            }
        return w;
    }

    static GraphPlan Plan()
    {
        var plan = new GraphPlan();
        foreach (var (id, x, z) in new[] { ("a", 20f, 20f), ("b", 20f, 60f), ("c", 80f, 20f) })
            plan.Places.Add(new PlannedPlace { Id = id, Centre = new Vector2(x, z) });
        return plan;
    }

    static WorldMapDefinition Map(params string[] needsOfB) => new()
    {
        Id = "test", Level = "x", Start = "a",
        Nodes = [new() { Place = "a" }, new() { Place = "b", Needs = [.. needsOfB] }, new() { Place = "c", Needs = ["a"] }],
    };

    [Test]
    public async Task PlacesOpenAsTheirNeedsAreCleared()
    {
        var map = Map("c");
        var journey = new WorldJourney(map, Plan(), new WorldProgress());
        await Assert.That(map.Nodes.Select(journey.State))
            .IsEquivalentTo([WorldNodeState.Open, WorldNodeState.Locked, WorldNodeState.Locked]);
        journey.Progress.Cleared.Add("a");
        await Assert.That(map.Nodes.Select(journey.State))
            .IsEquivalentTo([WorldNodeState.Cleared, WorldNodeState.Locked, WorldNodeState.Open]);
    }

    [Test]
    public async Task StandingNearAPlaceIsBeingAtIt()
    {
        var journey = new WorldJourney(Map(), Plan(), new WorldProgress());
        await Assert.That(journey.At(new(24, 24))?.Place).IsEqualTo("a");
        await Assert.That(journey.At(new(20, 40))).IsNull();
    }

    [Test]
    public async Task CheckNamesWhatIsWrong()
    {
        var ground = new WorldGround(Meadow(), []);
        await Assert.That(WorldJourney.Check(Map(), Plan(), ground)).IsEmpty();
        await Assert.That(WorldJourney.Check(Map(), null, ground).Single()).Contains("no layout graph");
        await Assert.That(WorldJourney.Check(Map("nowhere"), Plan(), ground).Single()).Contains("nowhere");
        var cut = new WorldGround(Meadow(bridge: false), []);
        await Assert.That(WorldJourney.Check(Map(), Plan(), cut).Single()).Contains("no way on foot to 'c'");
        var circle = Map("c");
        circle.Nodes[2].Needs = ["b"];
        await Assert.That(WorldJourney.Check(circle, Plan(), ground).Count).IsEqualTo(2);
    }

    [Test]
    public async Task WalkGoesStraightOverOpenLandAndRoundByTheBridge()
    {
        var ground = new WorldGround(Meadow(), []);
        await Assert.That(ground.Way(new(20, 20), new(30, 70)).Count).IsEqualTo(2);
        var over = ground.Way(new(20, 20), new(80, 20));
        await Assert.That(over[^1]).IsEqualTo(new Vector2(80, 20));
        await Assert.That(over.Max(p => p.Y)).IsGreaterThan(77f);
    }

    [Test]
    public async Task WalkToTheWaterEndsOnTheBank()
    {
        var end = new WorldGround(Meadow(bridge: false), []).Way(new(20, 20), new(50, 20))[^1];
        await Assert.That(end.X).IsGreaterThan(40f).And.IsLessThan(45f);
        await Assert.That(end.Y).IsEqualTo(20f);
    }

    [Test]
    public async Task StepsSlideAlongTheWaterAndNeverEnterIt()
    {
        var ground = new WorldGround(Meadow(bridge: false), []);
        var at = new Vector2(40, 20);
        for (int i = 0; i < 100; i++)
        {
            at = ground.Step(at, new Vector2(1f, 0.6f), 5f);
            await Assert.That(ground.Walkable(at)).IsTrue();
        }
        await Assert.That(at.X).IsLessThan(45f);
        await Assert.That(at.Y).IsGreaterThan(80f);
    }

    [Test]
    public async Task BridgeIsStoodOnAndBuildingsAreNotWalkedThrough()
    {
        var house = new PlacementDefinition { Cell = [10, 10], Cells = [3, 3] };
        var ground = new WorldGround(Meadow(), [house]);
        await Assert.That(ground.Stand(new(50.3f, 80.4f)).Y).IsEqualTo(2.5f);
        await Assert.That(ground.Walkable(new(23, 23))).IsFalse();
        await Assert.That(ground.Way(new(10, 23), new(40, 23)).Count).IsGreaterThan(2);
    }

    /// <summary>Every world in data/worlds can be played to its end on foot, and its levels exist.</summary>
    [Test]
    public async Task WorldsCanBePlayedToTheEnd()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "data", "worlds"), "*.json"))
        {
            var map = Load<WorldMapDefinition>($"worlds/{Path.GetFileName(file)}");
            var level = Load<LevelDefinition>($"levels/{map.Level}.json");
            var result = LevelGenerator.Generate(level, Load<LayoutDefinition>($"layouts/{level.Layout}.json"),
                Load<PaletteDefinition>($"palettes/{level.Palette}.json"), []);
            await Assert.That(WorldJourney.Check(map, result.World.Plan, new WorldGround(result.World, result.Placements))).IsEmpty();
            foreach (var node in map.Nodes)
                await Assert.That(File.Exists(Path.Combine(AppContext.BaseDirectory, "data", "levels", $"{node.Level}.json"))).IsTrue();
        }
    }
}
