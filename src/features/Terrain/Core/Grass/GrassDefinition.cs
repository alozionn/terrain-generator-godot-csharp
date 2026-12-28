namespace Terrain;

/// <summary>A palette's "grass": blades growing where the ground shows a grass texture, in the ground's own colour.</summary>
public sealed class GrassDefinition
{
    /// <summary>Ground texture ids that grow blades.</summary>
    public List<string> Textures { get; set; } = ["grass"];
    /// <summary>Metres between the finest blades close to the camera.</summary>
    public float Spacing { get; set; } = 0.09f;
    /// <summary>Metres, for a blade close to the camera; blades widen and grow with distance as they get fewer.</summary>
    public float Width { get; set; } = 0.075f;
    public float Height { get; set; } = 0.2f;
    /// <summary>Metres of camera distance up to which every blade is drawn; past it their number falls with its square.</summary>
    public float Near { get; set; } = 16f;
    /// <summary>The most a blade widens with distance.</summary>
    public float MaxWiden { get; set; } = 6f;
    /// <summary>How much lighter than the ground the tips are.</summary>
    public float TipLight { get; set; } = 1.2f;
    /// <summary>0..1: how much darker than the ground the roots are, where the blades shade each other.</summary>
    public float RootShade { get; set; } = 0.3f;
    /// <summary>Noise that gathers the grass into drifts with open ground between them, as a species' clusters.</summary>
    public ClusterDefinition Clusters { get; set; } = new();
    /// <summary>Share of the grass on playable cells, as a species' <see cref="SpeciesDefinition.PlayableDensity"/>.</summary>
    public float PlayableDensity { get; set; } = 1f;
    /// <summary>0..1: how strong the paint of the mounds is on playable cells.</summary>
    public float PlayablePaint { get; set; } = 1f;
    /// <summary>Metres around the playable cells over which both ease back to full.</summary>
    public float PlayableFade { get; set; } = 6f;
    /// <summary>Metres across the soft mounds the lawn is painted in, ground and blades alike; 0 paints none.</summary>
    public float MoundSize { get; set; } = 14f;
    /// <summary>Tint (sRGB) of a mound's side away from the sun, and the creases between mounds.</summary>
    public string ShadeTint { get; set; } = "#a2dcc4";
    /// <summary>Tint (sRGB) of its sunlit side, times <see cref="LightGain"/>.</summary>
    public string LightTint { get; set; } = "#fff6b4";
    public float LightGain { get; set; } = 1.1f;
    /// <summary>Metres a tuft may borrow its colour from: it breaks the paint's edges into brush strokes.</summary>
    public float Dab { get; set; } = 1.4f;
    /// <summary>Multiplies the tips' colour (sRGB): warm reads as sunlit.</summary>
    public string TipTint { get; set; } = "#fff6c8";
    /// <summary>Broad drifts of colour over the lawn, warm to cool, ground and blades alike; null paints none.</summary>
    public LawnPatches? Patches { get; set; }
    /// <summary>How far a tip leans, times the blade's height.</summary>
    public float Lean { get; set; } = 0.2f;
    /// <summary>0..1: how far the blades of a tuft lean together, fanned out from its middle and all roughly downwind.</summary>
    public float Comb { get; set; }
    /// <summary>0..1: how much tufts differ in size, a few standing well over the rest.</summary>
    public float Tufts { get; set; }
    /// <summary>0..1: how far tall grass (the sets' grass clumps) turns from the ground's colour to its own.</summary>
    public float TallColor { get; set; } = 0.25f;
    /// <summary>Foliage meshes the blades stand in for, by id; generated grass clumps always are.</summary>
    public List<string> Replaces { get; set; } = [];
}

/// <summary>A lawn's broad colours: tints (sRGB, times the gain) its warmest and coolest places reach.</summary>
public sealed class LawnPatches
{
    /// <summary>Metres from one patch to the next.</summary>
    public float Size { get; set; } = 40f;
    public string Warm { get; set; } = "#ffffff";
    public string Cool { get; set; } = "#ffffff";
    public float Gain { get; set; } = 1f;
}
