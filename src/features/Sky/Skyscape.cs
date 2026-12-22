using Godot;

namespace Skies;

/// <summary>
/// The volumetric sky, a drop-in node: a physically based atmosphere, raymarched clouds you can fly through, high
/// cirrus, a ringed planet and stars, in place of a panorama. Point it at the scene's <see cref="WorldEnvironment"/>
/// and sun: while <see cref="Active"/>, it owns the environment's sky material (sky.gdshader) and adds a
/// <see cref="SkyEffect"/> to the environment's compositor. Its look is a preset (presets/skies/*.json), its
/// clouds' style another (presets/clouds/*.json).
/// </summary>
public partial class Skyscape : Node
{
    /// <summary>Where the sky presets and cloud styles that come with the sky are.</summary>
    public const string SkyFolder = "res://src/features/Sky/presets/skies/";
    public const string CloudFolder = "res://src/features/Sky/presets/clouds/";

    [Export] public WorldEnvironment Environment { get; set; }
    [Export] public DirectionalLight3D Sun { get; set; }
    [Export(PropertyHint.File, "*.json")] public string Preset { get; set; } = SkyFolder + "clear_day.json";
    [Export(PropertyHint.File, "*.json")]
    public string CloudsPreset { get; set; } = CloudFolder + "realistic.json";
    /// <summary>Colours and dims the sun's light by the atmosphere it shines through.</summary>
    [Export] public bool DriveSunLight { get; set; } = true;

    public SkySettings Settings { get; private set; } = new();
    public bool Active { get; private set; }
    /// <summary>The GPU side, for profiling (<see cref="SkyEffect.Profile"/>).</summary>
    public SkyEffect Effect { get; private set; }

    ShaderMaterial _material;
    Material _replaced;
    double _time;
    Vector3 _sunSent;
    float _heightSent = float.NaN;
    Basis? _sunBasis;
    Color _sunColor;

    public override void _Ready()
    {
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://src/features/Sky/sky.gdshader") };
        Effect = new SkyEffect();
        _material.SetShaderParameter("sky_view", Effect.SkyView);
        _material.SetShaderParameter("transmittance_lut", Effect.Transmittance);
        if (FileAccess.FileExists(Preset)) LoadSky(Preset);
        else Apply(Settings);
        if (FileAccess.FileExists(CloudsPreset)) LoadClouds(CloudsPreset);
        SetActive(true);
    }

    /// <summary>A sky preset file; the clouds keep their style.</summary>
    public void LoadSky(string path)
    {
        var s = SkyJson.Deserialize<SkySettings>(FileAccess.GetFileAsString(path));
        s.Clouds = Settings.Clouds;
        Apply(s);
    }

    /// <summary>A cloud style file; the sky stays.</summary>
    public void LoadClouds(string path)
    {
        var s = Settings.Copy();
        s.Clouds = SkyJson.Deserialize<CloudStyle>(FileAccess.GetFileAsString(path));
        Apply(s);
    }

    /// <summary>A new look: settings are copied in, the sun turns to the preset's direction if it has one.</summary>
    public void Apply(SkySettings settings)
    {
        Settings = settings;
        Effect.Packed = settings.Pack();
        Effect.SunIntensity = settings.SunIntensity;
        Effect.LutsDirty = true;
        Effect.Shadows = settings.Shafts > 0f || settings.CloudShadows > 0f;
        var m = _material;
        m.SetShaderParameter("sun_intensity", settings.SunIntensity);
        m.SetShaderParameter("sun_disk_cos", Mathf.Cos(Mathf.DegToRad(settings.SunDisk * 0.5f)));
        float[] night = settings.NightColor is { Length: >= 3 } n ? n : [0f, 0f, 0f];
        m.SetShaderParameter("night_color", new Vector3(night[0], night[1], night[2]));
        m.SetShaderParameter("stars", settings.Stars);
        m.SetShaderParameter("moon", settings.Moon);
        float[] tint = settings.SkyTint is { Length: >= 3 } k ? k : [1f, 1f, 1f];
        m.SetShaderParameter("sky_tint", new Vector3(tint[0], tint[1], tint[2]));
        var planet = SkySettings.Direction(settings.PlanetYaw, settings.PlanetElevation);
        m.SetShaderParameter("planet", new Vector4(planet.X, planet.Y, planet.Z,
            Mathf.DegToRad(settings.PlanetSize * 0.5f)));
        m.SetShaderParameter("planet_ring", new Vector4(settings.RingInner, settings.RingOuter, settings.RingOpacity,
            settings.Planet));
        var axis = settings.PlanetAxis();
        m.SetShaderParameter("planet_axis", new Vector3(axis.X, axis.Y, axis.Z));
        _sunSent = Vector3.Zero;
        _sunBasis = null;
        if (settings.SunYaw is { } yaw && settings.SunElevation is { } elevation)
        {
            var to = SkySettings.Direction(yaw, elevation);
            _sunBasis = Basis.LookingAt(-new Vector3(to.X, to.Y, to.Z),
                Mathf.Abs(to.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
        }
    }

    /// <summary>The painted cloud map laid over the world, or null for the preset's clouds everywhere.</summary>
    public CloudMap CloudMap { get; private set; }

    /// <summary>
    /// Lays a painted cloud map (<see cref="Skies.CloudMap"/>) over the world: the path of its json, with the image
    /// beside it. Null, or a file that is not there, takes the map away. It stays across sky presets and cloud styles.
    /// </summary>
    public void SetCloudMap(string path)
    {
        if (string.IsNullOrEmpty(path) || !FileAccess.FileExists(path))
        {
            CloudMap = null;
            Effect.SetCloudMap(null, 0, 0, null);
            return;
        }
        var map = SkyJson.Deserialize<CloudMap>(FileAccess.GetFileAsString(path));
        var image = GD.Load<Texture2D>($"{path.GetBaseDir()}/{map.Image}")?.GetImage();
        if (image == null)
        {
            GD.PushError($"[Sky] cloud map {path}: no image {map.Image}");
            return;
        }
        if (image.IsCompressed()) image.Decompress();
        image.Convert(Image.Format.Rgba8);
        CloudMap = map;
        Effect.SetCloudMap(image.GetData(), image.GetWidth(), image.GetHeight(), map.Pack());
    }

    /// <summary>On: this sky replaces the environment's. Off: the environment gets its own sky material back.</summary>
    public void SetActive(bool on)
    {
        if (on == Active || Environment?.Environment is not { } env) return;
        Active = on;
        Environment.Compositor ??= new Compositor();
        var effects = Environment.Compositor.CompositorEffects;
        if (on)
        {
            effects.Add(Effect);
            env.Sky ??= new Sky { RadianceSize = Sky.RadianceSizeEnum.Size256 };
            _replaced = env.Sky.SkyMaterial;
            env.Sky.SkyMaterial = _material;
            env.SkyRotation = Vector3.Zero;
        }
        else
        {
            effects.Remove(Effect);
            env.Sky.SkyMaterial = _replaced;
        }
        Environment.Compositor.CompositorEffects = effects;
    }

    public override void _Process(double delta)
    {
        if (!Active || Sun == null || Environment?.Environment is not { } env) return;
        _time += delta * Settings.TimeScale;
        Effect.Time = (float)_time;
        // WHY: a game's own lighting code may put another sky back after us
        if (env.Sky.SkyMaterial != _material)
        {
            _replaced = env.Sky.SkyMaterial;
            env.Sky.SkyMaterial = _material;
            env.SkyRotation = Vector3.Zero;
        }
        // WHY: the preset's sun wins over one a lighting preset turns afterwards
        if (_sunBasis is { } basis && !Sun.GlobalBasis.IsEqualApprox(basis)) Sun.GlobalBasis = basis;
        var toSun = Sun.GlobalBasis.Z.Normalized();
        Effect.SunDirection = toSun;
        if (toSun.DistanceSquaredTo(_sunSent) > 1e-8f)
        {
            _sunSent = toSun;
            _material.SetShaderParameter("sun_dir", toSun);
            if (DriveSunLight) LightSun(toSun);
        }
        else if (DriveSunLight && Sun.LightColor != _sunColor) LightSun(toSun);
        // WHY: the radiance cubemap is only redrawn when a material value changes; height moves the horizon
        float height = Mathf.Round((GetViewport().GetCamera3D()?.GlobalPosition.Y ?? 0f) / 100f) * 100f;
        if (height != _heightSent)
        {
            _heightSent = height;
            _material.SetShaderParameter("camera_height", height);
        }
    }

    void LightSun(Vector3 toSun)
    {
        float elevation = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(toSun.Y, -1f, 1f)));
        var t = Atmosphere.SunTransmittance(elevation, Settings.Turbidity);
        var zenith = Atmosphere.SunTransmittance(90f, Settings.Turbidity);
        float peak = MathF.Max(t.X, MathF.Max(t.Y, t.Z));
        static float Luma(System.Numerics.Vector3 c) => 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;
        float[] tint = Settings.LightTint is { Length: >= 3 } k ? k : [1f, 1f, 1f];
        _sunColor = peak > 0f
            ? new Color(t.X / peak * tint[0], t.Y / peak * tint[1], t.Z / peak * tint[2]) : Colors.Black;
        Sun.LightColor = _sunColor;
        Sun.LightEnergy = Settings.SunLightEnergy * Luma(t) / Luma(zenith);
    }

    public override void _ExitTree()
    {
        SetActive(false);
        var effect = Effect;
        RenderingServer.CallOnRenderThread(Callable.From(effect.Release));
    }
}
