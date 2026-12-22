using System.Globalization;
using Godot;
using Ocean;
using Skies;

namespace Terrain;

/// <summary>
/// The volumetric sky in the demo (features/Sky, vendored): its options, and a fly camera (F) to go up into the clouds:
/// right drag looks, WASD moves along the view, Q/E down and up, Shift is faster, the wheel sets the speed. Flags:
/// <c>--sky id</c> (a preset of features/Sky/presets, <c>off</c> for the lighting preset's sky), <c>--clouds id</c>
/// (one of its cloud styles, kept across sky presets), <c>--cloudmap id</c> (a data/cloudmaps painted map in place of
/// the level's, <c>off</c> for none), <c>--fly x,y,z,yaw,pitch</c>.
/// </summary>
public partial class DemoRoot
{
    Skyscape _sky;
    bool _flying, _flyLooking;
    float _flySpeed = 80f, _flyYaw, _flyPitch;
    string _cloudMapShown = "";

    void SetupSky(Func<string, string> arg)
    {
        _sky = GetNodeOrNull<Skyscape>("Skyscape");
        if (_sky == null) return;
        if (arg("--sky") is { } id)
        {
            if (id == "off") _sky.SetActive(false);
            else LoadSky(id);
        }
        if (arg("--clouds") is { } clouds) LoadClouds(clouds);
        if (arg("--cloudmap") is { } cloudMap && _terrain.Level != null)
            _terrain.Level.CloudMap = cloudMap == "off" ? "" : cloudMap;
        ShowCloudMap();
        if (arg("--fly") is { } fly)
        {
            var p = Array.ConvertAll(fly.Split(','), s => float.Parse(s, CultureInfo.InvariantCulture));
            if (p.Length >= 5) StartFlying(new Vector3(p[0], p[1], p[2]), p[3], p[4]);
        }
    }

    void LoadSky(string id) => _sky.LoadSky($"{Skyscape.SkyFolder}{id}.json");

    /// <summary>The level's painted cloud map onto the sky, when it changed.</summary>
    void ShowCloudMap()
    {
        string id = _terrain.Level?.CloudMap ?? "";
        if (_sky == null || id == _cloudMapShown) return;
        _cloudMapShown = id;
        _sky.SetCloudMap(id == "" ? null : $"res://data/cloudmaps/{id}.json");
    }

    void PickCloudMap(string id)
    {
        if (_terrain.Level == null) return;
        _terrain.Level.CloudMap = id == "none" ? "" : id;
        ShowCloudMap();
    }

    void LoadClouds(string id) => _sky.LoadClouds($"{Skyscape.CloudFolder}{id}.json");

    static string[] PresetIds(string folder) => DirAccess.GetFilesAt(folder)
        .Where(n => n.EndsWith(".json", StringComparison.Ordinal)).Select(n => n[..^5])
        .OrderBy(n => n, StringComparer.Ordinal).ToArray();

    void ChangeSky(Action<SkySettings> change)
    {
        var s = _sky.Settings.Copy();
        change(s);
        _sky.Apply(s);
    }

    List<Parameter> SkyOptions()
    {
        if (_sky == null) return [];
        var sun = GetNode<DirectionalLight3D>("Sun");
        float SunYaw() => Mathf.RadToDeg(Mathf.Atan2(sun.GlobalBasis.Z.X, sun.GlobalBasis.Z.Z));
        float SunElevation() => Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(sun.GlobalBasis.Z.Y, -1f, 1f)));
        return
        [
            Parameter.Bool("sky_on", "Volumetric sky", "", 0, () => _sky.Active, _sky.SetActive),
            Parameter.Enum("sky_preset", "Sky preset", "", 1, PresetIds(Skyscape.SkyFolder),
                () => _sky.Settings.Id, LoadSky),
            Parameter.Enum("cloud_style", "Cloud style", "", 2, PresetIds(Skyscape.CloudFolder),
                () => _sky.Settings.Clouds.Id, LoadClouds),
            Parameter.Enum("cloud_map", "Cloud map", "", 3, ["none", .. DataIds("cloudmaps")],
                () => _cloudMapShown == "" ? "none" : _cloudMapShown, PickCloudMap),
            Parameter.Float("sun_elevation", "Sun elevation (°)", "", 4, SunElevation,
                v => ChangeSky(s => (s.SunElevation, s.SunYaw) = (v, SunYaw())), -15, 90, 0.25),
            Parameter.Float("sun_yaw", "Sun from (°)", "", 5, SunYaw,
                v => ChangeSky(s => (s.SunYaw, s.SunElevation) = (v, SunElevation())), -180, 180, 1),
            Parameter.Float("coverage", "Cloud cover", "", 6, () => _sky.Settings.Coverage,
                v => ChangeSky(s => s.Coverage = v), 0, 1, 0.01),
            Parameter.Float("cloud_type", "Cloud type", "", 7, () => _sky.Settings.CloudType,
                v => ChangeSky(s => s.CloudType = v), 0, 1, 0.01),
            Parameter.Float("storms", "Storm towers", "", 8, () => _sky.Settings.Storms,
                v => ChangeSky(s => s.Storms = v), 0, 1, 0.01),
            Parameter.Float("extinction", "Cloud density (1/m)", "", 9, () => _sky.Settings.Extinction,
                v => ChangeSky(s => s.Extinction = v), 0.002, 0.12, 0.001),
            Parameter.Float("cirrus", "Cirrus", "", 10, () => _sky.Settings.Cirrus, v => ChangeSky(s => s.Cirrus = v),
                0, 1, 0.01),
            Parameter.Float("cirrocumulus", "Cirrocumulus", "", 11, () => _sky.Settings.Cirrocumulus,
                v => ChangeSky(s => s.Cirrocumulus = v), 0, 1, 0.01),
            Parameter.Float("cloud_wind", "Cloud wind (m/s)", "", 12, () => _sky.Settings.WindSpeed,
                v => ChangeSky(s => s.WindSpeed = v), 0, 80, 0.5),
            Parameter.Float("planet", "Planet", "", 13, () => _sky.Settings.Planet,
                v => ChangeSky(s => s.Planet = v), 0, 2, 0.05),
            Parameter.Float("time_lapse", "Time-lapse (x)", "", 14, () => _sky.Settings.TimeScale,
                v => ChangeSky(s => s.TimeScale = v), 0, 300, 1),
            Parameter.Float("shafts", "Light shafts", "", 15, () => _sky.Settings.Shafts,
                v => ChangeSky(s => s.Shafts = v), 0, 4, 0.05),
            Parameter.Float("cloud_shadows", "Cloud shadows", "", 16, () => _sky.Settings.CloudShadows,
                v => ChangeSky(s => s.CloudShadows = v), 0, 1, 0.05),
            Parameter.Float("cloud_stretch", "Cloud stretch (x)", "", 17, () => _sky.Settings.CloudStretch,
                v => ChangeSky(s => s.CloudStretch = v), 1, 4, 0.05),
            Parameter.Int("steps", "March steps", "", 18, () => _sky.Settings.Steps,
                v => ChangeSky(s => s.Steps = v), 16, 192),
            Parameter.Bool("fly", "Fly camera (F)", "", 19, () => _flying, on => ToggleFly(on)),
            Parameter.Readout("height", "Camera height", "", 20,
                () => $"{_camera.GlobalPosition.Y.ToString("F0", CultureInfo.InvariantCulture)} m"),
        ];
    }

    void StartFlying(Vector3 at, float yaw, float pitch)
    {
        (_flying, _flyYaw, _flyPitch, _viewId) = (true, yaw, pitch, "free");
        _camera.Position = at;
        AimFly();
    }

    void ToggleFly(bool on)
    {
        if (on == _flying) return;
        if (!on)
        {
            _flying = false;
            UpdateCamera();
            return;
        }
        var r = _camera.GlobalRotation;
        StartFlying(_camera.GlobalPosition, Mathf.RadToDeg(r.Y), Mathf.RadToDeg(r.X));
    }

    void AimFly()
    {
        _camera.Rotation = new Vector3(Mathf.DegToRad(_flyPitch), Mathf.DegToRad(_flyYaw), 0f);
        _camera.Far = 30000f;
    }

    /// <summary>Moves the fly camera; false when the orbit camera is in charge.</summary>
    bool StepFly(double delta)
    {
        if (!_flying) return false;
        if (Scripted) return true;
        float Axis(Key plus, Key minus) => (Input.IsKeyPressed(plus) ? 1 : 0) - (Input.IsKeyPressed(minus) ? 1 : 0);
        var move = _camera.GlobalBasis * new Vector3(Axis(Key.D, Key.A), 0f, Axis(Key.S, Key.W))
            + Vector3.Up * Axis(Key.E, Key.Q);
        if (move != Vector3.Zero)
            _camera.Position += move * _flySpeed * (Input.IsKeyPressed(Key.Shift) ? 8f : 1f) * (float)delta;
        return true;
    }

    /// <summary>F toggles flying; while flying the mouse looks and sets the speed. True if it used the event.</summary>
    bool FlyInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F })
        {
            ToggleFly(!_flying);
            return true;
        }
        if (!_flying) return false;
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Right } mb:
                _flyLooking = mb.Pressed;
                return true;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp }:
                _flySpeed = Mathf.Min(_flySpeed * 1.25f, 3000f);
                return true;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown }:
                _flySpeed = Mathf.Max(_flySpeed * 0.8f, 2f);
                return true;
            case InputEventMouseMotion mm when _flyLooking:
                _flyYaw -= mm.Relative.X * 0.2f;
                _flyPitch = Mathf.Clamp(_flyPitch - mm.Relative.Y * 0.2f, -89f, 89f);
                AimFly();
                return true;
            default:
                return e is InputEventMouse;
        }
    }
}
