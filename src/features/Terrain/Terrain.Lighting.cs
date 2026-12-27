using Godot;

namespace Terrain;

/// <summary>
/// The level's lighting preset: the decor shadow bake (trees, bushes and hills shadowing the ground through a baked
/// texture the shaders read), the sun, the sky, fog and grade.
/// </summary>
public partial class Terrain
{
    Image _shadowImage;
    ImageTexture _shadowTexture;
    // WHY: the environment's own SSAO setting, for presets that leave it alone
    bool? _sceneSsao;

    /// <summary>Same level and seed, another lighting preset (re-bakes the decor shadows for the new sun).</summary>
    public void SetLighting(string id)
    {
        if (Level == null || Read<LightingDefinition>($"{DataRoot}/lighting/{id}.json") is not { } lighting) return;
        Level.Lighting = id;
        Lighting = lighting;
        var started = Time.GetTicksMsec();
        BakeShadows();
        ApplyLighting();
        GD.Print($"[Terrain] lighting '{id}', shadow bake {Time.GetTicksMsec() - started} ms");
    }

    /// <summary>
    /// Re-bakes the decor shadow over a rectangle in local metres, after instances were removed from or added to
    /// <see cref="Foliage"/> (a tree cut or planted). Only that rectangle's texels are recomputed and uploaded.
    /// </summary>
    public void RebakeShadows(Rect2 area)
    {
        if (Shadows == null) return;
        float t = Shadows.Texel;
        int x0 = (int)Mathf.Floor(area.Position.X / t), z0 = (int)Mathf.Floor(area.Position.Y / t);
        int x1 = (int)Mathf.Ceil(area.End.X / t), z1 = (int)Mathf.Ceil(area.End.Y / t);
        ShadowBake.Rebake(Shadows, World, Foliage, _foliage.Proxies, x0, z0, x1, z1);
        _shadowImage.SetData(Shadows.Size, Shadows.Size, false, Image.Format.R8, ShadowBytes(Shadows));
        _shadowTexture.Update(_shadowImage);
    }

    void BakeShadows()
    {
        var sun = Lighting.Sun.ToSun();
        var bake = Lighting.Bake;
        Shadows = ShadowBake.Bake(World, Foliage, _foliage.Proxies, sun, MathF.Max(0.1f, bake.Texel),
            Math.Max(0, bake.Blur), bake.Softness);
        _shadowImage = Image.CreateFromData(Shadows.Size, Shadows.Size, false, Image.Format.R8, ShadowBytes(Shadows));
        if (_shadowTexture == null || _shadowTexture.GetWidth() != Shadows.Size)
            _shadowTexture = ImageTexture.CreateFromImage(_shadowImage);
        else _shadowTexture.Update(_shadowImage);
        ShareShadows();
    }

    void ShareShadows()
    {
        float extent = Shadows.Size * Shadows.Texel;
        RenderingServer.GlobalShaderParameterSet("terrain_shadow", _shadowTexture);
        RenderingServer.GlobalShaderParameterSet("terrain_shadow_rect",
            new Vector4(GlobalPosition.X, GlobalPosition.Z, 1f / extent, 1f / extent));
        RenderingServer.GlobalShaderParameterSet("terrain_shadow_strength", Math.Clamp(Lighting.Bake.Strength, 0f, 1f));
    }

    static byte[] ShadowBytes(ShadowMap map)
    {
        var bytes = new byte[map.Light.Length];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)Math.Clamp((int)MathF.Round(map.Light[i] * 255f), 0, 255);
        return bytes;
    }

    /// <summary>
    /// Points <see cref="Sun"/> and sets its colour, and the sky, fog and grade of <see cref="Environment"/>, from the
    /// preset.
    /// </summary>
    void ApplyLighting()
    {
        var l = Lighting;
        if (Sun != null)
        {
            var to = l.Sun.ToSun();
            Sun.Basis = Basis.LookingAt(-new Vector3(to.X, to.Y, to.Z),
                MathF.Abs(to.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
            Sun.LightColor = Hex.ToColor(l.Sun.Color);
            Sun.LightEnergy = l.Sun.Energy;
            Sun.LightAngularDistance = l.Sun.AngularSize;
        }
        if (Environment?.Environment is not { } env) return;
        env.AmbientLightEnergy = l.Sky.AmbientEnergy;
        env.FogLightColor = Hex.ToColor(l.Fog.Color);
        env.FogDensity = l.Fog.Density;
        var g = l.Grade;
        env.GlowEnabled = g.Glow > 0;
        env.GlowIntensity = g.Glow;
        env.GlowHdrThreshold = g.GlowThreshold;
        env.TonemapExposure = g.Exposure;
        _sceneSsao ??= env.SsaoEnabled;
        env.SsaoEnabled = g.Ssao ?? _sceneSsao.Value;
        env.AdjustmentEnabled = g.Saturation != 1f || g.Contrast != 1f || g.Brightness != 1f;
        env.AdjustmentSaturation = g.Saturation;
        env.AdjustmentContrast = g.Contrast;
        env.AdjustmentBrightness = g.Brightness;
        env.Sky ??= new Sky { RadianceSize = Sky.RadianceSizeEnum.Size256 };
        ApplySky(env, l);
    }

    /// <summary>
    /// The preset's sky: a panorama turned to the sun, a painted sky with clouds, or a procedural one.
    /// </summary>
    static void ApplySky(Godot.Environment env, LightingDefinition l)
    {
        if (!string.IsNullOrEmpty(l.Sky.Panorama) && ResourceLoader.Exists(l.Sky.Panorama))
        {
            env.Sky.SkyMaterial = new PanoramaSkyMaterial
            {
                Panorama = GD.Load<Texture2D>(l.Sky.Panorama), EnergyMultiplier = l.Sky.Energy,
            };
            // WHY: turn the sky so its painted sun lies along the light: painted azimuth a shows at a - 180 - rotation,
            // and our sun yaw y points along (sin y, cos y), which is azimuth 180 - y
            env.SkyRotation = new Vector3(0, Mathf.DegToRad(l.Sky.SunAzimuth + l.Sun.Yaw - 360f), 0);
        }
        else if (l.Sky.Clouds is { } clouds)
        {
            // WHY: made here and now (a NoiseTexture2D fills in on a thread, after the sky's light was already
            // rendered)
            var image = new FastNoiseLite
            {
                NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin, Frequency = 0.012f, FractalOctaves = 3,
                    Seed = clouds.Seed,
            }.GetSeamlessImage(512, 512);
            image.GenerateMipmaps();
            var noise = ImageTexture.CreateFromImage(image);
            var sky = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://src/features/Terrain/surface/sky_painted.gdshader"),
            };
            sky.SetShaderParameter("noise_tex", noise);
            sky.SetShaderParameter("top_color", Hex.ToColor(l.Sky.Top));
            sky.SetShaderParameter("horizon_color", Hex.ToColor(l.Sky.Horizon));
            sky.SetShaderParameter("ground_color",
                Hex.ToColor(string.IsNullOrEmpty(l.Sky.Ground) ? l.Sky.Horizon : l.Sky.Ground));
            sky.SetShaderParameter("cover", clouds.Cover);
            sky.SetShaderParameter("cloud_scale", clouds.Scale);
            sky.SetShaderParameter("wisps", clouds.Wisps);
            sky.SetShaderParameter("cloud_color", Hex.ToColor(clouds.Color));
            sky.SetShaderParameter("cloud_shade", Hex.ToColor(clouds.Shade));
            sky.SetShaderParameter("sun_glow", clouds.SunGlow);
            sky.SetShaderParameter("energy", l.Sky.Energy);
            env.Sky.SkyMaterial = sky;
            env.SkyRotation = Vector3.Zero;
        }
        else
        {
            if (env.Sky.SkyMaterial is not ProceduralSkyMaterial) env.Sky.SkyMaterial = new ProceduralSkyMaterial();
            var sky = (ProceduralSkyMaterial)env.Sky.SkyMaterial;
            sky.SkyTopColor = Hex.ToColor(l.Sky.Top);
            sky.SkyHorizonColor = Hex.ToColor(l.Sky.Horizon);
            sky.GroundHorizonColor = Hex.ToColor(l.Sky.Horizon);
            if (!string.IsNullOrEmpty(l.Sky.Ground)) sky.GroundBottomColor = Hex.ToColor(l.Sky.Ground);
            sky.EnergyMultiplier = l.Sky.Energy;
            env.SkyRotation = Vector3.Zero;
        }
    }
}
