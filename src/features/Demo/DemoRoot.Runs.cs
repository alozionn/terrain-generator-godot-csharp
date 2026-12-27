using Godot;

namespace Terrain;

/// <summary>
/// The demo's scripted runs, for reviewing changes without opening the editor: <c>--shot path.png</c> (one frame and
/// its average cost), <c>--shots dir</c> (a frame at every view of the level), <c>--perf [--budget ms]</c> (GPU and
/// CPU render time at every view). Each quits when done; <c>--noui</c> hides the text and the FPS counter.
/// </summary>
public partial class DemoRoot
{
    // WHY: shot mode: settle for 3 s, then average frame time over the next 3 s, save, quit
    double _shotClock = -1, _shotMeasured, _shotGpu, _shotCpu;
    int _shotSamples;
    string _shotPath;
    string _shotsDir;
    int _shotsIndex = -1;
    double _shotsClock;
    bool _perf;
    int _perfIndex = -1, _perfSamples;
    double _perfClock, _perfGpu, _perfCpu, _budget;
    int _perfExit;

    /// <summary>
    /// A shot or perf run: the camera is the command line's, and stray input on the window must not move it.
    /// </summary>
    bool Scripted => _shotPath != null || _shotsDir != null || _perf || _flickerPath != null || _popDir != null;

    void ReadRunFlags(string[] args)
    {
        int sh = Array.IndexOf(args, "--shots");
        if (sh >= 0 && sh + 1 < args.Length && _views.Count > 0) _shotsDir = args[sh + 1];
        _perf = Array.IndexOf(args, "--perf") >= 0;
        int bu = Array.IndexOf(args, "--budget");
        if (bu >= 0 && bu + 1 < args.Length)
            _budget = double.Parse(args[bu + 1], System.Globalization.CultureInfo.InvariantCulture);
        bool noUi = Array.IndexOf(args, "--noui") >= 0;
        if (_shotsDir != null || _perf || noUi)
        {
            GetNode<CanvasLayer>("Ui").Hide();
            // WHY: the FPS counter stays up (it is the point of a perf run); only --noui takes it down
            if (noUi) GetNodeOrNull<CanvasLayer>("/root/DebugMenu")?.Hide();
            _terrain.ShowGrid = false;
        }
        ReadFlickerFlags(args);
        ReadPopFlags(args);
        int i = Array.IndexOf(args, "--shot");
        if (i >= 0 && i + 1 < args.Length)
        {
            _shotPath = args[i + 1];
            _shotClock = 0;
        }
    }

    void ProcessRuns(double delta)
    {
        if (_shotsDir != null) StepShots(delta);
        if (_perf) StepPerf(delta);
        if (_shotClock >= 0) StepShot(delta);
        if (_flickerPath != null) StepFlicker(delta);
        if (_popDir != null) StepPop();
    }

    /// <summary>
    /// Every view of the level: 2.5 s to settle at first, then 1 s at each view before its frame is saved.
    /// </summary>
    void StepShots(double delta)
    {
        _shotsClock += delta;
        if (_shotsIndex < 0 && _shotsClock > 2.5)
        {
            _shotsIndex = 0;
            _shotsClock = 0;
            GoToView(0);
        }
        else if (_shotsIndex >= 0 && _shotsClock > 1.0)
        {
            GetViewport().GetTexture().GetImage()
                .SavePng($"{_shotsDir}/{_terrain.Level.Id}_{_views[_shotsIndex].id}.png");
            _shotsClock = 0;
            if (++_shotsIndex >= _views.Count)
            {
                GetTree().Quit();
                _shotsDir = null;
            }
            else GoToView(_shotsIndex);
        }
    }

    /// <summary>
    /// GPU render time at every view of the level (or the starting camera), then quit. 2.5 s for the level to settle,
    /// then at each view 1 s to settle and 1.5 s averaged.
    /// </summary>
    void StepPerf(double delta)
    {
        var rid = GetViewport().GetViewportRid();
        _perfClock += delta;
        if (_perfIndex < 0)
        {
            if (_perfClock <= 2.5) return;
            RenderingServer.ViewportSetMeasureRenderTime(rid, true);
            var counts = new List<(string id, int n)>();
            foreach (var (id, list) in _terrain.Foliage.ByMesh) counts.Add((id, list.Count));
            counts.Sort((a, b) => b.n.CompareTo(a.n));
            GD.Print("[Perf] instances: " + string.Join(", ", counts.ConvertAll(c => $"{c.id} {c.n}")));
            _perfIndex = 0;
            _perfClock = 0;
            if (_views.Count > 0) GoToView(0);
            return;
        }
        if (_perfClock > 1.0)
        {
            _perfGpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid);
            _perfCpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid);
            _perfSamples++;
        }
        if (_perfClock <= 2.5) return;
        string view = _views.Count > 0 ? _views[_perfIndex].id : "start";
        double gpu = _perfGpu / _perfSamples, cpu = _perfCpu / _perfSamples;
        // WHY: --budget ms: the board camera (view "board", or the starting camera) must render within it, GPU + CPU
        string verdict = "";
        if (_budget > 0 && view is "board" or "start")
        {
            bool over = gpu + cpu > _budget;
            verdict = over
                ? $"  OVER BUDGET ({gpu + cpu:F2} > {_budget:F2} ms)"
                : $"  within budget ({gpu + cpu:F2} <= {_budget:F2} ms)";
            if (over) _perfExit = 1;
        }
        GD.Print($"[Perf] {_terrain.Level.Id} {view}: GPU {gpu:F2} ms, CPU {cpu:F2} ms, {Primitives()}{verdict}");
        (_perfGpu, _perfCpu, _perfSamples, _perfClock) = (0, 0, 0, 0);
        if (++_perfIndex >= Math.Max(1, _views.Count))
        {
            _perf = false;
            GetTree().Quit(_perfExit);
        }
        else GoToView(_perfIndex);
    }

    /// <summary>Settles for 3 s, averages frame time over the next 3 s, saves the frame and quits.</summary>
    void StepShot(double delta)
    {
        _shotClock += delta;
        var vp = GetViewport().GetViewportRid();
        if (_shotSamples == 0) RenderingServer.ViewportSetMeasureRenderTime(vp, true);
        if (_shotClock > 3 && _sky != null) _sky.Effect.Profile = true;
        if (_shotClock > 3)
        {
            _shotMeasured += delta;
            _shotSamples++;
            _shotGpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(vp);
            _shotCpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(vp);
        }
        if (_shotClock <= 6) return;
        GetViewport().GetTexture().GetImage().SavePng(_shotPath);
        double ms = _shotMeasured / _shotSamples * 1000;
        GD.Print($"[Demo] {1000 / ms:F0} fps ({ms:F2} ms), GPU {_shotGpu / _shotSamples:F2} ms, " +
                 $"CPU {_shotCpu / _shotSamples:F2} ms, {Primitives()}");
        if (_sky != null && _sky.Active) GD.Print($"[Sky] {_sky.Effect.ProfileReport()}");
        if (_terrain.Grass is { } grass)
        {
            grass.ReadStats();
            var (near, far, overflow) = grass.Stats;
            GD.Print($"[Demo] grass: {near} near, {far} far blades, overflow bits {overflow}");
        }
        GetTree().Quit();
        _shotClock = -1;
    }

    static string Primitives() =>
        $"{Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame) / 1e6:F2} M primitives, " +
        $"{Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)} draw calls";
}
