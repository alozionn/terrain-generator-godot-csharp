#nullable disable
namespace Terrain;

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
    /// <summary>Metres over which the road's edge fades into the ground, centred on it. Never less than 2.5 samples
    /// (narrower draws the edge along the triangles); 0 takes that.</summary>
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
    /// <summary>How fully gullies near cliffs fill with the crease texture, 0..1: their floors are gentler than the walls,
    /// so by slope alone grass would run down a cliff.</summary>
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
    /// <summary>Copies laid on a hex grid this many cells per repeat, turned and shifted at random (Mikkelsen 2022), so the
    /// repeat doesn't show. Three samples instead of one; 0 = plain tiling.</summary>
    public float HexTiling { get; set; }
    /// <summary>
    /// Degrees each hex-tiled copy may turn: small for a texture with a direction (ripples), so it keeps it.
    /// </summary>
    public float HexTurn { get; set; } = 180f;
}
