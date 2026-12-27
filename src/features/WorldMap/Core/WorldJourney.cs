using System.Numerics;

namespace Terrain;

/// <summary>
/// The rules of travelling a world map: which places are open, and the way to them over the layout graph's roads.
/// </summary>
public sealed class WorldJourney(WorldMapDefinition map, GraphPlan plan, WorldProgress progress)
{
    public WorldProgress Progress { get; } = progress;

    /// <summary>What keeps a definition from working on this map; empty when it does.</summary>
    public static List<string> Check(WorldMapDefinition map, GraphPlan? plan)
    {
        if (plan == null) return [$"world '{map.Id}': level '{map.Level}' has no layout graph to travel"];
        var issues = new List<string>();
        foreach (var node in map.Nodes)
        {
            if (plan.Place(node.Place) == null) issues.Add($"world '{map.Id}': no place '{node.Place}' in its layout");
            foreach (var need in node.Needs.Where(n => !map.Nodes.Exists(o => o.Place == n)))
                issues.Add($"world '{map.Id}': '{node.Place}' needs '{need}', which has no level to clear");
        }
        if (!map.Nodes.Exists(n => n.Place == map.Start)) issues.Add($"world '{map.Id}': starts at '{map.Start}', which has no level");
        if (issues.Count > 0) return issues;
        // WHY: clears whatever can be reached until nothing new opens: what is left can never be played
        var journey = new WorldJourney(map, plan, new WorldProgress { At = map.Start });
        while (map.Nodes.Find(n => journey.State(n) == WorldNodeState.Open && journey.Route(n.Place) != null) is { } next)
            journey.Progress.Cleared.Add(next.Place);
        issues.AddRange(map.Nodes.Where(n => journey.State(n) != WorldNodeState.Cleared)
            .Select(n => $"world '{map.Id}': '{n.Place}' can never be reached"));
        return issues;
    }

    public WorldNodeState State(WorldNodeDefinition node) =>
        Progress.Cleared.Contains(node.Place) ? WorldNodeState.Cleared
            : node.Needs.TrueForAll(Progress.Cleared.Contains) ? WorldNodeState.Open : WorldNodeState.Locked;

    /// <summary>
    /// The shortest way over the roads from where the traveller stands, as metres on the map; a locked place blocks it.
    /// Null when there is none.
    /// </summary>
    public List<Vector2>? Route(string to)
    {
        if (plan.Place(Progress.At) is not { } start || plan.Place(to) == null || Shut(to)) return null;
        var distance = new Dictionary<string, float> { [start.Id] = 0f };
        var came = new Dictionary<string, PlannedPath>();
        var open = new PriorityQueue<string, float>([(start.Id, 0f)]);
        while (open.TryDequeue(out var here, out float walked))
        {
            if (here == to) return Join(came, start.Id, to);
            if (walked > distance[here]) continue;
            foreach (var path in plan.Paths)
            {
                if (path.Spur || (path.From != here && path.To != here)) continue;
                string next = path.From == here ? path.To : path.From;
                float total = walked + path.Length;
                if (Shut(next) || total >= distance.GetValueOrDefault(next, float.MaxValue)) continue;
                distance[next] = total;
                came[next] = path;
                open.Enqueue(next, total);
            }
        }
        return null;
    }

    bool Shut(string place) => map.Nodes.Find(n => n.Place == place) is { } node && State(node) == WorldNodeState.Locked;

    static List<Vector2> Join(Dictionary<string, PlannedPath> came, string from, string to)
    {
        var way = new List<Vector2>();
        for (string here = to; here != from;)
        {
            var path = came[here];
            // WHY: collected backwards, from the far end
            way.AddRange(path.To == here ? path.Points.AsEnumerable().Reverse() : path.Points);
            here = path.To == here ? path.From : path.To;
        }
        way.Reverse();
        return way;
    }

    /// <summary>
    /// The place to pick next when a direction is pressed: near and in line with it. Null when nothing lies that way.
    /// </summary>
    /// <param name="spots">Places as they lie on the screen.</param>
    public static string? Toward(Vector2 from, Vector2 direction, IEnumerable<(string Place, Vector2 At)> spots)
    {
        string? best = null;
        float least = float.MaxValue;
        foreach (var (place, at) in spots)
        {
            var d = at - from;
            float ahead = Vector2.Dot(d, direction), aside = MathF.Abs(d.X * direction.Y - d.Y * direction.X);
            // WHY: a sixty degree cone each way; being off to the side counts double, so a line of places is followed
            if (ahead <= 1f || aside > ahead * 1.75f || ahead + aside * 2f >= least) continue;
            (best, least) = (place, ahead + aside * 2f);
        }
        return best;
    }
}
