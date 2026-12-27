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
    /// <summary>Optional ocean preset id; empty means no ocean.</summary>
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

/// <summary>
/// Ground bands by height. Bands are sorted by <see cref="BandDefinition.From"/>; the first applies below everything.
/// </summary>
public sealed class PaletteDefinition
{
    public int Version { get; set; } = 1;
    public string Id { get; set; } = "";
    public List<BandDefinition> Bands { get; set; } = [];
    /// <summary>Metres over which neighbouring bands blend.</summary>
    public float Blend { get; set; } = 0.25f;
    public CliffDefinition Cliff { get; set; } = new();
    /// <summary>Large-scale brightness/hue drift so ground doesn't look flat from far away.</summary>
    public MacroDefinition Macro { get; set; } = new();
    /// <summary>How eroded ground is painted from the erosion ridge map.</summary>
    public ErosionPaintDefinition Erosion { get; set; } = new();
    /// <summary>Ground texture set (data/ground/{id}.json) the bands' "tex" ids refer to.</summary>
    public string Textures { get; set; } = "textures";
    /// <summary>How layout graph roads are painted.</summary>
    public PathPaintDefinition Path { get; set; } = new();
    /// <summary>Blades of grass on the ground; null leaves grass to the foliage sets' clumps.</summary>
    public GrassDefinition Grass { get; set; }
}

/// <summary>Roads from a layout graph: a ground texture laid along them, its edge broken up by noise.</summary>
public sealed class PathPaintDefinition
{
    /// <summary>Ground texture id for roads; empty paints none.</summary>
    public string Tex { get; set; } = "";
    public string Tint { get; set; } = "#ffffff";
    /// <summary>Most the road texture shows, 0..1.</summary>
    public float Amount { get; set; } = 0.9f;
    /// <summary>Roads over playable cells are scaled by this, so the board's grid stays readable.</summary>
    public float Playable { get; set; } = 0.5f;
    /// <summary>
    /// Metres noise moves the road's edge in and out, so it doesn't run beside the road like a ruler.
    /// </summary>
    public float Ragged { get; set; } = 0.35f;
    /// <summary>
    /// Metres across the road's edge over which it fades into the ground beside it, centred on the edge. Never less
    /// than 2.5 samples (narrower draws the edge along the triangles); 0 takes that. Wider reads as worn rather than
    /// cut.
    /// </summary>
    public float Fade { get; set; }
    /// <summary>
    /// Ground texture id for a band along each side of the road, inside its edge (stones lining a dirt road), with
    /// <see cref="Tex"/> down the middle; empty for none.
    /// </summary>
    public string Border { get; set; } = "";
    /// <summary>
    /// Metres the border reaches in from the road's true edge (noise varies it a fifth either way). Its outer side is
    /// the ragged edge, so it is wider in some places and nearly gone in others; the middle stays as wide.
    /// </summary>
    public float BorderWidth { get; set; } = 0.8f;
    /// <summary>
    /// Ground texture id along the road's sides, between the road and the ground beside it (worn grass and dirt), so
    /// the road fades into the ground instead of ending on a line; empty for none.
    /// </summary>
    public string Verge { get; set; } = "";
    /// <summary>
    /// Metres the verge reaches past the road's edge on average; noise varies it from none to twice this.
    /// </summary>
    public float VergeWidth { get; set; } = 1.2f;
    /// <summary>Most the verge texture shows, 0..1.</summary>
    public float VergeAmount { get; set; } = 0.8f;
    /// <summary>The verge's tint, as for bands; empty keeps the tint of the ground it lies on.</summary>
    public string VergeTint { get; set; } = "";
    /// <summary>
    /// Band names where the border and verge are laid, fading across band edges as the bands do; empty for all.
    /// Elsewhere the road meets the ground directly: worn grass and stones down on a beach look out of place.
    /// </summary>
    public List<string> EdgeBands { get; set; } = [];
}

/// <summary>
/// Painting from the erosion ridge map: crests turn toward the cliff texture (bare rock), creases toward a scree or
/// soil texture, and the tint lightens crests and darkens creases so the gullies read even from far away.
/// </summary>
public sealed class ErosionPaintDefinition
{
    /// <summary>How strongly crests become cliff rock, 0..2.</summary>
    public float CrestRock { get; set; } = 1.2f;
    /// <summary>How strongly creases lose cliff rock, 0..2.</summary>
    public float CreaseSoften { get; set; } = 0.8f;
    /// <summary>Ground texture id that collects in creases (scree, soil); empty for none.</summary>
    public string Crease { get; set; } = "";
    /// <summary>Most the crease texture shows, 0..1.</summary>
    public float CreaseAmount { get; set; } = 0.7f;
    /// <summary>How fully gullies near cliffs fill with the crease texture, 0..1. A gully cut into a cliff has a
    /// gentler
    /// floor than the walls round it, so by slope alone it would show the band under it: grass running down a
    /// cliff.</summary>
    public float Gullies { get; set; } = 1f;
    /// <summary>± brightness from the ridge map, 0..1.</summary>
    public float Shade { get; set; } = 0.18f;
}

public sealed class BandDefinition
{
    public string Name { get; set; } = "";
    public float From { get; set; }
    /// <summary>"#rrggbb" flat colour for review images.</summary>
    public string Color { get; set; } = "#808080";
    /// <summary>Ground texture id from the texture set (data/ground/textures.json).</summary>
    public string Tex { get; set; } = "";
    /// <summary>
    /// "#rrggbb" multiplied over the texture, so one texture can serve several looks (grass1 vs grass2).
    /// </summary>
    public string Tint { get; set; } = "#ffffff";
}

/// <summary>Steep ground switches to the cliff texture, whatever its band.</summary>
public sealed class CliffDefinition
{
    public string Tex { get; set; } = "";
    public string Tint { get; set; } = "#ffffff";
    /// <summary>Slope in degrees where the cliff starts showing, and where it fully takes over.</summary>
    public float SlopeStart { get; set; } = 30f;
    public float SlopeFull { get; set; } = 45f;
}

public sealed class MacroDefinition
{
    /// <summary>± brightness change, 0..1.</summary>
    public float Amount { get; set; } = 0.1f;
    /// <summary>Cycles per metre.</summary>
    public float Frequency { get; set; } = 0.015f;
}

/// <summary>The ground textures available to palettes. Order matters: the index is the texture id on the GPU.</summary>
public sealed class TextureSetDefinition
{
    public int Version { get; set; } = 1;
    public List<GroundTextureDefinition> Textures { get; set; } = [];
    /// <summary>
    /// Mip bias when sampling: higher keeps the textures' colours but drops their fine detail (painterly).
    /// </summary>
    public float MipBias { get; set; }
    /// <summary>Normal map strength.</summary>
    public float NormalStrength { get; set; } = 1f;
    /// <summary>Steep ground: 4 mixes the three projections softly, 10 mostly shows one, so cracks stay sharp.</summary>
    public float CliffSharpness { get; set; } = 4f;
    /// <summary>Size of the larger copy seen from afar, as a share of each texture's repeats per metre (0 = none).</summary>
    public float FarScale { get; set; }
    /// <summary>Camera distances, metres: where the far copy starts to show, and where it has taken over.</summary>
    public float[] FarBlend { get; set; } = [30, 90];
    /// <summary>
    /// Height-blend softness between textures: smaller gives crisper edges. A texture can set its own.
    /// </summary>
    public float BlendDepth { get; set; } = 0.2f;
}

public sealed class GroundTextureDefinition
{
    public string Id { get; set; } = "";
    /// <summary>RGB albedo with height in alpha.</summary>
    public string AlbedoHeight { get; set; } = "";
    /// <summary>RGB normal (OpenGL) with roughness in alpha.</summary>
    public string NormalRoughness { get; set; } = "";
    /// <summary>Texture repeats per metre.</summary>
    public float UvScale { get; set; } = 0.1f;
    /// <summary>Stand-in when there are no image files yet: noise between two colours.</summary>
    public string[] Procedural { get; set; } = [];
    /// <summary>Rock layers per metre of height drawn on steep ground (0 = none).</summary>
    public float Strata { get; set; }
    /// <summary>How much each layer lightens or darkens.</summary>
    public float StrataShade { get; set; } = 0.12f;
    /// <summary>This texture's height-blend softness (unset: the set's): where it meets another, the two blend with the
    /// average of theirs, weighted by how much each shows, so soft rock fades into crisp grass.</summary>
    public float? BlendDepth { get; set; }
    /// <summary>
    /// Hex tiling, seen from above (Mikkelsen 2022): above 0 the texture is laid as copies on a hex grid this many
    /// cells
    /// per repeat, each turned and shifted at random, so its repeat doesn't line up into a grid. Three samples instead
    /// of one, so only for textures whose repeat shows (a small-scale texture over a road). 0 = plain tiling.
    /// </summary>
    public float HexTiling { get; set; }
    /// <summary>
    /// Degrees each hex-tiled copy may turn: small for a texture with a direction (ripples), so it keeps it.
    /// </summary>
    public float HexTurn { get; set; } = 180f;
}
