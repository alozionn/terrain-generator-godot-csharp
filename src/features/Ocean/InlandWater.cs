using Godot;

namespace Ocean;

/// <summary>
/// A river or lake: any mesh, at any height, drawn by the ocean's surface shader. It runs no simulation, so it costs only the
/// pixels it covers. A river's mesh carries its course in UV: metres across, metres along (the water runs towards +V).
/// </summary>
public partial class InlandWater : MeshInstance3D
{
    /// <summary>An <see cref="InlandWaterConfig"/>; empty is a natural river.</summary>
    [Export(PropertyHint.File, "*.json")] public string ConfigPath { get; set; } = "";

    /// <summary>The live look; change it through <see cref="Apply"/>.</summary>
    public InlandWaterConfig Config { get; private set; } = new();

    public override void _Ready()
    {
        if (string.IsNullOrEmpty(ConfigPath))
        {
            Apply(Config);
            return;
        }
        try { Apply(InlandWaterConfig.Parse(FileAccess.GetFileAsString(ConfigPath))); }
        catch (System.Text.Json.JsonException e)
        {
            GD.PushError($"InlandWater: config {ConfigPath} is missing or invalid: {e.Message}");
            Apply(Config);
        }
    }

    public void Apply(InlandWaterConfig config)
    {
        Config = config;
        string root = ((Resource)GetScript()).ResourcePath.GetBaseDir() + "/";
        var material = new ShaderMaterial { Shader = GD.Load<Shader>($"{root}surface/inland.gdshader") };
        var foam = FoamDetailTexture.Load(root, OceanConfig.FoamTextures[0]);
        material.SetShaderParameter(SurfaceUniforms.FoamDetail, foam);
        material.SetShaderParameter(SurfaceUniforms.FoamDetailSoft, foam);
        material.SetShaderParameter(SurfaceUniforms.Caustics, CausticTexture.Get());
        material.SetShaderParameter(SurfaceUniforms.Ripples, WaterTextures.Ripples);
        material.SetShaderParameter(SurfaceUniforms.Strokes, WaterTextures.Strokes);
        SurfaceUniforms.Override(material, config.Surface.Keys, config.Surface);
        material.SetShaderParameter(SurfaceUniforms.Kind, (int)config.Kind);
        SurfaceUniforms.SetStyle(material, config.Style);
        MaterialOverride = material;
        CastShadow = ShadowCastingSetting.Off;
    }
}
