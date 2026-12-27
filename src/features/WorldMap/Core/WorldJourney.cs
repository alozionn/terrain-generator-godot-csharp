using System.Numerics;

namespace Terrain;

/// <summary>The rules of a world map: which places are open, and which one the traveller stands at.</summary>
public sealed class WorldJourney(WorldMapDefinition map, GraphPlan plan, WorldProgress progress)
{
    /// <summary>Metres from a place's middle where its level can be entered.</summary>
    public const float Doorstep = 9f;

    public WorldProgress Progress { get; } = progress;

    /// <summary>What keeps a definition from working on this map; empty when it does.</summary>
    public static List<string> Check(WorldMapDefinition map, GraphPlan? plan, WorldGround? ground)
    {
        if (plan == null || ground == null) return [$"world '{map.Id}': level '{map.Level}' has no layout graph for its places"];
        var issues = new List<string>();
        foreach (var node in map.Nodes)
        {
            if (plan.Place(node.Place) == null) issues.Add($"world '{map.Id}': no place '{node.Place}' in its layout");
            foreach (var need in node.Needs.Where(n => !map.Nodes.Exists(o => o.Place == n)))
                issues.Add($"world '{map.Id}': '{node.Place}' needs '{need}', which has no level to clear");
        }
        if (!map.Nodes.Exists(n => n.Place == map.Start)) issues.Add($"world '{map.Id}': starts at '{map.Start}', which has no level");
        if (issues.Count > 0) return issues;
        var start = plan.Place(map.Start).Centre;
        foreach (var node in map.Nodes)
            if (Vector2.Distance(ground.Way(start, plan.Place(node.Place).Centre)[^1], plan.Place(node.Place).Centre) > Doorstep)
                issues.Add($"world '{map.Id}': no way on foot to '{node.Place}'");
        // WHY: clears whatever is open until nothing new opens: what is left can never be played
        var journey = new WorldJourney(map, plan, new WorldProgress());
        while (map.Nodes.Find(n => journey.State(n) == WorldNodeState.Open) is { } next) journey.Progress.Cleared.Add(next.Place);
        issues.AddRange(map.Nodes.Where(n => journey.State(n) != WorldNodeState.Cleared)
            .Select(n => $"world '{map.Id}': '{n.Place}' never opens"));
        return issues;
    }

    public WorldNodeState State(WorldNodeDefinition node) =>
        Progress.Cleared.Contains(node.Place) ? WorldNodeState.Cleared
            : node.Needs.TrueForAll(Progress.Cleared.Contains) ? WorldNodeState.Open : WorldNodeState.Locked;

    /// <summary>The place whose doorstep this point is on, or null.</summary>
    public WorldNodeDefinition? At(Vector2 point)
    {
        WorldNodeDefinition? nearest = null;
        float least = Doorstep;
        foreach (var node in map.Nodes)
            if (Vector2.Distance(plan.Place(node.Place).Centre, point) is var d && d <= least) (nearest, least) = (node, d);
        return nearest;
    }
}
