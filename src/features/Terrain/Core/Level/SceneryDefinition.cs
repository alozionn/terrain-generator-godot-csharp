namespace Terrain;

/// <summary>
/// Water running through a layout at sea level: a bed carved along a line, with a bridge wherever a road crosses it.
/// </summary>
public sealed class RiverDefinition
{
    public string Id { get; set; } = "";
    /// <summary>The course as map fractions (x, z), rounded into curves. Past 0..1 it runs off the map.</summary>
    public float[][] Points { get; set; } = [];
    /// <summary>Metres of water, bank to bank.</summary>
    public float Width { get; set; } = 6f;
    public float Depth { get; set; } = 1.2f;
    /// <summary>Metres over which low ground beside it slopes down to the water; up to three times that under hills.</summary>
    public float Bank { get; set; } = 8f;
    /// <summary>Metres the course wanders off its line.</summary>
    public float Wander { get; set; } = 4f;
    /// <summary>
    /// The model across it at each road: its length along +x, its deck at y = 0, plus "elevation". Null leaves a gap.
    /// </summary>
    public PlacementDefinition? Bridge { get; set; }
}

/// <summary>
/// Land beyond the map, for a layout that is not an island: a coarse ring of hills that carries the map's edge on.
/// </summary>
public sealed class SurroundDefinition
{
    /// <summary>Metres of land past each edge of the map; 0 for none.</summary>
    public float Reach { get; set; }
    /// <summary>Metres between its height samples.</summary>
    public float Spacing { get; set; } = 8f;
    /// <summary>Height its hills reach, metres above sea level.</summary>
    public float Hills { get; set; } = 26f;
    /// <summary>Hills per metre.</summary>
    public float Frequency { get; set; } = 0.006f;
    /// <summary>Metres past the edge over which the map's own heights give way to the hills.</summary>
    public float Blend { get; set; } = 90f;
    /// <summary>Foliage sets that grow out there; it is all wall (<see cref="WorldData.Wall"/> 1) to their rules.</summary>
    public List<string> Foliage { get; set; } = [];
    /// <summary>Metres past the edge that plants are drawn, thinning out over the last half.</summary>
    public float FoliageReach { get; set; } = 120f;
    /// <summary>
    /// Metres the ground rises to where the plants thin out: past them it stands in for their crowns.
    /// </summary>
    public float Canopy { get; set; }
}
