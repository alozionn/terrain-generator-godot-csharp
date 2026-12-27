using System.Numerics;

namespace Terrain.Tests;

public class WorldMapTests
{
    static T Load<T>(string path) where T : new() =>
        LevelJson.Deserialize<T>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", path)));

    /// <summary>a - b - c in a row with a long way round from a to c, and d past c.</summary>
    static GraphPlan Plan()
    {
        var plan = new GraphPlan();
        foreach (var (id, x) in new[] { ("a", 0f), ("b", 10f), ("c", 20f), ("d", 30f) })
            plan.Places.Add(new PlannedPlace { Id = id, Centre = new Vector2(x, 0f) });
        Road(plan, "a", "b", new(0, 0), new(10, 0));
        // WHY: authored the other way round, so the route has to turn it
        Road(plan, "c", "b", new(20, 0), new(10, 0));
        Road(plan, "a", "c", new(0, 0), new(10, 40), new(20, 0));
        Road(plan, "c", "d", new(20, 0), new(30, 0));
        return plan;
    }

    static void Road(GraphPlan plan, string from, string to, params Vector2[] points)
    {
        var path = new PlannedPath { From = from, To = to, Road = 3f };
        path.Points.AddRange(points);
        plan.Paths.Add(path);
    }

    static WorldMapDefinition Map(params string[] needsOfB) => new()
    {
        Id = "test", Level = "x", Start = "a",
        Nodes =
        [
            new() { Place = "a" }, new() { Place = "b", Needs = [.. needsOfB] },
            new() { Place = "c", Needs = ["a"] }, new() { Place = "d", Needs = ["c"] },
        ],
    };

    [Test]
    public async Task PlacesOpenAsTheirNeedsAreCleared()
    {
        var map = Map();
        var journey = new WorldJourney(map, Plan(), new WorldProgress { At = "a" });
        await Assert.That(map.Nodes.Select(journey.State))
            .IsEquivalentTo([WorldNodeState.Open, WorldNodeState.Open, WorldNodeState.Locked, WorldNodeState.Locked]);
        journey.Progress.Cleared.Add("a");
        await Assert.That(map.Nodes.Select(journey.State))
            .IsEquivalentTo([WorldNodeState.Cleared, WorldNodeState.Open, WorldNodeState.Open, WorldNodeState.Locked]);
    }

    [Test]
    public async Task RouteIsTheShortestAndRunsFromHereToThere()
    {
        var journey = new WorldJourney(Map(), Plan(), new WorldProgress { At = "a", Cleared = ["a"] });
        var way = journey.Route("c");
        await Assert.That(way[0]).IsEqualTo(new Vector2(0, 0));
        await Assert.That(way[^1]).IsEqualTo(new Vector2(20, 0));
        await Assert.That(way.TrueForAll(p => p.Y == 0f)).IsTrue();
        await Assert.That(journey.Route("a")).IsEmpty();
    }

    [Test]
    public async Task LockedPlacesBlockTheWay()
    {
        var journey = new WorldJourney(Map("d"), Plan(), new WorldProgress { At = "a", Cleared = ["a"] });
        await Assert.That(journey.Route("b")).IsNull();
        await Assert.That(journey.Route("c").Exists(p => p.Y == 40f)).IsTrue();
    }

    [Test]
    public async Task CheckNamesWhatIsWrong()
    {
        await Assert.That(WorldJourney.Check(Map(), Plan())).IsEmpty();
        await Assert.That(WorldJourney.Check(Map(), null).Single()).Contains("no layout graph");
        await Assert.That(WorldJourney.Check(Map("nowhere"), Plan()).Single()).Contains("nowhere");
        var circle = Map("c");
        circle.Nodes[2].Needs = ["b"];
        await Assert.That(WorldJourney.Check(circle, Plan()).Count).IsEqualTo(3);
    }

    [Test]
    public async Task DirectionPicksThePlaceAhead()
    {
        (string, Vector2)[] spots = [("near", new(50, 10)), ("far", new(200, 0)), ("up", new(5, -80)), ("behind", new(-20, 0))];
        await Assert.That(WorldJourney.Toward(Vector2.Zero, Vector2.UnitX, spots)).IsEqualTo("near");
        await Assert.That(WorldJourney.Toward(Vector2.Zero, -Vector2.UnitY, spots)).IsEqualTo("up");
        await Assert.That(WorldJourney.Toward(Vector2.Zero, Vector2.UnitY, spots)).IsNull();
    }

    /// <summary>Every world in data/worlds can be played to its end, and none of its trails goes through water.</summary>
    [Test]
    public async Task WorldsCanBePlayedToTheEndOnDryFeet()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "data", "worlds"), "*.json"))
        {
            var map = Load<WorldMapDefinition>($"worlds/{Path.GetFileName(file)}");
            var level = Load<LevelDefinition>($"levels/{map.Level}.json");
            var w = LevelGenerator.Generate(level, Load<LayoutDefinition>($"layouts/{level.Layout}.json"),
                Load<PaletteDefinition>($"palettes/{level.Palette}.json"), []).World;
            await Assert.That(WorldJourney.Check(map, w.Plan)).IsEmpty();
            var progress = new WorldProgress { At = map.Start, Cleared = [.. map.Nodes.Select(n => n.Place)] };
            foreach (var node in map.Nodes)
            {
                await Assert.That(File.Exists(Path.Combine(AppContext.BaseDirectory, "data", "levels", $"{node.Level}.json"))).IsTrue();
                if (node.Place == map.Start) continue;
                var trail = new WorldTrail(w, new WorldJourney(map, w.Plan, progress).Route(node.Place));
                await Assert.That(trail.Steps.Min(s => s.Y)).IsGreaterThan(0.5f);
                await Assert.That(trail.Steps.Zip(trail.Steps.Skip(1), (a, b) => MathF.Abs(a.Y - b.Y)).Max()).IsLessThan(0.8f);
            }
        }
    }
}
