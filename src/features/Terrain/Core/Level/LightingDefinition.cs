#nullable disable
using System.Numerics;

namespace Terrain;

/// <summary>
/// A lighting preset (data/lighting/*.json): sun, sky, fog and the decor shadow bake. Levels name one, like a palette;
/// sun angle plus palette is the main mood tool. The sun stays put while a level is played.
/// </summary>
public sealed class LightingDefinition
{
    public int Version { get; set; } = 1;
    public string Id { get; set; } = "";
    public SunDefinition Sun { get; set; } = new();
    public SkyDefinition Sky { get; set; } = new();
    public FogDefinition Fog { get; set; } = new();
    public ShadowBakeDefinition Bake { get; set; } = new();
    public GradeDefinition Grade { get; set; } = new();
}

/// <summary>The picture's grade: glow off bright things and colour adjustments. The defaults change nothing.</summary>
public sealed class GradeDefinition
{
    /// <summary>Glow strength; 0 switches it off.</summary>
    public float Glow { get; set; }
    /// <summary>How bright a pixel must be (after exposure) to glow.</summary>
    public float GlowThreshold { get; set; } = 1f;
    public float Saturation { get; set; } = 1f;
    public float Contrast { get; set; } = 1f;
    public float Brightness { get; set; } = 1f;
    /// <summary>
    /// Screen-space ambient occlusion on or off; unset leaves the scene's setting. It needs normals from the depth
    /// prepass, which makes every layer of cut-out leaves cost more there: off for levels that are mostly woods.
    /// </summary>
    public bool? Ssao { get; set; }
    /// <summary>Colours as they are, without the filmic curve: for a picture graded by its paint and <see cref="Wash"/>.</summary>
    public bool Linear { get; set; }
    /// <summary>Glow per blur size, finest first (up to 7); empty leaves the scene's.</summary>
    public float[] GlowLevels { get; set; } = [];
    /// <summary>Washes the picture toward one mood, warm lights kept; null for none.</summary>
    public WashDefinition Wash { get; set; }
    /// <summary>Tonemap exposure.</summary>
    public float Exposure { get; set; } = 1f;
}

/// <summary>
/// A colour wash (day to night): each colour moves toward its own brightness times the gain plus the lift (r, g, b on the
/// finished sRGB picture), except warm ones, so windows and fires keep their colour in the blue.
/// </summary>
public sealed class WashDefinition
{
    /// <summary>0..1: how far colours move.</summary>
    public float Amount { get; set; }
    public float[] Gain { get; set; } = [1f, 1f, 1f];
    public float[] Lift { get; set; } = [0f, 0f, 0f];

    public Vector3 Apply(Vector3 c)
    {
        float light = Vector3.Dot(c, new Vector3(0.25f, 0.6f, 0.15f)), warm = Maths.SmoothStep(0f, 0.25f, c.X - c.Z);
        var washed = light * new Vector3(Gain[0], Gain[1], Gain[2]) + new Vector3(Lift[0], Lift[1], Lift[2]);
        return Vector3.Clamp(Vector3.Lerp(c, washed, Amount * (1f - warm)), Vector3.Zero, Vector3.One);
    }
}

public sealed class SunDefinition
{
    /// <summary>
    /// Compass direction the sun shines from, degrees: 0 = from +z (south edge), 90 = from +x (east edge).
    /// </summary>
    public float Yaw { get; set; } = 45f;
    /// <summary>Degrees above the horizon.</summary>
    public float Elevation { get; set; } = 45f;
    public string Color { get; set; } = "#fff4e0";
    public float Energy { get; set; } = 1.2f;
    /// <summary>
    /// Apparent size in degrees: larger gives softer realtime shadows that harden near the caster. Keep it 0 for a low
    /// sun: Godot's soft shadows blur by the distance to the caster, per cascade, so a long shadow (a house's at 12°
    /// is 20 m) was dithered out in one cascade and not the other, a line that followed the camera.
    /// </summary>
    public float AngularSize { get; set; } = 0f;

    /// <summary>Unit vector from the ground toward the sun.</summary>
    public Vector3 ToSun()
    {
        float yaw = Yaw * MathF.PI / 180f, el = Math.Clamp(Elevation, 1f, 90f) * MathF.PI / 180f;
        return new Vector3(MathF.Cos(el) * MathF.Sin(yaw), MathF.Sin(el), MathF.Cos(el) * MathF.Cos(yaw));
    }
}

public sealed class SkyDefinition
{
    /// <summary>
    /// res:// panorama image; empty uses a procedural sky from <see cref="Top"/> and <see cref="Horizon"/>.
    /// </summary>
    public string Panorama { get; set; } = "";
    /// <summary>
    /// Panorama only: azimuth of the sun painted in the image, degrees (u = (atan2(x, -z) + pi) / 2pi). The sky is
    /// turned
    /// so the painted sun sits where <see cref="SunDefinition.Yaw"/> puts the light; match the elevation by hand.
    /// </summary>
    public float SunAzimuth { get; set; }
    /// <summary>Brightness of the sky itself (and of the light it sheds).</summary>
    public float Energy { get; set; } = 1f;
    public string Top { get; set; } = "#528ad9";
    public string Horizon { get; set; } = "#b8d1eb";
    /// <summary>
    /// Procedural sky only: colour of the sky's lower half, which lights everything from below (the light the ground
    /// bounces back). Empty keeps the scene's own.
    /// </summary>
    public string Ground { get; set; } = "";
    /// <summary>One colour of light from all round in place of the sky's own; empty takes the sky's.</summary>
    public string Ambient { get; set; } = "";
    /// <summary>With <see cref="Ambient"/>: the sea and other shiny things still mirror the sky, or deep water is black.</summary>
    public bool Reflects { get; set; }
    /// <summary>Sky light on everything in shade.</summary>
    public float AmbientEnergy { get; set; } = 1f;
    /// <summary>
    /// Painted clouds over the <see cref="Top"/> to <see cref="Horizon"/> gradient (no panorama); null for a clear
    /// procedural sky.
    /// </summary>
    public CloudsDefinition Clouds { get; set; }
    /// <summary>A volumetric sky (data/skies) for the scene's Skyscape to show; the terrain itself leaves it alone.</summary>
    public string Volumetric { get; set; } = "";
    /// <summary>Its clouds' style (features/Sky/presets/clouds); empty takes the scene's.</summary>
    public string CloudStyle { get; set; } = "";
}

/// <summary>Painted clouds (sky_painted.gdshader): flat-shaded cumulus and high wisps. They don't move.</summary>
public sealed class CloudsDefinition
{
    /// <summary>0..1: share of the sky the cumulus fills.</summary>
    public float Cover { get; set; } = 0.42f;
    /// <summary>Larger makes smaller, more numerous clouds.</summary>
    public float Scale { get; set; } = 1f;
    /// <summary>0..1: strength of the high streaks.</summary>
    public float Wisps { get; set; } = 0.5f;
    public string Color { get; set; } = "#ffffff";
    /// <summary>The clouds' shaded side and underside.</summary>
    public string Shade { get; set; } = "#b9cbe8";
    /// <summary>Glow in the sky round the sun.</summary>
    public float SunGlow { get; set; } = 0.35f;
    public int Seed { get; set; } = 1;
}

public sealed class FogDefinition
{
    public string Color { get; set; } = "#b3cce6";
    public float Density { get; set; } = 0.0003f;
    /// <summary>
    /// [from, to] metres from the camera over which the fog closes in, up to <see cref="Density"/> as a share, in its own
    /// colour; empty thickens evenly with distance and takes on the sky's.
    /// </summary>
    public float[] Reach { get; set; } = [];
}

public sealed class ShadowBakeDefinition
{
    /// <summary>Metres per shadow texel.</summary>
    public float Texel { get; set; } = 0.5f;
    /// <summary>Blur radius in texels.</summary>
    public int Blur { get; set; } = 1;
    /// <summary>
    /// Extra blur in metres per metre between caster and ground: soft edges far from the canopy, crisper near it.
    /// </summary>
    public float Softness { get; set; } = 0.06f;
    /// <summary>0..1: how dark the baked shadow gets.</summary>
    public float Strength { get; set; } = 1f;
}
