using System.Globalization;
using Godot;
using Ocean;

namespace Terrain;

/// <summary>
/// The demo's options panel (F1): level, camera, grass, palette, lighting, the wind and field, render switches and
/// live cost readouts, each row showing its current state. Built on the ocean demo's parameter panel (ui/). Rebuilt
/// when the level changes, since the camera list is the level's own.
/// </summary>
public partial class DemoRoot
{
    ParameterPanel _panel;
    readonly List<Parameter> _parameters = [];
    double _refresh;
    string _viewId = "";
    // WHY: the field's global shader values (field.gdshaderinc); defaults as in project.godot
    float _windSpeed = 1f, _windAngle = 19.3f, _gustScale = 0.06f, _fieldDry = 0.75f, _fieldTall = 0.3f;

    static string[] DataIds(string dir) => DirAccess.GetFilesAt($"res://data/{dir}")
        .Where(n => n.EndsWith(".json", StringComparison.Ordinal)).Select(n => n[..^5])
        .OrderBy(n => n, StringComparer.Ordinal).ToArray();

    void BuildPanel()
    {
        if (_panel == null)
        {
            _panel = GD.Load<PackedScene>("res://src/features/Demo/ui/ParameterPanel.tscn")
                .Instantiate<ParameterPanel>();
            _panel.Title = "Terrain demo";
            GetNode<CanvasLayer>("Ui").AddChild(_panel);
            _panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.RightWide);
            _panel.OffsetLeft = -400;
            // WHY: below the FPS counter
            _panel.OffsetTop = 52;
            _panel.OffsetBottom = -8;
            _panel.OffsetRight = -8;
            RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        }
        _parameters.Clear();
        var scene = SceneOptions();
        var field = new List<Parameter>
        {
            Parameter.Float("wind_speed", "Wind speed", "", 0, () => _windSpeed,
                v => SetGlobal("wind_speed", _windSpeed = v), 0, 3, 0.05),
            Parameter.Float("wind_angle", "Wind toward (°)", "", 1, () => _windAngle,
                v => { _windAngle = v; SetWind(); }, 0, 360, 1),
            Parameter.Float("gust_length", "Gust length (m)", "", 2, () => 1f / _gustScale,
                v => SetGlobal("gust_scale", _gustScale = 1f / v), 5, 60, 0.5),
            Parameter.Float("field_dry", "Dry patches", "", 3, () => _fieldDry,
                v => SetGlobal("field_dry", _fieldDry = v), 0, 1, 0.05),
            Parameter.Float("field_tall", "Tall patches", "", 4, () => _fieldTall,
                v => SetGlobal("field_tall", _fieldTall = v), 0, 0.6, 0.05),
        };
        var env = GetNode<WorldEnvironment>("WorldEnvironment").Environment;
        var sun = GetNode<DirectionalLight3D>("Sun");
        var rid = GetViewport().GetViewportRid();
        var render = new List<Parameter>
        {
            Parameter.Bool("ssao", "SSAO", "", 0, () => env.SsaoEnabled, on => env.SsaoEnabled = on),
            Parameter.Bool("shadows", "Sun shadows", "", 1, () => sun.ShadowEnabled, on => sun.ShadowEnabled = on),
            Parameter.Bool("fog", "Fog", "", 2, () => env.FogEnabled, on => env.FogEnabled = on),
            Parameter.Readout("fps", "FPS", "Cost", 3, () => $"{Engine.GetFramesPerSecond():F0}"),
            Parameter.Readout("gpu", "GPU", "Cost", 4,
                () => $"{RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid):F2} ms"),
            Parameter.Readout("cpu", "CPU (render)", "Cost", 5,
                () => $"{RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid):F2} ms"),
            Parameter.Readout("draws", "Draw calls", "Cost", 6,
                () => $"{Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame):F0}"),
        };
        var detail = DistanceOptions(sun);
        var sky = SkyOptions();
        var water = WaterOptions();
        _parameters.AddRange(scene.Concat(sky).Concat(water).Concat(field).Concat(render).Concat(detail));
        _panel.Show([
            new ParameterSet("Scene", scene), new ParameterSet("Sky", sky), new ParameterSet("Water", water),
            new ParameterSet("Wind and field", field),
            new ParameterSet("Render", render), new ParameterSet("Distance switches", detail),
        ]);
    }

    List<Parameter> SceneOptions()
    {
        var views = _views.Select(v => v.id).Prepend("free").ToArray();
        // WHY: the world map stands on a level of its own; another one is entered from its place
        var levels = OnWorldMap ? [_world.Level] : DataIds("levels");
        return
        [
            Parameter.Enum("level", "Level", "", 0, levels, () => _terrain.Level?.Id ?? "", LoadLevelById),
            Parameter.Enum("view", "Camera", "", 1, views, () => views.Contains(_viewId) ? _viewId : "free",
                id => { if (id != "free") GoToView(_views.FindIndex(v => v.id == id)); }),
            Parameter.Enum("grass", "Grass", "", 2, ["blades", "clumps"], () => GrassMode,
                v => { if (v != GrassMode) SetGrass(v); }),
            Parameter.Enum("palette", "Palette", "", 3, DataIds("palettes"), () => _terrain.Level?.Palette ?? "",
                _terrain.SetPalette),
            Parameter.Enum("lighting", "Lighting", "", 4, DataIds("lighting"), () => _terrain.Level?.Lighting ?? "",
                id => KeepCamera(() => _terrain.SetLighting(id))),
            Parameter.Bool("grid", "Zone grid", "", 5, () => _terrain.ShowGrid, on => _terrain.ShowGrid = on),
            Parameter.Bool("shape", "Bare shape", "", 6, () => _terrain.ShapeOnly, on => _terrain.ShapeOnly = on),
            Parameter.Readout("seed", "Seed", "", 7,
                () => _terrain.Level?.Seed.ToString(CultureInfo.InvariantCulture) ?? ""),
            Parameter.Action("reroll", "New seed", "", 8, () => KeepCamera(() => _terrain.Reroll(GD.Randi()))),
        ];
    }

    /// <summary>Distance switches to compare in motion: rings around the camera only show while it moves.</summary>
    List<Parameter> DistanceOptions(DirectionalLight3D sun)
    {
        var splits = new Dictionary<string, DirectionalLight3D.ShadowMode>
        {
            ["1"] = DirectionalLight3D.ShadowMode.Orthogonal,
            ["2"] = DirectionalLight3D.ShadowMode.Parallel2Splits,
            ["4"] = DirectionalLight3D.ShadowMode.Parallel4Splits,
        };
        var treeScales = new Dictionary<string, float>
        {
            ["as set"] = 1f, ["x1.5"] = 1.5f, ["x2"] = 2f, ["x3"] = 3f, ["full detail"] = 1000f,
        };
        return
        [
            Parameter.Enum("tree_versions", "Tree switch distance", "", 0, [.. treeScales.Keys],
                () => treeScales.FirstOrDefault(kv => kv.Value == _terrain.VersionScale).Key ?? "as set",
                v => SetVersionScale(treeScales[v])),
            Parameter.Enum("cascades", "Shadow cascades", "", 1, [.. splits.Keys],
                () => splits.First(kv => kv.Value == sun.DirectionalShadowMode).Key,
                v => sun.DirectionalShadowMode = splits[v]),
            Parameter.Float("shadow_range", "Shadow range (m)", "", 2, () => sun.DirectionalShadowMaxDistance,
                v => sun.DirectionalShadowMaxDistance = v, 50, 500, 10),
        ];
    }

    void SetVersionScale(float scale)
    {
        _terrain.VersionScale = scale;
        KeepCamera(() => _terrain.LoadLevel(_levelPath));
    }

    static void SetGlobal(string name, float value) => RenderingServer.GlobalShaderParameterSet(name, value);

    void SetWind()
    {
        float a = Mathf.DegToRad(_windAngle);
        RenderingServer.GlobalShaderParameterSet("wind_direction", new Vector2(Mathf.Cos(a), Mathf.Sin(a)));
    }

    /// <summary>Rows follow changes made elsewhere (keys, a level load) a few times a second.</summary>
    void RefreshPanel(double delta)
    {
        if (_panel == null || !_panel.IsVisibleInTree()) return;
        _refresh += delta;
        if (_refresh < 0.25) return;
        _refresh = 0;
        foreach (var p in _parameters) p.Refresh();
    }

    void LoadLevelById(string id)
    {
        _levelPath = $"res://data/levels/{id}.json";
        ReadViews(_levelPath);
        _terrain.LoadLevel(_levelPath);
        GoToView(0);
        // WHY: the camera list is the new level's
        CallDeferred(nameof(BuildPanel));
    }
}
