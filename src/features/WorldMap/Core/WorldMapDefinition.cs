namespace Terrain;

/// <summary>A world map (data/worlds/*.json): a level to walk, with a level behind some of its layout graph's places.</summary>
public sealed class WorldMapDefinition
{
    public string Id { get; set; } = "";
    /// <summary>The level the map is drawn on; its layout needs a graph.</summary>
    public string Level { get; set; } = "";
    /// <summary>The place a new journey starts at.</summary>
    public string Start { get; set; } = "";
    public List<WorldNodeDefinition> Nodes { get; set; } = [];
}

/// <summary>A level on the map, standing at one of the graph's places.</summary>
public sealed class WorldNodeDefinition
{
    public string Place { get; set; } = "";
    public string Name { get; set; } = "";
    public string Level { get; set; } = "";
    /// <summary>Places to clear before this one opens.</summary>
    public List<string> Needs { get; set; } = [];
}

/// <summary>How far a journey has come. The game that shows the map keeps it, in its save.</summary>
public sealed class WorldProgress
{
    /// <summary>Where the traveller stands, metres on the map (x, z); empty before the first visit.</summary>
    public float[] At { get; set; } = [];
    public HashSet<string> Cleared { get; set; } = [];
}

public enum WorldNodeState { Locked, Open, Cleared }
