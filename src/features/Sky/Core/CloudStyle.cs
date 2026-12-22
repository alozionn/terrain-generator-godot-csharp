namespace Skies;

/// <summary>
/// How the clouds are drawn (presets/clouds/*.json), apart from the sky they are in (<see cref="SkySettings"/>): as
/// lit (realistic, <see cref="Amount"/> 0) or painted through a colour ramp (anime). The ramp's brightness and hues
/// come from the sky's own sun and light, so one style works under any sky, day or sunset. Packed by
/// <see cref="SkySettings.Pack"/>.
/// </summary>
public sealed class CloudStyle
{
    public string Id { get; set; } = "realistic";

    /// <summary>How far the style replaces the rendered look: 0 is physical, 1 fully stylised.</summary>
    public float Amount { get; set; }
    /// <summary>Light bands on the clouds, as in cel shading; 0 keeps the light smooth.</summary>
    public float Bands { get; set; }
    /// <summary>How soft the steps between bands are: 0 hard, 1 barely banded.</summary>
    public float Softness { get; set; } = 0.3f;
    /// <summary>How soft the step out of the shadow is; negative is the same as <see cref="Softness"/>.</summary>
    public float ShadowSoftness { get; set; } = -1f;
    /// <summary>The brightness of a fully lit cloud, per unit of the sun light that reaches the clouds.</summary>
    public float White { get; set; } = 0.1f;
    /// <summary>The colour of clouds' shaded sides (the dark end of the ramp), linear rgb.</summary>
    public float[] ShadowColor { get; set; } = [1f, 1f, 1f];
    /// <summary>The colour halfway along the ramp, linear rgb; negative is the mix of shadow and light.</summary>
    public float[] MidColor { get; set; } = [-1f, -1f, -1f];
    /// <summary>The colour of clouds' lit sides (the bright end of the ramp), linear rgb.</summary>
    public float[] LightColor { get; set; } = [1f, 1f, 1f];
    /// <summary>How the sun's light fades into the clouds: 1 as physical, lower reaches deeper.</summary>
    public float SunReach { get; set; } = 1f;
    /// <summary>How far the shadow colour takes the sky's hue: 0 the set colour.</summary>
    public float SkyShadow { get; set; }
    /// <summary>How far the light colour takes the sun's hue: 0 the set colour.</summary>
    public float SunTint { get; set; }
    /// <summary>How far thin parts of the clouds (edges, wisps) go toward the shadow colour.</summary>
    public float Thin { get; set; }
    /// <summary>How far the clouds' bases go toward the shadow colour.</summary>
    public float BaseShade { get; set; }
    /// <summary>How brightly thin parts glow when the clouds are seen toward the sun.</summary>
    public float Rim { get; set; }
    /// <summary>How strongly the billows show through the shaded parts and the undersides.</summary>
    public float Billows { get; set; }
    /// <summary>Sharpens cloud edges: 0 soft as rendered, higher crisper.</summary>
    public float Edge { get; set; }
    /// <summary>Multiplies the sky's erosion: lower gives smoother, rounder billows.</summary>
    public float Erosion { get; set; } = 1f;
    /// <summary>The sky's saturation behind the clouds: 1 as rendered.</summary>
    public float SkySaturation { get; set; } = 1f;

    /// <summary>The style's part of the parameter block (style0-6, with the sky's tint in style3).</summary>
    public float[] Pack(float[] skyTint)
    {
        float[] shade = ShadowColor is { Length: >= 3 } d ? d : [1f, 1f, 1f];
        float[] lit = LightColor is { Length: >= 3 } l ? l : [1f, 1f, 1f];
        float[] mid = MidColor is { Length: >= 3 } m ? m : [-1f, -1f, -1f];
        return
        [
            Amount, Bands, Softness, White,
            shade[0], shade[1], shade[2], Edge,
            lit[0], lit[1], lit[2], SkySaturation,
            skyTint[0], skyTint[1], skyTint[2], SunReach,
            SkyShadow, SunTint, Thin, BaseShade,
            mid[0], mid[1], mid[2], Rim,
            Billows, ShadowSoftness, 0f, 0f,
        ];
    }
}
