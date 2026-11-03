#nullable disable
using System.Collections.Generic;
using System.Numerics;
using Terrain.Core.Level;

namespace Terrain.Core.World;

/// <summary>
/// A layout graph as it was laid out for one seed: where each place ended up, the routes the paths took, the pockets
/// that found room, and the zones and placements they turned into. Kept on <see cref="WorldData.Plan"/>, so gameplay
/// can find the entrance, the exit and the pockets. Positions are metres on the map (x, z).
/// </summary>
public sealed class GraphPlan
{
    public List<PlannedPlace> Places { get; } = new();
    /// <summary>One route per path, two for a loop, plus a spur per pocket.</summary>
    public List<PlannedPath> Paths { get; } = new();
    /// <summary>Place ids from the entrance to the exit along the shortest chain of paths; empty without both.</summary>
    public List<string> MainRoute { get; } = new();
    /// <summary>Boards turned into playable zones.</summary>
    public List<ZoneDefinition> Zones { get; } = new();
    /// <summary>Set pieces turned into placements.</summary>
    public List<PlacementDefinition> Placements { get; } = new();
    /// <summary>Rule failures of the chosen attempt (reported as level issues).</summary>
    public List<string> Problems { get; } = new();
    /// <summary>Things worth knowing that are not failures (a pocket that found no room).</summary>
    public List<string> Notes { get; } = new();
    /// <summary>Quarter turns and mirroring applied to the authored plan.</summary>
    public int Turns { get; set; }
    public bool Mirrored { get; set; }
    /// <summary>Which attempt was kept (0 = the first passed).</summary>
    public int Attempt { get; set; }
    public WallsDefinition Walls { get; set; } = new();
    /// <summary>Heights as the graph shaped them, before detail and erosion; the settle pass pulls open ground back toward them, then drops this.</summary>
    internal float[] Surface { get; set; }

    public PlannedPlace Place(string id) => Places.Find(p => p.Id == id);
}

public sealed class PlannedPlace
{
    public string Id { get; init; } = "";
    public PlaceRole Role { get; init; }
    public Vector2 Centre { get; set; }
    public float Radius { get; init; }
    /// <summary>Floor height, metres.</summary>
    public float Height { get; set; }
    /// <summary>Unit direction the place faces (its frame's x); shore places face the sea.</summary>
    public Vector2 Forward { get; set; } = Vector2.UnitX;
    /// <summary>The frame's z: Forward turned a quarter, or the other way when the plan is mirrored.</summary>
    public Vector2 Side { get; set; } = Vector2.UnitY;
    /// <summary>Where offsets are measured from: the centre, or the coast point for shore places.</summary>
    public Vector2 Origin { get; set; }
    public bool Shore { get; init; }
    public string Biome { get; set; } = "";
    /// <summary>Pockets: the content picked from the pool.</summary>
    public string Content { get; set; } = "";
}

/// <summary>A route as a polyline with a floor height per point.</summary>
public sealed class PlannedPath
{
    public string From { get; init; } = "";
    public string To { get; init; } = "";
    public float Width { get; init; }
    /// <summary>Road width, metres; 0 for none (also for a road that would not join the others).</summary>
    public float Road { get; set; }
    /// <summary>Loops: 0 for the first route, 1 for the second.</summary>
    public int Route { get; init; }
    /// <summary>On the main route from the entrance to the exit.</summary>
    public bool Main { get; set; }
    /// <summary>A pocket's way in, from a point on the main route (<see cref="From"/> names the path it leaves).</summary>
    public bool Spur { get; init; }
    public List<Vector2> Points { get; } = new();
    public List<float> Heights { get; } = new();

    public float Length
    {
        get
        {
            float l = 0;
            for (int i = 1; i < Points.Count; i++) l += Vector2.Distance(Points[i - 1], Points[i]);
            return l;
        }
    }
}
