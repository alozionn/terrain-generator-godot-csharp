#nullable disable
namespace Terrain;

/// <summary>
/// One level: seed, map size, which layout and palette it uses, and its playable zones. Lengths in metres, cells in
/// cell units.
/// </summary>
public sealed class LevelDefinition
{
    public int Version { get; set; } = 1;
    public string Id { get; set; } = "";
    public uint Seed { get; set; } = 1;
    public string Layout { get; set; } = "";
    public string Palette { get; set; } = "";
    /// <summary>Map edge length in metres (square map).</summary>
    public float Size { get; set; } = 200f;
    public float SampleSpacing { get; set; } = 1f;
    public float CellSize { get; set; } = 2f;
    public List<ZoneDefinition> Zones { get; set; } = [];
    /// <summary>Foliage set ids (data/foliage/sets/*.json), placed in order.</summary>
    public List<string> Foliage { get; set; } = [];
    /// <summary>Pre-placed buildings and props.</summary>
    public List<PlacementDefinition> Placements { get; set; } = [];
    /// <summary>
    /// Ocean preset id (data/ocean_{id}.json); empty keeps the scene's. The terrain does not read it; the demo does.
    /// </summary>
    public string Ocean { get; set; } = "";
    /// <summary>Lighting preset id (data/lighting/*.json): sun, sky and fog. Empty uses "default".</summary>
    public string Lighting { get; set; } = "";
    /// <summary>
    /// Painted cloud map id (data/cloudmaps/*.json): the level's cloud layer, kept apart from its ground. The terrain
    /// does not read it; the sky does. Empty leaves the sky preset's clouds everywhere.
    /// </summary>
    public string CloudMap { get; set; } = "";
    /// <summary>Temperature and moisture over the map; regional foliage sets pick their regions by them.</summary>
    public ClimateDefinition Climate { get; set; } = new();
    public RegionsDefinition Regions { get; set; } = new();
    /// <summary>
    /// Foliage placed by hand, before any species: a level's hero trees, rock groups and flower drifts. They draw,
    /// sway and cast baked shadows like scattered foliage, and the species grow around them.
    /// </summary>
    public List<InstanceDefinition> Instances { get; set; } = [];
}

/// <summary>One hand-placed foliage instance (a mesh from data/foliage/meshes.json) standing on the ground.</summary>
public sealed class InstanceDefinition
{
    public string Mesh { get; set; } = "";
    /// <summary>Position in metres (x, z).</summary>
    public float[] At { get; set; } = [0f, 0f];
    public float Scale { get; set; } = 1f;
    /// <summary>Degrees around Y.</summary>
    public float Yaw { get; set; }
    /// <summary>Lean in degrees (about x, about z), applied after the yaw.</summary>
    public float[] Tilt { get; set; } = [0f, 0f];
    /// <summary>Metres sunk into the ground (rocks bedded in); negative lifts.</summary>
    public float Sink { get; set; }
    /// <summary>
    /// Radius in metres kept clear of scattered species that claim or respect footprints; 0 claims nothing.
    /// </summary>
    public float Footprint { get; set; }
    /// <summary>Brightness multiplier.</summary>
    public float Tint { get; set; } = 1f;
}

/// <summary>
/// Temperature and moisture, both 0..1 (cold..hot, dry..wet). Temperature: a base, a gradient across the map, cooler
/// with height, plus slow noise. Moisture: a base, wetter near the coast, plus its own noise.
/// </summary>
public sealed class ClimateDefinition
{
    public float Temperature { get; set; } = 0.55f;
    /// <summary>Change from the map's west to east edge (x) and north to south edge (z).</summary>
    public float[] Gradient { get; set; } = [0f, 0f];
    /// <summary>Temperature lost per metre above sea level.</summary>
    public float Lapse { get; set; } = 0.025f;
    public float Moisture { get; set; } = 0.45f;
    /// <summary>Moisture added at the shoreline, fading out over <see cref="CoastReach"/> metres inland.</summary>
    public float Coast { get; set; } = 0.25f;
    public float CoastReach { get; set; } = 30f;
    /// <summary>Roughly ± how far slow noise moves temperature, 0..1.</summary>
    public float Noise { get; set; } = 0.12f;
    /// <summary>Roughly ± how far slow noise moves moisture, 0..1.</summary>
    public float MoistureNoise { get; set; } = 0.25f;
    /// <summary>Noise cycles per metre (both).</summary>
    public float Frequency { get; set; } = 0.012f;
}

/// <summary>Voronoi regions: the land is split into cells, and each region takes one regional foliage set.</summary>
public sealed class RegionsDefinition
{
    /// <summary>Typical distance between region centres, metres.</summary>
    public float Size { get; set; } = 40f;
    /// <summary>Domain warp in metres, so borders wander instead of running straight.</summary>
    public float Warp { get; set; } = 12f;
    /// <summary>Width in metres over which neighbouring regions' foliage interleaves.</summary>
    public float Blend { get; set; } = 6f;
}

/// <summary>A playable rectangle of cells whose ground is pulled into a height window.</summary>
public sealed class ZoneDefinition
{
    public string Id { get; set; } = "";
    /// <summary>Top-left cell (x, z).</summary>
    public int[] Origin { get; set; } = [0, 0];
    /// <summary>Size in cells (x, z).</summary>
    public int[] Cells { get; set; } = [1, 1];
    /// <summary>
    /// Height window (min, max) in metres: the ground is held inside it, and only cells inside it are buildable.
    /// </summary>
    public float[] Height { get; set; } = [1.0f, 1.4f];
    /// <summary>Metres over which the levelling fades back into the surrounding terrain.</summary>
    public float Blend { get; set; } = 8f;
    /// <summary>
    /// 0..1: how strongly the ground is levelled (pulled toward its smoothed self, inside the window).
    /// </summary>
    public float Level { get; set; } = 1f;
    /// <summary>
    /// Metres the terrain is smoothed over before levelling: larger irons out more of its small bumps.
    /// </summary>
    public float Smooth { get; set; } = 6f;
    /// <summary>Steepest buildable cell, as rise over run across the cell (0.25 is about 14 degrees).</summary>
    public float MaxSlope { get; set; } = 0.25f;
    /// <summary>Corner radius in cells.</summary>
    public float Corner { get; set; }
    /// <summary>Metres the area's outline wanders in and out, so it doesn't read as a rectangle.</summary>
    public float Ragged { get; set; }
    /// <summary>
    /// Constraint: at least one cell must border water. A sea zone never lifts water; its cells stop at the shore.
    /// </summary>
    public bool TouchesSea { get; set; }
    /// <summary>Constraint: at least this fraction of the area's cells must come out buildable.</summary>
    public float MinBuildable { get; set; } = 0.5f;
}

/// <summary>
/// A building or prop standing on a footprint of cells. It sits at the lowest ground under the footprint, so its
/// base sinks into any higher ground rather than floating; the terrain is not flattened for it.
/// </summary>
public sealed class PlacementDefinition
{
    public string Id { get; set; } = "";
    /// <summary>res:// scene (.tscn, .glb…).</summary>
    public string Scene { get; set; } = "";
    /// <summary>Top-left cell (x, z).</summary>
    public int[] Cell { get; set; } = [0, 0];
    /// <summary>Footprint in cells (x, z), 1–4 per side.</summary>
    public int[] Cells { get; set; } = [1, 1];
    /// <summary>Degrees around Y.</summary>
    public float Rotation { get; set; }
    /// <summary>
    /// Scale the model uniformly so its widest side fills the footprint; false keeps its authored size.
    /// </summary>
    public bool Fit { get; set; } = true;
    /// <summary>Fraction of the footprint the model fills when fitted.</summary>
    public float Fill { get; set; } = 0.9f;
    /// <summary>
    /// Height in metres for the model's origin, instead of standing its base on the ground: props on the water
    /// (pontoons, boats; 0 is sea level). Such placements need no playable zone.
    /// </summary>
    public float? Elevation { get; set; }
    /// <summary>
    /// Where the model meets the water, for the water renderer (waterline foam, lee, surf). Empty: none.
    /// </summary>
    public List<WaterFootprint> Water { get; set; } = [];
    /// <summary>Stands on decor ground: needs no playable zone (landmarks, ruins, set pieces).</summary>
    public bool Decor { get; set; }
    /// <summary>
    /// Layout graph set pieces only: metres from their place's centre (or coast point) in the place's frame, x along
    /// its facing. The planner turns it into <see cref="Cell"/>; level placements leave it empty.
    /// </summary>
    public float[] Offset { get; set; } = [];
    /// <summary>
    /// Metres (x, z) for the model's origin, in place of a footprint of cells: it stands free of the grid, at its own size
    /// times <see cref="Scale"/>. Empty stands it on its cells.
    /// </summary>
    public float[] At { get; set; } = [];
    public float Scale { get; set; } = 1f;
    /// <summary>A light the model carries; null for none.</summary>
    public LampDefinition Light { get; set; }
}

/// <summary>A light on a placed model (a window, a lantern, a fire), falling off with the square of the distance.</summary>
public sealed class LampDefinition
{
    /// <summary>x, y, z in the model's own units.</summary>
    public float[] At { get; set; } = [0f, 1f, 0f];
    public string Color { get; set; } = "#ffd9a0";
    public float Energy { get; set; } = 1f;
    /// <summary>Metres at which it has faded to nothing.</summary>
    public float Range { get; set; } = 8f;
    /// <summary>Metres across: a larger light's shadows are softer.</summary>
    public float Size { get; set; }
    /// <summary>Casts realtime shadows: costly, for one or two in a level.</summary>
    public bool Shadow { get; set; }
    /// <summary>0..1: how much it flickers, as a fire does.</summary>
    public float Flicker { get; set; }
}

/// <summary>
/// One piece of a placed model's waterline. Position and sizes are in the model's own units (they follow the
/// placement's position, rotation and scale); heights are world metres from sea level.
/// </summary>
public sealed class WaterFootprint
{
    /// <summary>circle (rock, post), box (pier block) or hull (floating, waves run under it).</summary>
    public string Shape { get; set; } = "circle";
    /// <summary>Centre in model x, z.</summary>
    public float[] At { get; set; } = [0f, 0f];
    public float Radius { get; set; } = 0.5f;
    public float Length { get; set; } = 1f;
    public float Beam { get; set; } = 1f;
    /// <summary>Degrees around y, added to the placement's rotation; 0 runs the length along model +x.</summary>
    public float Heading { get; set; }
    public float Top { get; set; } = 1f;
    /// <summary>Hulls: how deep they reach.</summary>
    public float Draft { get; set; } = 1f;
    /// <summary>Slope around a grounded footprint's foot (rock debris).</summary>
    public float Skirt { get; set; }
    /// <summary>
    /// How far (world metres) its foam, surf and swash reach out from the waterline; 0 lets the water decide by size.
    /// </summary>
    public float Reach { get; set; }
}

/// <summary>
/// The authored silhouette: island falloff, height stamps and noise detail, and optionally a graph of places and paths.
/// </summary>
public sealed class LayoutDefinition
{
    public int Version { get; set; } = 1;
    public string Id { get; set; } = "";
    public FalloffDefinition Falloff { get; set; } = new();
    public List<StampDefinition> Stamps { get; set; } = [];
    public DetailDefinition Detail { get; set; } = new();
    /// <summary>Weathered hills and ridges over the authored shape; off unless a height is given.</summary>
    public ReliefDefinition Relief { get; set; } = new();
    /// <summary>Gullies carved down slopes after the detail noise; off unless a strength is given.</summary>
    public ErosionDefinition Erosion { get; set; } = new();
    /// <summary>
    /// Authored flow (places, paths, pockets, walls), laid out anew per seed; null for a layout of stamps only.
    /// </summary>
    public GraphDefinition Graph { get; set; }
    /// <summary>Rivers at sea level, turned with the graph.</summary>
    public List<RiverDefinition> Rivers { get; set; } = [];
    /// <summary>Ground modelled and painted elsewhere, in place of everything above; null generates it.</summary>
    public LandDefinition Land { get; set; }
    /// <summary>Land beyond the map, for a layout without a coast all round; null leaves open sea.</summary>
    public SurroundDefinition Surround { get; set; }
}

/// <summary>Hills and ridges (see ReliefStage): rolling on low ground, broken into spurs and crests on high ground.</summary>
public sealed class ReliefDefinition
{
    /// <summary>Most it lifts high ground, metres; 0 switches it off.</summary>
    public float Height { get; set; }
    /// <summary>Largest hills per metre.</summary>
    public float Frequency { get; set; } = 0.02f;
    public int Octaves { get; set; } = 7;
    /// <summary>How much steep ground loses its finer bumps; 0 is plain noise, rough everywhere.</summary>
    public float Damping { get; set; } = 1f;
    /// <summary>0..1: how much high ground is folded into ridges; low ground always rolls.</summary>
    public float Ridges { get; set; } = 0.6f;
    /// <summary>Share of the height low ground gets.</summary>
    public float Lowland { get; set; } = 0.3f;
    /// <summary>Ground heights between which low ground turns into high ground.</summary>
    public float[] Uplands { get; set; } = [2f, 8f];
    /// <summary>Ground heights between which it fades in from the sea.</summary>
    public float[] Shore { get; set; } = [0.3f, 1.2f];
    /// <summary>Metres its shapes are bent by.</summary>
    public float Warp { get; set; } = 10f;
}

/// <summary>Erosion filter settings (see ErosionStage); names follow runevision's article.</summary>
public sealed class ErosionDefinition
{
    /// <summary>Overall height of the effect in metres; 0 switches erosion off.</summary>
    public float Strength { get; set; }
    /// <summary>
    /// Share of the strength that goes into gully shapes (the rest sharpens peaks and deepens valleys).
    /// </summary>
    public float GullyWeight { get; set; } = 0.5f;
    /// <summary>Coarsest gullies per metre across the slope.</summary>
    public float Frequency { get; set; } = 0.04f;
    public int Octaves { get; set; } = 5;
    /// <summary>Amplitude kept per finer octave.</summary>
    public float Gain { get; set; } = 0.5f;
    /// <summary>Frequency multiplier per octave.</summary>
    public float Lacunarity { get; set; } = 2f;
    /// <summary>How far finer gullies spread from the steepest parts of coarser ones; lower confines them.</summary>
    public float Detail { get; set; } = 1.5f;
    /// <summary>Slope (rise over run) below which there are no gullies, so gentle rolls stay smooth.</summary>
    public float SlopeStart { get; set; } = 0.2f;
    /// <summary>Slope (rise over run) treated as fully steep for the gully mask.</summary>
    public float AssumedSlope { get; set; } = 0.6f;
    /// <summary>
    /// 0..1: how much gully crests are raised (troughs are always carved in full); low keeps ridges rounded.
    /// </summary>
    public float CrestLift { get; set; } = 0.35f;
    /// <summary>Phacelle cell size in wavelengths.</summary>
    public float CellScale { get; set; } = 1f;
    /// <summary>Altitude treated as valley floor (fade target -1); land below it is left alone.</summary>
    public float ValleyHeight { get; set; } = 1f;
    /// <summary>Altitude treated as peak (fade target +1); 0 uses the highest point of the map.</summary>
    public float PeakHeight { get; set; }
}

public enum FalloffKind { Island, None }

public enum IslandShape { Circle, Square }

public sealed class FalloffDefinition
{
    public FalloffKind Kind { get; set; } = FalloffKind.Island;
    /// <summary>Outline of the island: a circle, or a square with rounded corners.</summary>
    public IslandShape Shape { get; set; } = IslandShape.Circle;
    /// <summary>Square only: corner radius, as a fraction of the map size.</summary>
    public float Corner { get; set; } = 0.06f;
    /// <summary>Coast distance from the centre (half the side for a square), as a fraction of the map size.</summary>
    public float Radius { get; set; } = 0.38f;
    /// <summary>Width of the land-to-sea slope, as a fraction of the map size.</summary>
    public float Edge { get; set; } = 0.08f;
    /// <summary>How much the coastline wobbles, as a fraction of the map size.</summary>
    public float CoastNoise { get; set; } = 0.06f;
    public float LandHeight { get; set; } = 1.2f;
    public float SeaDepth { get; set; } = -6f;
    /// <summary>
    /// Sea bed at the map border: past the coast the shelf drops to it, so the water deepens out to open sea.
    /// </summary>
    public float OpenSeaDepth { get; set; } = -30f;
    /// <summary>
    /// How far past the coast the shelf reaches open-sea depth, as a fraction of the map size; 0 = at the map border.
    /// </summary>
    public float Shelf { get; set; }
}

public enum StampKind { Mountain, Hill, Plateau, Valley, Cove }

public sealed class StampDefinition
{
    public StampKind Type { get; set; } = StampKind.Hill;
    /// <summary>Centre as a fraction of the map (x, z), 0..1.</summary>
    public float[] At { get; set; } = [0.5f, 0.5f];
    public float Radius { get; set; } = 20f;
    /// <summary>Peak height (mountain, hill, plateau) or depth (valley, cove) in metres.</summary>
    public float Height { get; set; } = 5f;
}

public sealed class DetailDefinition
{
    public float Amplitude { get; set; } = 1.5f;
    public float Frequency { get; set; } = 0.02f;
    public int Octaves { get; set; } = 4;
    /// <summary>Domain-warp strength in metres; 0 disables warping.</summary>
    public float Warp { get; set; } = 12f;
}
