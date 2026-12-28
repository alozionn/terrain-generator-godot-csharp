using Godot;

namespace Terrain;

/// <summary>
/// Demo: orbit camera around the terrain, with an options panel (F1, DemoRoot.Options.cs) for level, grass, palette,
/// lighting, wind and render switches. Keys: 1-9 cameras, WASD move, G grid, B bare shape, H hide the UI. The scripted runs
/// (<c>--shot</c>, <c>--shots</c>, <c>--perf</c>) are in DemoRoot.Runs.cs, <c>--flicker</c> in DemoRoot.Flicker.cs,
/// the ocean's shore and bodies in DemoRoot.Ocean.cs.
/// </summary>
public partial class DemoRoot : Node3D
{
    // WHY: starting view: orbit angles in degrees, distance as a fraction of the map size
    [Export] public float Yaw { get; set; } = 35f;
    [Export] public float Pitch { get; set; } = 48f;
    [Export] public float Zoom { get; set; } = 0.75f;
    [Export] public bool Grid { get; set; } = true;
    /// <summary>The level's view to open on, as --view does; empty shows the whole map.</summary>
    [Export] public string View { get; set; } = "";
    /// <summary>Opens on the picture alone, as H leaves it.</summary>
    [Export] public bool Bare { get; set; }
    /// <summary>Draws this much larger a side and shrinks it, for the smoothest leaves and grass; the cost grows with its square.</summary>
    [Export] public float Supersampling { get; set; } = 1f;
    /// <summary>A world map (data/worlds) to start on, as --world does; empty starts on the terrain's level.</summary>
    [Export] public string World { get; set; } = "";

    Terrain _terrain;
    Camera3D _camera;
    Label _info;
    Vector3 _focus;
    float _yaw = 35f, _pitch = 48f, _distance = 150f;
    bool _dragging;
    // WHY: the level's "views" (demo-only camera hints in the level file): keys 1-9 jump to them, --view takes one
    // by id, --shots dir saves a frame of each and quits
    readonly List<(string id, float[] view, float fov)> _views = [];
    string _levelPath;

    string GrassMode => _terrain.Grass != null ? "blades" : "clumps";

    public override void _Ready()
    {
        _terrain = GetNode<Terrain>("Terrain");
        _camera = GetNode<Camera3D>("Camera");
        _info = GetNode<Label>("Ui/Info");
        _terrain.Generated += OnGenerated;
        (_yaw, _pitch) = (Yaw, Pitch);
        _terrain.ShowGrid = Grid;
        // WHY: compact FPS readout (F3 cycles)
        GetNodeOrNull("/root/DebugMenu")?.Set("style", 1);
        var args = OS.GetCmdlineUserArgs();
        string Arg(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1]
            : null;
        bool Flag(string name) => Array.IndexOf(args, name) >= 0;
        string levelArg = Arg("--level");
        ReadViews(levelArg ?? _terrain.LevelPath);
        ReadWaterFlags(Arg);
        OnGenerated();
        ReadRunFlags(args);

        // WHY: perf probes: --nossao, --noshadow, --nofog, --nodebugmenu
        var env = GetNode<WorldEnvironment>("WorldEnvironment").Environment;
        if (Flag("--nossao")) env.SsaoEnabled = false;
        if (Flag("--nofog")) env.FogEnabled = false;
        if (Flag("--noshadow")) GetNode<DirectionalLight3D>("Sun").ShadowEnabled = false;
        if (Flag("--nodebugmenu")) GetNodeOrNull<CanvasLayer>("/root/DebugMenu")?.Hide();
        // WHY: --skip a,b leaves out foliage meshes whose id starts with one of these, to see what each costs
        if (Arg("--skip") is { } skip) _terrain.HiddenFoliage = skip.Split(',', StringSplitOptions.RemoveEmptyEntries);
        // WHY: --clumps draws the foliage sets' grass clumps instead of the blades, to compare the two
        _levelPath = levelArg ?? _terrain.LevelPath;
        if (Flag("--clumps"))
        {
            _terrain.BladeGrass = false;
            if (levelArg == null) _terrain.LoadLevel(_levelPath);
        }
        // WHY: --treescale x scales the trees' version distances (the panel's Tree switch distance)
        if (Arg("--treescale") is { } treeScale)
        {
            _terrain.VersionScale = float.Parse(treeScale, System.Globalization.CultureInfo.InvariantCulture);
            if (levelArg == null) _terrain.LoadLevel(_levelPath);
        }
        // WHY: --level path loads another level (e.g. a perf variant); --palette id switches the palette
        if (levelArg != null) _terrain.LoadLevel(levelArg);
        if (Arg("--palette") is { } palette) _terrain.SetPalette(palette);
        // WHY: --view id or x,z,yaw,pitch,distance frames a shot; --nogrid hides the cell grid
        if ((Arg("--view") ?? View) is { Length: > 0 } view)
        {
            int named = _views.FindIndex(w => w.id == view);
            if (named >= 0) GoToView(named);
            else SetView(Array.ConvertAll(view.Split(','),
                s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)));
        }
        if (Bare) SetUi(false);
        if (Arg("--supersampling") is { } scale)
            Supersampling = float.Parse(scale, System.Globalization.CultureInfo.InvariantCulture);
        if (Supersampling != 1f)
            (GetViewport().Scaling3DScale, GetViewport().ScreenSpaceAA) = (Supersampling, Viewport.ScreenSpaceAAEnum.Smaa);
        if (Flag("--nogrid")) _terrain.ShowGrid = false;
        // WHY: --nofoliage hides foliage (render layer 2) from the camera, to review the ground paint
        if (Flag("--nofoliage")) _camera.CullMask &= ~2u;
        // WHY: --shape shows the bare land under a plain grid, to judge its form without paint or plants
        if (Flag("--shape")) _terrain.ShapeOnly = true;
        // WHY: --lighting id switches the lighting preset
        if (Arg("--lighting") is { } lighting) _terrain.SetLighting(lighting);
        SetupSky(Arg);
        BuildPanel();
        if ((Arg("--world") ?? World) is { Length: > 0 } world) StartWorld(world);
        if ((_tourPath = Arg("--tour")) != null) Tour();
    }

    void SetGrass(string mode)
    {
        _terrain.BladeGrass = mode == "blades";
        KeepCamera(() => _terrain.LoadLevel(_levelPath));
    }

    void KeepCamera(Action action)
    {
        var (focus, yaw, pitch, distance, fov) = (_focus, _yaw, _pitch, _distance, _camera.Fov);
        action();
        (_focus, _yaw, _pitch, _distance, _camera.Fov) = (focus, yaw, pitch, distance, fov);
        UpdateCamera();
    }

    /// <summary>
    /// Reads the level file's "views": [{ "id", "view": [x, z, yaw, pitch, distance, lift], "fov" }].
    /// </summary>
    void ReadViews(string levelPath)
    {
        _views.Clear();
        if (string.IsNullOrEmpty(levelPath) || !FileAccess.FileExists(levelPath)) return;
        try
        {
            var options = new System.Text.Json.JsonDocumentOptions
            {
                CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true,
            };
            using var doc = System.Text.Json.JsonDocument.Parse(FileAccess.GetFileAsString(levelPath), options);
            if (!doc.RootElement.TryGetProperty("views", out var views)) return;
            foreach (var e in views.EnumerateArray())
            {
                var view = new List<float>();
                foreach (var n in e.GetProperty("view").EnumerateArray()) view.Add(n.GetSingle());
                if (view.Count < 5) continue;
                _views.Add((e.TryGetProperty("id", out var id) ? id.GetString() : $"view{_views.Count + 1}",
                    view.ToArray(), e.TryGetProperty("fov", out var fov) ? fov.GetSingle() : 50f));
            }
        }
        catch (Exception e) { GD.PushWarning($"[Demo] views in {levelPath}: {e.Message}"); }
    }

    /// <summary>
    /// x, z, yaw, pitch, distance and optionally a lift: metres the focus sits above the ground (for low cameras).
    /// </summary>
    void SetView(float[] p)
    {
        _focus = new Vector3(p[0], (_terrain.World?.HeightAt(p[0], p[1]) ?? 0) + (p.Length > 5 ? p[5] : 0f), p[1]);
        (_yaw, _pitch, _distance) = (p[2], p[3], p[4]);
        UpdateCamera();
    }

    void GoToView(int i)
    {
        if (i < 0 || i >= _views.Count) return;
        _camera.Fov = _views[i].fov;
        _viewId = _views[i].id;
        SetView(_views[i].view);
    }

    void OnGenerated()
    {
        if (_terrain.World == null) return;
        _focus = new Vector3(_terrain.World.Size * 0.5f, 0, _terrain.World.Size * 0.5f);
        _distance = _terrain.World.Size * Zoom;
        UpdateCamera();
        if (GetNodeOrNull<global::Ocean.Ocean>("Ocean") is { } ocean) FitOcean(ocean);
        FitInlandWater();
        string issues = _terrain.Issues.Count == 0 ? "no issues" : string.Join("\n", _terrain.Issues);
        _info.Text = $"{_terrain.Level.Id}\n{issues}\n" +
                     "F1 options · 1-9 cameras · WASD move · RMB orbit · MMB pan · wheel zoom · G grid · B bare shape · H hide all";
    }

    public override void _Process(double delta)
    {
        if (StepFly(delta))
        {
            RefreshPanel(delta);
            ProcessRuns(delta);
            return;
        }
        // WHY: WASD moves the focus across the ground
        var pan = Scripted || OnWorldMap ? Vector2.Zero : new Vector2(
            (Input.IsKeyPressed(Key.D) ? 1 : 0) - (Input.IsKeyPressed(Key.A) ? 1 : 0),
            (Input.IsKeyPressed(Key.S) ? 1 : 0) - (Input.IsKeyPressed(Key.W) ? 1 : 0));
        if (pan != Vector2.Zero) _viewId = "free";
        RefreshPanel(delta);
        StepWorld(delta);
        if (pan != Vector2.Zero)
        {
            var basis = Basis.FromEuler(new Vector3(0, Mathf.DegToRad(_yaw), 0));
            _focus += basis * new Vector3(pan.X, 0, pan.Y) * _distance * (float)delta;
            UpdateCamera();
        }
        ProcessRuns(delta);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (Scripted) return;
        if (FlyInput(e)) return;
        switch (e)
        {
            case InputEventKey { Pressed: true, Echo: false } k:
                if (k.Keycode == Key.G) _terrain.ShowGrid = !_terrain.ShowGrid;
                else if (k.Keycode == Key.B) _terrain.ShapeOnly = !_terrain.ShapeOnly;
                else if (k.Keycode is >= Key.Key1 and <= Key.Key9) GoToView((int)(k.Keycode - Key.Key1));
                else if (k.Keycode == Key.H) SetUi(!GetNode<CanvasLayer>("Ui").Visible);
                break;
            case InputEventMouseButton mb:
                _viewId = "free";
                if (mb.ButtonIndex is MouseButton.Right or MouseButton.Middle) _dragging = mb.Pressed;
                else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelUp) _distance =
                    Mathf.Max(3f, _distance * 0.9f);
                else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelDown)
                    _distance = Mathf.Min(2000f, _distance * 1.1f);
                UpdateCamera();
                break;
            case InputEventMouseMotion mm when _dragging:
                if (Input.IsMouseButtonPressed(MouseButton.Middle))
                {
                    var basis = Basis.FromEuler(new Vector3(0, Mathf.DegToRad(_yaw), 0));
                    _focus += basis * new Vector3(-mm.Relative.X, 0, -mm.Relative.Y) * _distance * 0.0015f;
                }
                else
                {
                    _yaw -= mm.Relative.X * 0.3f;
                    _pitch = Mathf.Clamp(_pitch + mm.Relative.Y * 0.3f, 1f, 89f);
                }
                UpdateCamera();
                break;
        }
    }

    void SetUi(bool visible)
    {
        GetNode<CanvasLayer>("Ui").Visible = visible;
        GetNodeOrNull<CanvasLayer>("/root/DebugMenu")?.Visible = visible;
    }

    void UpdateCamera()
    {
        if (_flying) return;
        var dir = Basis.FromEuler(new Vector3(-Mathf.DegToRad(_pitch), Mathf.DegToRad(_yaw), 0)) * Vector3.Back;
        _camera.Position = _focus + dir * _distance;
        _camera.LookAt(_focus);
        _camera.Far = Mathf.Max(1000f, _distance * 6f);
    }
}
