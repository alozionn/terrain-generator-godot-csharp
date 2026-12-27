#nullable disable
using System.Numerics;

namespace Terrain;

public sealed class GenerationResult
{
    public WorldData World { get; init; }
    /// <summary>Rule failures; empty when the level came out as authored.</summary>
    public IReadOnlyList<string> Issues { get; init; }
    /// <summary>
    /// The level's zones followed by the boards its layout graph laid out; indices match
    /// <see cref="WorldData.CellZone"/>.
    /// </summary>
    public IReadOnlyList<ZoneDefinition> Zones { get; init; }
    /// <summary>The level's placements followed by its layout graph's set pieces.</summary>
    public IReadOnlyList<PlacementDefinition> Placements { get; init; }
}

/// <summary>
/// Runs the stages in order: Shape → Stamps → [Graph] → Detail → Relief → Erosion → [Graph settle] → Rivers → Zones →
/// Bands → Climate → Regions → Biomes → [Graph biomes] → Surround → Constraints. The graph stages run for a layout with a
/// graph: it is laid out for the seed (its stamps turn with it), shapes floors and walls, and adds its boards and set pieces to the
/// level's own zones and placements. Every stage has its own seed derived from the level seed, so tuning or rerolling one never
/// changes another.
/// </summary>
public static class LevelGenerator
{
    /// <param name="foliageSets">The level's foliage sets; regional ones (with a climate) are assigned to regions
    /// here.</param>
    public static GenerationResult Generate(LevelDefinition level, LayoutDefinition layout, PaletteDefinition palette,
        IReadOnlyList<FoliageSetDefinition> foliageSets = null)
    {
        string[] problems = [.. LevelJson.Check(level), .. LevelJson.Check(layout)];
        if (problems.Length > 0) throw new ArgumentException("Level is not usable: " + string.Join("; ", problems));

        int samplesPerCell = (int)MathF.Round(level.CellSize / level.SampleSpacing);
        // WHY: round the map to whole cells so every sample belongs to a cell
        int cells = Math.Max(1, (int)MathF.Round(level.Size / level.CellSize));
        var world = new WorldData(cells * samplesPerCell + 1, level.SampleSpacing, samplesPerCell);

        var graph = layout.Graph is { Places.Count: > 0 } g ? g : null;
        uint graphSeed = Seeds.Derive(level.Seed, "graph");
        var stamps = layout.Stamps;
        var (turns, mirrored) = graph == null ? (0, false) : GraphPlanner.Orientation(graph.Orient, graphSeed);
        world.Rivers = RiverStage.Plot(world.Size, layout.Rivers, turns, mirrored, Seeds.Derive(level.Seed, "rivers"));
        if (graph != null)
        {
            // WHY: the stamps belong to the authored plan, so they turn and mirror with it
            stamps = stamps.Select(s =>
            {
                var at = GraphPlanner.Turn(new Vector2(s.At[0], s.At[1]), turns, mirrored);
                return new StampDefinition { Type = s.Type, At = [at.X, at.Y], Radius = s.Radius, Height = s.Height };
            }).ToList();
        }

        ShapeStage.Run(world, layout.Falloff, Seeds.Derive(level.Seed, "shape"));
        StampStage.Run(world, stamps, Seeds.Derive(level.Seed, "stamps"));
        if (graph != null)
        {
            world.Plan = GraphPlanner.Plan(world, graph, graphSeed);
            GraphStage.Shape(world, world.Plan, layout.Falloff.LandHeight, Seeds.Derive(level.Seed, "graph-shape"));
        }
        DetailStage.Run(world, layout.Detail, Seeds.Derive(level.Seed, "detail"));
        ReliefStage.Run(world, layout.Relief, Seeds.Derive(level.Seed, "relief"));
        ErosionStage.Run(world, layout.Erosion, Seeds.Derive(level.Seed, "erosion"));
        if (world.Plan != null) GraphStage.Settle(world, world.Plan);
        var issues = new List<string>();
        var bridges = RiverStage.Run(world, issues);
        var zones = world.Plan == null ? level.Zones : level.Zones.Concat(world.Plan.Zones).ToList();
        var placements = world.Plan == null ? level.Placements
            : level.Placements.Concat(world.Plan.Placements).Concat(bridges).ToList();
        ZoneStage.Run(world, zones, Seeds.Derive(level.Seed, "zones"));
        BandStage.Run(world, palette);
        ClimateStage.Run(world, level.Climate, Seeds.Derive(level.Seed, "climate"));
        RegionStage.Run(world, level.Regions, Seeds.Derive(level.Seed, "regions"));
        BiomeStage.Run(world, foliageSets ?? [], Seeds.Derive(level.Seed, "biomes"));
        world.Surround = SurroundStage.Run(world, layout.Surround, palette, level.Seed);
        if (world.Plan != null)
        {
            issues.AddRange(world.Plan.Problems);
            GraphStage.PinBiomes(world, world.Plan, issues);
        }
        issues.AddRange(ConstraintStage.Run(world, zones, placements));
        if (world.Plan != null)
        {
            var entrance = world.Plan.Places.Find(p => p.Role == PlaceRole.Entrance);
            var exit = world.Plan.Places.Find(p => p.Role == PlaceRole.Exit);
            if (entrance != null && exit != null && !GraphStage.Reachable(world, entrance.Centre, exit.Centre))
                issues.Add($"graph: can't walk from '{entrance.Id}' to '{exit.Id}' over open ground");
        }

        return new GenerationResult { World = world, Issues = issues, Zones = zones, Placements = placements };
    }
}
