#nullable disable
namespace Terrain;

/// <summary>
/// A layout's flow, authored like a Path of Exile zone: named places (an entrance, an exit, a board, landmarks) joined
/// by paths, side pockets that branch off the main route, and walls between them. The topology is fixed; each seed
/// turns or mirrors the whole plan, moves the places within their jitter, wanders the paths and picks the pockets.
/// The plan then sets the heights (open floors between raised walls), roads, boards, biomes and placements; see
/// GraphPlanner and GraphStage.
/// </summary>
public sealed class GraphDefinition
{
    /// <summary>
    /// What the zone is meant to be, for whoever edits it next (the layout editor keeps notes, JSON comments are lost
    /// when it saves).
    /// </summary>
    public string Note { get; set; } = "";
    /// <summary>How the whole plan may turn per seed (the layout's stamps turn with it).</summary>
    public GraphOrient Orient { get; set; } = GraphOrient.Fixed;
    public List<PlaceDefinition> Places { get; set; } = [];
    public List<PathDefinition> Paths { get; set; } = [];
    public PocketsDefinition Pockets { get; set; } = new();
    public WallsDefinition Walls { get; set; } = new();
    /// <summary>Steepest climb a path may have, rise over run along it; steeper plans are reported.</summary>
    public float MaxGrade { get; set; } = 0.12f;
    /// <summary>Plans tried per seed before settling for the one with the fewest problems.</summary>
    public int Attempts { get; set; } = 24;

    public PlaceDefinition Place(string id) => Places.Find(p => p.Id == id);

    /// <summary>The first free id of the form prefix, prefix2, prefix3…</summary>
    public string FreeId(string prefix)
    {
        string id = prefix;
        for (int k = 2; Place(id) != null; k++) id = prefix + k;
        return id;
    }

    /// <summary>Renames a place and the paths that name it; false when the new id is empty or taken.</summary>
    public bool RenamePlace(string from, string to)
    {
        if (string.IsNullOrWhiteSpace(to) || Place(to) != null || Place(from) is not { } place) return false;
        place.Id = to;
        foreach (var path in Paths)
        {
            if (path.From == from) path.From = to;
            if (path.To == from) path.To = to;
        }
        return true;
    }

    /// <summary>Removes a place and every path to or from it.</summary>
    public void RemovePlace(string id)
    {
        Places.RemoveAll(p => p.Id == id);
        Paths.RemoveAll(p => p.From == id || p.To == id);
    }
}

/// <summary>
/// fixed: as authored; flip: mirrored left-right or not; any: four quarter turns, each mirrored or not.
/// </summary>
public enum GraphOrient { Fixed, Flip, Any }

public enum PlaceRole { Clearing, Entrance, Exit, Board, Landmark, Pocket }

/// <summary>
/// Which way a place's placements point: the plan's own axes, out along its first path, or out to sea.
/// </summary>
public enum PlaceFacing { Plan, Path, Sea }

/// <summary>
/// A place on the plan: open ground of a radius at a floor height, with a role and optional contents.
/// </summary>
public sealed class PlaceDefinition
{
    public string Id { get; set; } = "";
    public PlaceRole Role { get; set; } = PlaceRole.Clearing;
    public string Note { get; set; } = "";
    /// <summary>Centre as a fraction of the map (x, z), 0..1, before the plan is turned.</summary>
    public float[] At { get; set; } = [0.5f, 0.5f];
    /// <summary>How far the centre may move per seed, as a fraction of the map size.</summary>
    public float Jitter { get; set; } = 0.04f;
    /// <summary>Radius of the open ground, metres.</summary>
    public float Radius { get; set; } = 10f;
    /// <summary>Floor height, metres (0 = sea level).</summary>
    public float Height { get; set; } = 1.2f;
    /// <summary>
    /// On the coast: slid outward from the map centre until it meets the sea, faces the sea, and measures its
    /// placements from the coast point (x out to sea).
    /// </summary>
    public bool Shore { get; set; }
    /// <summary>Which way the placements point; shore places always face the sea.</summary>
    public PlaceFacing Facing { get; set; } = PlaceFacing.Plan;
    /// <summary>
    /// Regional foliage set the region under this place takes, whatever its climate; empty keeps the region's pick.
    /// </summary>
    public string Biome { get; set; } = "";
    /// <summary>
    /// A playable board here: any zone fields; its origin is centred on the place and its id defaults to the place's.
    /// </summary>
    public ZoneDefinition Board { get; set; }
    /// <summary>
    /// Set pieces. Each placement's <see cref="PlacementDefinition.Offset"/> is metres from the place's centre (or
    /// coast point) in its frame: x along its facing, z to the side. Rotation is relative to the facing. Places without
    /// a board make their placements decor.
    /// </summary>
    public List<PlacementDefinition> Placements { get; set; } = [];
}

/// <summary>
/// A path between two places: an open corridor, optionally with a road down its middle, optionally split in two.
/// </summary>
public sealed class PathDefinition
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Note { get; set; } = "";
    /// <summary>Width of the open corridor, metres.</summary>
    public float Width { get; set; } = 10f;
    /// <summary>
    /// Width of the trodden road down its middle, metres; 0 for none. Roads must join the entrance's roads (or one
    /// another): a road that doesn't is reported and left out.
    /// </summary>
    public float Road { get; set; } = 3f;
    /// <summary>How far the path wanders off the straight line, as a fraction of its length.</summary>
    public float Wander { get; set; } = 0.15f;
    /// <summary>
    /// Above 0: two routes instead of one, bowing out to either side by this fraction of the length, with a wall
    /// between them (a loop, as in Dormans' cyclic generation).
    /// </summary>
    public float Loop { get; set; }
}

/// <summary>
/// Side areas branching off the main route (entrance to exit), each with contents from a weighted pool.
/// </summary>
public sealed class PocketsDefinition
{
    /// <summary>[min, max] pockets; pockets that find no room are skipped.</summary>
    public int[] Count { get; set; } = [0, 0];
    /// <summary>[min, max] metres from the main route to the pocket's centre.</summary>
    public float[] Reach { get; set; } = [18f, 26f];
    /// <summary>[min, max] radius of the pocket's open ground, metres.</summary>
    public float[] Radius { get; set; } = [6f, 8f];
    /// <summary>
    /// [min, max] floor height relative to where it leaves the route, metres (raised terraces, sunken hollows).
    /// </summary>
    public float[] Rise { get; set; } = [0f, 1f];
    /// <summary>Corridor width of the spur that leads in, metres.</summary>
    public float Width { get; set; } = 6f;
    /// <summary>Road width on the spur, metres; 0 for none. Only a spur off a path with a road gets one.</summary>
    public float Road { get; set; }
    public float Wander { get; set; } = 0.2f;
    public List<PocketContentDefinition> Contents { get; set; } = [];
}

/// <summary>
/// One thing a pocket can hold: a biome, set pieces, or both. Placements are measured from the pocket's centre, x away
/// from the route.
/// </summary>
public sealed class PocketContentDefinition
{
    public string Id { get; set; } = "";
    public string Note { get; set; } = "";
    public float Weight { get; set; } = 1f;
    public string Biome { get; set; } = "";
    public List<PlacementDefinition> Placements { get; set; } = [];
}

/// <summary>The ground that is not on the plan: it rises into walls beside the open floor.</summary>
public sealed class WallsDefinition
{
    /// <summary>How high walls rise above the floor beside them, metres.</summary>
    public float Height { get; set; } = 5f;
    /// <summary>Metres over which a wall rises from the open floor's edge to full height.</summary>
    public float Width { get; set; } = 12f;
    /// <summary>Metres the open ground's outline wanders in and out (never across a road).</summary>
    public float Ragged { get; set; } = 3f;
    /// <summary>0..1: how much the wall height varies (low saddles, high knolls).</summary>
    public float Noise { get; set; } = 0.4f;
    /// <summary>
    /// 0..1: how much of the detail noise and erosion the open floor keeps after settling; roads keep half that.
    /// </summary>
    public float FloorDetail { get; set; } = 0.35f;
    /// <summary>
    /// 0..1: share of the species that keep off the board (trees, bushes, rocks) that still grow on open ground,
    /// easing back to all of them half a wall width into a wall, so the way through stays open. Species with a wall
    /// or road edge rule are left alone: they say where they go themselves.
    /// </summary>
    public float OpenDecor { get; set; } = 0.25f;
}
