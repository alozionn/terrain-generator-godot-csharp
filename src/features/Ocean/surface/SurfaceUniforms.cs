using System.Text.Json;
using Godot;

namespace Ocean;

/// <summary>
/// Every water (ocean, inland) and spray shader uniform that C# sets. C# uses only these names. StringNames built once: a
/// string argument converts to a new StringName on every call, which is garbage the finalizer has to collect.
/// </summary>
internal static class SurfaceUniforms
{
    public static readonly StringName[] Displacement = ["displacement_0", "displacement_1", "displacement_2"];
    public static readonly StringName[] Slope = ["slope_0", "slope_1", "slope_2"];
    public static readonly StringName PatchSizes = "patch_sizes";
    public static readonly StringName TexelSizes = "texel_sizes";
    public static readonly StringName MeshSpacing = "mesh_spacing";
    public static readonly StringName MeshGrowth = "mesh_growth";
    public static readonly StringName FoamNear = "foam_near";
    public static readonly StringName FoamFar = "foam_far";
    public static readonly StringName FoamNearRect = "foam_near_rect";
    public static readonly StringName FoamFarRect = "foam_far_rect";
    public static readonly StringName FoamDetail = "foam_detail";
    public static readonly StringName FoamDetailSoft = "foam_detail_soft";
    public static readonly StringName StreakAngle = "foam_streak_angle";
    public static readonly StringName Caustics = "caustic_texture";
    public static readonly StringName Strokes = "stroke_noise";
    public static readonly StringName Style = "style";
    /// <summary>inland.gdshader only, with <see cref="Ripples"/>.</summary>
    public static readonly StringName Kind = "kind";
    public static readonly StringName Ripples = "ripple_normal";
    public static readonly StringName SeaFloor = "sea_floor";
    public static readonly StringName SeaFloorRect = "sea_floor_rect";
    public static readonly StringName BodyPages = "body_pages";
    public static readonly StringName BodyIndex = "body_index";
    public static readonly StringName BodyRect = "body_rect";
    public static readonly StringName BodySamples = "body_samples";

    /// <summary>Spray only, from here to <see cref="SprayShore"/>.</summary>
    public static readonly StringName CameraXz = "camera_xz";
    public static readonly StringName SeaLevel = "sea_level";
    public static readonly StringName WindDir = "wind_dir";
    public static readonly StringName SprayRadius = "spray_radius";
    public static readonly StringName SprayThreshold = "spray_threshold";
    public static readonly StringName SpraySpeed = "spray_speed";
    public static readonly StringName SprayWind = "spray_wind";
    public static readonly StringName SprayGravity = "spray_gravity";
    public static readonly StringName SpraySize = "spray_size";
    public static readonly StringName SprayOpacity = "spray_opacity";
    public static readonly StringName SprayShore = "spray_shore";

    /// <summary>
    /// Surface "shore" uniforms the spray also reads; copied from the surface material whenever they change.
    /// </summary>
    public static readonly StringName[] ShoreShared =
    [
        "shallow_swell_depth", "shallow_chop_depth", "shallow_ripple_depth", "lake_waves", "shore_waves",
        "shore_waves_land", "breaking_ratio",
    ];

    /// <summary>
    /// Writes the named overrides to a water material; names without a value go back to the shader default.
    /// </summary>
    public static void Override(ShaderMaterial material, IEnumerable<string> names, Dictionary<string, JsonElement> values)
    {
        var shader = material.Shader.GetRid();
        foreach (var name in names)
        {
            if (name == Style)
            {
                WaterStyle style = default;
                if (values.TryGetValue(name, out var asked) && !InlandWaterConfig.TryStyle(asked, out style))
                    GD.PushError($"Ocean: no water style {asked}; drawing it natural");
                SetStyle(material, style);
                continue;
            }
            if (!values.TryGetValue(name, out var value))
                material.SetShaderParameter(name, RenderingServer.ShaderGetParameterDefault(shader, name));
            else if (OceanConfigJson.TryNumber(value, out float f))
                material.SetShaderParameter(name, f);
            else if (OceanConfigJson.TryBool(value, out bool on))
                material.SetShaderParameter(name, on);
            else if (OceanConfigJson.TryColor(value, out var c))
                material.SetShaderParameter(name, new Color(c.X, c.Y, c.Z));
        }
    }

    /// <summary>Each style is a shader of its own next to the natural one, so a style that is off costs nothing.</summary>
    public static void SetStyle(ShaderMaterial material, WaterStyle style)
    {
        const string painted = "_painted.gdshader", natural = ".gdshader";
        string now = material.Shader.ResourcePath, wanted = now.Replace(painted, natural);
        if (style == WaterStyle.Painted) wanted = wanted.Replace(natural, painted);
        if (wanted != now) material.Shader = GD.Load<Shader>(wanted);
        material.SetShaderParameter(Style, (int)style);
    }
}
