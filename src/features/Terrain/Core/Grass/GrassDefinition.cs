namespace Terrain;

/// <summary>A palette's "grass": blades growing wherever the ground shows a grass texture, in the ground's own colour.</summary>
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
    /// <summary>0..1: how far neighbouring blades lean the same way. Combed blades read as brush strokes, crossed ones as hay.</summary>
    public float Comb { get; set; } = 0.8f;
    /// <summary>Tint (sRGB) of broad patches in the lawn, ground and blades alike; empty for none.</summary>
    public string PatchTint { get; set; } = "";
    /// <summary>Metres across a patch.</summary>
    public float PatchSize { get; set; } = 18f;
    /// <summary>Multiplies the tips' colour (sRGB): warm reads as sunlit.</summary>
    public string TipTint { get; set; } = "#fff6c8";
    /// <summary>0..1: how far tall grass (the sets' grass clumps) turns from the ground's colour to its own.</summary>
    public float TallColor { get; set; } = 0.25f;
    /// <summary>Foliage meshes the blades stand in for, by id; generated grass clumps always are.</summary>
    public List<string> Replaces { get; set; } = [];
}
