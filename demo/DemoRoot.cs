using System;
using Godot;

namespace Terrain.Demo;

/// <summary>
/// Demo: orbit camera around the terrain, with an options panel (F1, DemoOptions.cs) for level, grass, palette, lighting,
/// wind and render switches. Keys: 1-9 cameras, WASD move, G grid, H hide the UI.
/// `-- --shot path.png` saves one frame and quits (for reviewing changes without opening the editor).
/// </summary>
public partial class DemoRoot : Node3D
{

    // starting view: orbit angles in degrees, distance as a fraction of the map size
    [Export] public float Yaw { get; set; } = 35f;
    [Export] public float Pitch { get; set; } = 48f;
    [Export] public float Zoom { get; set; } = 0.75f;
    [Export] public bool Grid { get; set; } = true;

    Terrain _terrain;
    Camera3D _camera;
    Label _info;
    Vector3 _focus;
    float _yaw = 35f, _pitch = 48f, _distance = 150f;
    bool _dragging;
    readonly System.Collections.Generic.List<Node3D> _floaters = new();
    // shot mode: settle for 3 s, then average frame time over the next 3 s, save, quit
    double _shotClock = -1, _shotMeasured, _shotGpu, _shotCpu;
    int _shotSamples;
    string _shotPath;
    // the level's "views" (demo-only camera hints in the level file): keys 1-9 jump to them, --view takes one by id,
    // --shots dir saves a frame of each and quits
    readonly System.Collections.Generic.List<(string id, float[] view, float fov)> _views = new();
    string _shotsDir;
    int _shotsIndex = -1;
    double _shotsClock;
    bool _perf;
    int _perfIndex = -1, _perfSamples;
    double _perfClock, _perfGpu, _perfCpu, _budget;
    int _perfExit;
    // --gpugrass: the GPU grass field experiment (dev/gpu_grass) draws the clump grass instead of the instancer
    global::Terrain.Dev.GpuGrass _gpuGrass;
    bool _gpuOn;
    string _levelPath;
    global::Terrain.Core.Foliage.FoliageMeshSetDefinition _meshSet;

    public override void _Ready()
    {
        _terrain = GetNode<Terrain>("Terrain");
        _camera = GetNode<Camera3D>("Camera");
        _info = GetNode<Label>("Ui/Info");
        _terrain.Generated += OnGenerated;
        (_yaw, _pitch) = (Yaw, Pitch);
        _terrain.ShowGrid = Grid;
        GetNodeOrNull("/root/DebugMenu")?.Set("style", 1); // compact FPS readout (F3 cycles)
        var args = OS.GetCmdlineUserArgs();
        int levelArg = Array.IndexOf(args, "--level");
        ReadViews(levelArg >= 0 && levelArg + 1 < args.Length ? args[levelArg + 1] : _terrain.LevelPath);
        OnGenerated();
        int sh = Array.IndexOf(args, "--shots");
        if (sh >= 0 && sh + 1 < args.Length && _views.Count > 0) _shotsDir = args[sh + 1];
        _perf = Array.IndexOf(args, "--perf") >= 0;
        int bu = Array.IndexOf(args, "--budget");
        if (bu >= 0 && bu + 1 < args.Length) _budget = double.Parse(args[bu + 1], System.Globalization.CultureInfo.InvariantCulture);
        if (_shotsDir != null || _perf || Array.IndexOf(args, "--noui") >= 0)
        {
            GetNode<CanvasLayer>("Ui").Hide();
            // the FPS counter stays up (it is the point of a perf run); only --noui takes it down
            if (Array.IndexOf(args, "--noui") >= 0) GetNodeOrNull<CanvasLayer>("/root/DebugMenu")?.Hide();
            _terrain.ShowGrid = false;
        }

        int i = Array.IndexOf(args, "--shot");
        if (i >= 0 && i + 1 < args.Length)
        {
            _shotPath = args[i + 1];
            _shotClock = 0;
        }
        // perf probes: --nossao, --noshadow, --nofog, --nodebugmenu
        var env = GetNode<WorldEnvironment>("WorldEnvironment").Environment;
        if (Array.IndexOf(args, "--nossao") >= 0) env.SsaoEnabled = false;
        if (Array.IndexOf(args, "--nofog") >= 0) env.FogEnabled = false;
        if (Array.IndexOf(args, "--noshadow") >= 0) GetNode<DirectionalLight3D>("Sun").ShadowEnabled = false;
        if (Array.IndexOf(args, "--nodebugmenu") >= 0) GetNodeOrNull<CanvasLayer>("/root/DebugMenu")?.Hide();
        // --skip a,b leaves out foliage meshes whose id starts with one of these, to see what each costs
        int sk = Array.IndexOf(args, "--skip");
        if (sk >= 0 && sk + 1 < args.Length) _terrain.HiddenFoliage = args[sk + 1].Split(',', StringSplitOptions.RemoveEmptyEntries);
        // --gpugrass starts with the GPU grass field on (T toggles it)
        _levelPath = levelArg >= 0 && levelArg + 1 < args.Length ? args[levelArg + 1] : _terrain.LevelPath;
        if (Array.IndexOf(args, "--gpugrass") >= 0)
        {
            _gpuOn = true;
            HideClumps(true);
            if (levelArg < 0) _terrain.LoadLevel(_levelPath); // redraw without the clumps
        }
        // --treescale x scales the trees' version distances (the panel's Tree switch distance)
        int ts = Array.IndexOf(args, "--treescale");
        if (ts >= 0 && ts + 1 < args.Length)
        {
            global::Terrain.Surface.FoliageMeshes.VersionScale = float.Parse(args[ts + 1], System.Globalization.CultureInfo.InvariantCulture);
            _terrain.ReloadFoliageMeshes();
            if (levelArg < 0) _terrain.LoadLevel(_levelPath);
        }
        // --level path loads another level (e.g. a perf variant)
        int lv = Array.IndexOf(args, "--level");
        if (lv >= 0 && lv + 1 < args.Length) _terrain.LoadLevel(args[lv + 1]);
        // --palette id switches the palette
        int pa = Array.IndexOf(args, "--palette");
        if (pa >= 0 && pa + 1 < args.Length) _terrain.SetPalette(args[pa + 1]);
        // --view x,z,yaw,pitch,distance frames a shot; --nogrid hides the cell grid
        int v = Array.IndexOf(args, "--view");
        if (v >= 0 && v + 1 < args.Length)
        {
            int named = _views.FindIndex(w => w.id == args[v + 1]);
            if (named >= 0) GoToView(named);
            else SetView(Array.ConvertAll(args[v + 1].Split(','), s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)));
        }
        if (Array.IndexOf(args, "--nogrid") >= 0) _terrain.ShowGrid = false;
        // --nofoliage hides foliage (render layer 2) from the camera, to review the ground paint
        if (Array.IndexOf(args, "--nofoliage") >= 0) _camera.CullMask &= ~2u;
        // --lighting id switches the lighting preset
        int li = Array.IndexOf(args, "--lighting");
        if (li >= 0 && li + 1 < args.Length) _terrain.SetLighting(args[li + 1]);
        BuildPanel();
    }

    /// <summary>The clump grass meshes leave the instancer while the GPU grass field draws them, and come back after.</summary>
    void HideClumps(bool hide)
    {
        _meshSet ??= global::Terrain.Core.Level.LevelJson.Deserialize<global::Terrain.Core.Foliage.FoliageMeshSetDefinition>(FileAccess.GetFileAsString("res://data/foliage/meshes.json"));
        var grass = new System.Collections.Generic.HashSet<string>(global::Terrain.Dev.GpuGrass.GrassMeshes(_meshSet));
        var hidden = new System.Collections.Generic.List<string>(Array.FindAll(_terrain.HiddenFoliage, id => !grass.Contains(id)));
        if (hide) hidden.AddRange(grass);
        _terrain.HiddenFoliage = hidden.ToArray();
    }

    /// <summary>GPU grass field on or off; the level regenerates, the camera stays.</summary>
    void ToggleGpuGrass() => SetGrass(_gpuOn ? "clumps" : "GPU field");

    bool _grassOff;
    string GrassMode => _gpuOn ? "GPU field" : _grassOff ? "none" : "clumps";

    /// <summary>"clumps", "GPU field" or "none" (no blades at all, to see what the grass adds).</summary>
    void SetGrass(string mode)
    {
        _gpuOn = mode == "GPU field";
        _grassOff = mode == "none";
        HideClumps(mode != "clumps");
        KeepCamera(() => _terrain.LoadLevel(_levelPath));
    }

    void KeepCamera(Action action)
    {
        var (focus, yaw, pitch, distance, fov) = (_focus, _yaw, _pitch, _distance, _camera.Fov);
        action();
        (_focus, _yaw, _pitch, _distance, _camera.Fov) = (focus, yaw, pitch, distance, fov);
        UpdateCamera();
    }

    /// <summary>Reads the level file's "views": [{ "id", "view": [x, z, yaw, pitch, distance, lift], "fov" }].</summary>
    void ReadViews(string levelPath)
    {
        _views.Clear();
        if (string.IsNullOrEmpty(levelPath) || !FileAccess.FileExists(levelPath)) return;
        try
        {
            var options = new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true };
            using var doc = System.Text.Json.JsonDocument.Parse(FileAccess.GetFileAsString(levelPath), options);
            if (!doc.RootElement.TryGetProperty("views", out var views)) return;
            foreach (var e in views.EnumerateArray())
            {
                var view = new System.Collections.Generic.List<float>();
                foreach (var n in e.GetProperty("view").EnumerateArray()) view.Add(n.GetSingle());
                if (view.Count < 5) continue;
                _views.Add((e.TryGetProperty("id", out var id) ? id.GetString() : $"view{_views.Count + 1}", view.ToArray(),
                    e.TryGetProperty("fov", out var fov) ? fov.GetSingle() : 50f));
            }
        }
        catch (Exception e) { GD.PushWarning($"[Demo] views in {levelPath}: {e.Message}"); }
    }

    /// <summary>x, z, yaw, pitch, distance and optionally a lift: metres the focus sits above the ground (for low cameras).</summary>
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
        // a fresh field for every generated level (the old one frees its GPU resources as it leaves the tree)
        if (_gpuGrass != null) { _gpuGrass.QueueFree(); _gpuGrass = null; }
        if (_gpuOn)
        {
            _gpuGrass = new global::Terrain.Dev.GpuGrass();
            AddChild(_gpuGrass);
            _gpuGrass.Build(_terrain.World, _terrain.Foliage, _meshSet);
        }
        _focus = new Vector3(_terrain.World.Size * 0.5f, 0, _terrain.World.Size * 0.5f);
        _distance = _terrain.World.Size * Zoom;
        UpdateCamera();
        // the vendored ocean calms its waves, adds surf and tints the shallows from the ground under it
        var ocean = GetNodeOrNull<global::Ocean.Ocean>("Ocean");
        var w = _terrain.World;
        if (ocean != null)
        {
            ocean.SetSeaFloor(global::Ocean.Core.Shore.SeaFloor.FromHeights(w.Height, w.Samples, w.Samples, w.SampleSpacing,
                System.Numerics.Vector2.Zero, seaLevel: ocean.GlobalPosition.Y));
            ocean.ClearBodies();
            foreach (var body in WaterBodies()) ocean.AddBody(body);
            AddFloaters(ocean);
        }
        string issues = _terrain.Issues.Count == 0 ? "no issues" : string.Join("\n", _terrain.Issues);
        _info.Text = $"{_terrain.Level.Id}\n{issues}\n" +
                     "F1 options · 1-9 cameras · WASD move · RMB orbit · MMB pan · wheel zoom · G grid · H hide all";
    }

    /// <summary>The placements' waterline footprints, moved with their placed models, as the ocean's bodies.</summary>
    System.Collections.Generic.IEnumerable<global::Ocean.Core.Bodies.WaterBody> WaterBodies()
    {
        foreach (var p in _terrain.Placements)
        {
            var node = _terrain.PlacedNode(p.Id);
            if (node == null) continue;
            var xf = node.GlobalTransform;
            float scale = xf.Basis.Scale.X, yaw = node.GlobalRotation.Y;
            foreach (var f in p.Water)
            {
                var c = xf * new Vector3(f.At[0], 0, f.At[1]);
                var xz = new System.Numerics.Vector2(c.X, c.Z);
                float heading = yaw + Mathf.DegToRad(f.Heading);
                var body = f.Shape switch
                {
                    "box" => global::Ocean.Core.Bodies.WaterBody.Box(xz, heading, f.Length * scale, f.Beam * scale, f.Top),
                    "hull" => global::Ocean.Core.Bodies.WaterBody.Hull(xz, heading, f.Length * scale, f.Beam * scale, f.Draft, f.Top),
                    _ => global::Ocean.Core.Bodies.WaterBody.Circle(xz, f.Radius * scale, f.Top),
                };
                if (f.Shape != "hull") body.Skirt = f.Skirt;
                body.Reach = f.Reach;
                yield return body;
            }
        }
    }

    /// <summary>
    /// Placements with a hull footprint ride the water: each placed model goes under an Ocean.Floater, level at its place
    /// and yaw, that samples the water over the hull's footprint. The last generation's floaters go with it.
    /// </summary>
    void AddFloaters(global::Ocean.Ocean ocean)
    {
        foreach (var f in _floaters)
            if (IsInstanceValid(f)) f.QueueFree();
        _floaters.Clear();
        foreach (var p in _terrain.Placements)
        {
            var node = _terrain.PlacedNode(p.Id);
            var hull = p.Water.Find(f => f.Shape == "hull");
            if (node == null || hull == null) continue;
            // the footprint in the model's frame, unscaled: length along the hull's heading
            float scale = node.GlobalTransform.Basis.Scale.X;
            var turn = new Basis(Vector3.Up, Mathf.DegToRad(hull.Heading));
            var centre = new Vector2(hull.At[0], hull.At[1]) * scale;
            var corners = global::Ocean.Core.Floating.PlaneFit.Footprint(System.Numerics.Vector2.Zero,
                new System.Numerics.Vector2(hull.Length * scale, hull.Beam * scale));
            var points = Array.ConvertAll(corners, c =>
            {
                var r = turn * new Vector3(c.X, 0, c.Y);
                return centre + new Vector2(r.X, r.Z);
            });
            // placed before it enters the tree: it takes its heading and rest height in _Ready
            var floater = new global::Ocean.Floater
            {
                Name = $"{node.Name}Floater", Water = ocean, Points = points,
                Draft = node.GlobalPosition.Y - ocean.GlobalPosition.Y,
                Transform = new Transform3D(new Basis(Vector3.Up, node.Rotation.Y), node.Position),
            };
            node.GetParent().AddChild(floater);
            node.Reparent(floater);
            _floaters.Add(floater);
        }
    }

    public override void _Process(double delta)
    {
        // WASD moves the focus across the ground
        var pan = Scripted ? Vector2.Zero : new Vector2((Input.IsKeyPressed(Key.D) ? 1 : 0) - (Input.IsKeyPressed(Key.A) ? 1 : 0), (Input.IsKeyPressed(Key.S) ? 1 : 0) - (Input.IsKeyPressed(Key.W) ? 1 : 0));
        if (pan != Vector2.Zero) _viewId = "free";
        RefreshPanel(delta);
        if (pan != Vector2.Zero)
        {
            var basis = Basis.FromEuler(new Vector3(0, Mathf.DegToRad(_yaw), 0));
            _focus += basis * new Vector3(pan.X, 0, pan.Y) * _distance * (float)delta;
            UpdateCamera();
        }

        if (_shotsDir != null)
        {
            // every view of the level: 2.5 s to settle at first, then 1 s at each view before its frame is saved
            _shotsClock += delta;
            if (_shotsIndex < 0 && _shotsClock > 2.5) { _shotsIndex = 0; _shotsClock = 0; GoToView(0); }
            else if (_shotsIndex >= 0 && _shotsClock > 1.0)
            {
                GetViewport().GetTexture().GetImage().SavePng($"{_shotsDir}/{_terrain.Level.Id}_{_views[_shotsIndex].id}.png");
                _shotsClock = 0;
                if (++_shotsIndex >= _views.Count) { GetTree().Quit(); _shotsDir = null; }
                else GoToView(_shotsIndex);
            }
        }

        if (_perf)
        {
            // --perf: GPU render time at every view of the level (or the starting camera), then quit. 2.5 s for the
            // level to settle, then at each view 1 s to settle and 1.5 s averaged.
            var rid = GetViewport().GetViewportRid();
            _perfClock += delta;
            if (_perfIndex < 0)
            {
                if (_perfClock > 2.5)
                {
                    RenderingServer.ViewportSetMeasureRenderTime(rid, true);
                    var counts = new System.Collections.Generic.List<(string id, int n)>();
                    foreach (var (id, list) in _terrain.Foliage.ByMesh) counts.Add((id, list.Count));
                    counts.Sort((a, b) => b.n.CompareTo(a.n));
                    GD.Print("[Perf] instances: " + string.Join(", ", counts.ConvertAll(c => $"{c.id} {c.n}")));
                    _perfIndex = 0; _perfClock = 0;
                    if (_views.Count > 0) GoToView(0);
                }
            }
            else
            {
                if (_perfClock > 1.0) { _perfGpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid); _perfCpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid); _perfSamples++; }
                if (_perfClock > 2.5)
                {
                    string view = _views.Count > 0 ? _views[_perfIndex].id : "start";
                    double gpu = _perfGpu / _perfSamples, cpu = _perfCpu / _perfSamples;
                    // --budget ms: the board camera (view "board", or the starting camera) must render within it, GPU + CPU
                    string verdict = "";
                    if (_budget > 0 && view is "board" or "start")
                    {
                        bool over = gpu + cpu > _budget;
                        verdict = over ? $"  OVER BUDGET ({gpu + cpu:F2} > {_budget:F2} ms)" : $"  within budget ({gpu + cpu:F2} <= {_budget:F2} ms)";
                        if (over) _perfExit = 1;
                    }
                    GD.Print($"[Perf] {_terrain.Level.Id} {view}: GPU {gpu:F2} ms, CPU {cpu:F2} ms, " +
                             $"{Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame) / 1e6:F2} M primitives, {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)} draw calls{verdict}");
                    (_perfGpu, _perfCpu, _perfSamples, _perfClock) = (0, 0, 0, 0);
                    if (++_perfIndex >= Math.Max(1, _views.Count)) { _perf = false; GetTree().Quit(_perfExit); }
                    else GoToView(_perfIndex);
                }
            }
        }

        if (_shotClock >= 0)
        {
            _shotClock += delta;
            var vp = GetViewport().GetViewportRid();
            if (_shotSamples == 0) RenderingServer.ViewportSetMeasureRenderTime(vp, true);
            if (_shotClock > 3)
            {
                _shotMeasured += delta; _shotSamples++;
                _shotGpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(vp);
                _shotCpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(vp);
            }
            if (_shotClock > 6)
            {
                GetViewport().GetTexture().GetImage().SavePng(_shotPath);
                double ms = _shotMeasured / _shotSamples * 1000;
                GD.Print($"[Demo] {1000 / ms:F0} fps ({ms:F2} ms), GPU {_shotGpu / _shotSamples:F2} ms, CPU {_shotCpu / _shotSamples:F2} ms, {Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame) / 1e6:F2} M primitives, {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)} draw calls");
                if (IsInstanceValid(_gpuGrass))
                {
                    _gpuGrass.ReadStats();
                    GD.Print($"[Demo] GPU grass: {_gpuGrass.Stats.hi} near, {_gpuGrass.Stats.lo} far blades, overflow bits {_gpuGrass.Stats.overflow}");
                }
                GetTree().Quit();
                _shotClock = -1;
            }
        }
    }

    /// <summary>A shot or perf run: the camera is the command line's, and stray input on the window must not move it.</summary>
    bool Scripted => _shotPath != null || _shotsDir != null || _perf;

    public override void _UnhandledInput(InputEvent e)
    {
        if (Scripted) return;
        switch (e)
        {
            case InputEventKey { Pressed: true, Echo: false } k:
                if (k.Keycode == Key.G) _terrain.ShowGrid = !_terrain.ShowGrid;
                else if (k.Keycode >= Key.Key1 && k.Keycode <= Key.Key9) GoToView((int)(k.Keycode - Key.Key1));
                else if (k.Keycode == Key.H) GetNode<CanvasLayer>("Ui").Visible = !GetNode<CanvasLayer>("Ui").Visible;
                break;
            case InputEventMouseButton mb:
                _viewId = "free";
                if (mb.ButtonIndex is MouseButton.Right or MouseButton.Middle) _dragging = mb.Pressed;
                else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelUp) _distance = Mathf.Max(3f, _distance * 0.9f);
                else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelDown) _distance = Mathf.Min(2000f, _distance * 1.1f);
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

    void UpdateCamera()
    {
        var dir = Basis.FromEuler(new Vector3(-Mathf.DegToRad(_pitch), Mathf.DegToRad(_yaw), 0)) * Vector3.Back;
        _camera.Position = _focus + dir * _distance;
        _camera.LookAt(_focus);
        _camera.Far = Mathf.Max(1000f, _distance * 6f);
    }
}
