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
    // WHY: the environment as the scene set it up, for what a preset leaves alone
    Godot.Environment _scene;

    /// <summary>Same level and seed, another lighting preset (re-bakes the decor shadows for the new sun).</summary>
    public void SetLighting(string id)
    {
        if (Level == null || Read<LightingDefinition>($"{DataRoot}/lighting/{id}.json") is not { } lighting) return;
        Level.Lighting = id;
        Lighting = lighting;
        var started = Time.GetTicksMsec();
        BakeShadows(new Pace()).GetAwaiter().GetResult();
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
        float t = Shadows.Texel, o = Shadows.Origin;
        int x0 = (int)Mathf.Floor((area.Position.X - o) / t), z0 = (int)Mathf.Floor((area.Position.Y - o) / t);
        int x1 = (int)Mathf.Ceil((area.End.X - o) / t), z1 = (int)Mathf.Ceil((area.End.Y - o) / t);
        ShadowBake.Rebake(Shadows, Drawn, Foliage, _foliage.Proxies, x0, z0, x1, z1);
        _shadowImage.SetData(Shadows.Size, Shadows.Size, false, Image.Format.R8, ShadowBytes(Shadows));
        _shadowTexture.Update(_shadowImage);
    }

    async Task BakeShadows(Pace pace)
    {
        var sun = Lighting.Sun.ToSun();
        var bake = Lighting.Bake;
        Shadows = await pace.Work(() => ShadowBake.Bake(Drawn, Foliage, _foliage.Proxies, sun, MathF.Max(0.1f, bake.Texel),
            Math.Max(0, bake.Blur), bake.Softness));
        byte[] texels = await pace.Work(() => ShadowBytes(Shadows));
        _shadowImage = Image.CreateFromData(Shadows.Size, Shadows.Size, false, Image.Format.R8, texels);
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
            new Vector4(GlobalPosition.X + Shadows.Origin, GlobalPosition.Z + Shadows.Origin, 1f / extent, 1f / extent));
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
        var g = l.Grade;
        env.GlowEnabled = g.Glow > 0;
        env.GlowIntensity = g.Glow;
        env.GlowHdrThreshold = g.GlowThreshold;
        env.TonemapExposure = g.Exposure;
        _scene ??= (Godot.Environment)env.Duplicate();
        env.SsaoEnabled = g.Ssao ?? _scene.SsaoEnabled;
        env.TonemapMode = g.Linear ? Godot.Environment.ToneMapper.Linear : _scene.TonemapMode;
        for (int i = 0; i < 7; i++)
            env.SetGlowLevel(i, g.GlowLevels.Length == 0 ? _scene.GetGlowLevel(i) : i < g.GlowLevels.Length ? g.GlowLevels[i] : 0f);
        env.AdjustmentEnabled = g.Saturation != 1f || g.Contrast != 1f || g.Brightness != 1f || g.Wash != null;
        env.AdjustmentColorCorrection = g.Wash == null ? null : WashTable(g.Wash);
        bool flat = !string.IsNullOrEmpty(l.Sky.Ambient);
        env.AmbientLightSource = flat ? Godot.Environment.AmbientSource.Color : _scene.AmbientLightSource;
        env.ReflectedLightSource = flat && !l.Sky.Reflects ? Godot.Environment.ReflectionSource.Disabled : _scene.ReflectedLightSource;
        if (flat) env.AmbientLightColor = Hex.ToColor(l.Sky.Ambient);
        bool closes = l.Fog.Reach.Length == 2;
        env.FogMode = closes ? Godot.Environment.FogModeEnum.Depth : _scene.FogMode;
        // WHY: setting the mode resets the density
        env.FogDensity = l.Fog.Density;
        env.FogAerialPerspective = closes ? 0f : _scene.FogAerialPerspective;
        if (closes) (env.FogDepthBegin, env.FogDepthEnd, env.FogDepthCurve) = (l.Fog.Reach[0], l.Fog.Reach[1], 1f);
        env.AdjustmentSaturation = g.Saturation;
        env.AdjustmentContrast = g.Contrast;
        env.AdjustmentBrightness = g.Brightness;
        env.Sky ??= new Sky { RadianceSize = Sky.RadianceSizeEnum.Size256 };
        ApplySky(env, l);
        Lit?.Invoke();
    }

    /// <summary>The wash as the table of colours the engine looks the finished picture up in.</summary>
    static ImageTexture3D WashTable(WashDefinition wash)
    {
        const int size = 33;
        var slices = new Godot.Collections.Array<Image>();
        for (int b = 0; b < size; b++)
        {
            var slice = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
            for (int g = 0; g < size; g++)
                for (int r = 0; r < size; r++)
                {
                    var c = wash.Apply(new System.Numerics.Vector3(r, g, b) / (size - 1));
                    slice.SetPixel(r, g, new Color(c.X, c.Y, c.Z));
                }
            slices.Add(slice);
        }
        var table = new ImageTexture3D();
        table.Create(Image.Format.Rgb8, size, size, size, false, slices);
        return table;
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
