using System.Diagnostics;
using Godot;

namespace Terrain;

/// <summary>
/// Laying out: each edit regenerates the plan on a worker thread for the current seed; the 3D preview.
/// </summary>
public partial class LayoutEditor
{
    /// <summary>
    /// The level and layout as the map and the 3D view lay them out: copies at a seed, fixed and without jitter in the
    /// authored view.
    /// </summary>
    public (LevelDefinition level, LayoutDefinition layout) Inputs(uint seed)
    {
        var level = Copy(Level);
        level.Seed = seed;
        var layout = Copy(Layout);
        if (Authored && layout.Graph != null)
        {
            layout.Graph.Orient = GraphOrient.Fixed;
            foreach (var p in layout.Graph.Places) p.Jitter = 0;
        }
        return (level, layout);
    }


    /// <summary>Runs work on a thread pool thread; the action it returns runs on the main thread.</summary>
    public void Background(Func<Action> work) => Task.Run(() =>
    {
        try { _main.Enqueue(work()); }
        catch (Exception e) { _main.Enqueue(() => GD.PushError($"[LayoutEditor] {e}")); }
    });

    void Regenerate()
    {
        _regenAt = -1;
        if (Layout == null) return;
        int ticket = ++_ticket, version = Version;
        var (level, layout) = Inputs(Seed);
        var palette = Palette;
        _status.Text = $"laying out seed {Seed}…";
        Background(() => LayOut(level, layout, palette, ticket, version));
    }

    /// <summary>On a worker thread: generates and draws the plan; the returned action shows it if current.</summary>
    Action LayOut(LevelDefinition level, LayoutDefinition layout, PaletteDefinition palette, int ticket, int version)
    {
        var clock = Stopwatch.StartNew();
        GenerationResult result;
        try { result = LevelGenerator.Generate(level, layout, Palette, Sets); }
        catch (Exception e) { return () => { if (ticket == _ticket) Failed(e); }; }
        var image = StageImages.Plan(result.World, palette, ImageScale, overlay: false);
        long ms = clock.ElapsedMilliseconds;
        return () => { if (ticket == _ticket) Generated(result, image, ms, version); };
    }

    void Generated(GenerationResult result, StageImages.Rgb rgb, long ms, int version)
    {
        Result = result;
        ResultVersion = version;
        var image = Image.CreateFromData(rgb.Width, rgb.Height, false, Image.Format.Rgb8, rgb.Pixels);
        if (Ground == null || Ground.GetWidth() != rgb.Width) Ground = ImageTexture.CreateFromImage(image);
        else Ground.Update(image);
        var s = Selected;
        ValidateSelection();
        // WHY: the inspector shows what the seed made (where a place landed, what a pocket holds); leave it be while
        // typing in it
        var focus = GetViewport().GuiGetFocusOwner();
        if (focus == null || !_inspector.IsAncestorOf(focus) || s != Selected) _inspector.Inspect(Selected);
        var plan = result.World.Plan;
        _status.Text = $"seed {Seed}"
            + (plan == null ? ""
            : $" · {plan.Turns} quarter turns{(plan.Mirrored ? ", mirrored" : "")} · attempt {plan.Attempt + 1}")
                       + $" · {ms} ms · {(result.Issues.Count == 0 ? "no issues" : $"{result.Issues.Count} issues")}"
                           + (_3d && _3dStale ? " · 3D out of date" : "");
        ShowIssues();
        Map.QueueRedraw();
    }

    void Failed(Exception e)
    {
        _status.Text = "laying out failed";
        _issues.Clear();
        _issues.SetItemCustomFgColor(_issues.AddItem(e.Message), new Color(1f, 0.4f, 0.35f));
        GD.PushError($"[LayoutEditor] {e}");
    }

    void ShowIssues()
    {
        _issues.Clear();
        foreach (var issue in Result.Issues) _issues.SetItemCustomFgColor(_issues.AddItem(issue),
            new Color(1f, 0.55f, 0.45f));
        foreach (var note in Plan?.Notes ?? []) _issues.SetItemCustomFgColor(_issues.AddItem(note),
            new Color(0.7f, 0.72f, 0.75f));
        if (Result.Issues.Count == 0) _issues.SetItemCustomFgColor(_issues.AddItem($"seed {Seed}: no issues"),
            new Color(0.55f, 0.9f, 0.55f));
    }

    /// <summary>Clicking an issue selects the place or path it names.</summary>
    void OnIssueClicked(long index)
    {
        string text = _issues.GetItemText((int)index);
        if (Graph == null) return;
        int path = Graph.Paths.FindIndex(p => text.Contains($"{p.From}-{p.To}"));
        if (path >= 0) { Select(new Selection(Pick.Path, Index: path)); return; }
        if (Graph.Places.Find(p => Names(text, p.Id)) is { } place) Select(new Selection(Pick.Place, place.Id));
    }

    public void SetSeed(uint seed)
    {
        Seed = Math.Max(1u, seed);
        _seedBox.SetValueNoSignal(Seed);
        _3dStale = true;
        Regenerate();
        if (_3d) Build3D();
    }

    void SetAuthored(bool on)
    {
        Authored = on;
        _3dStale = true;
        Regenerate();
        if (_3d) Build3D();
    }

    // WHY: ---- 3D

    void Show3D(bool on)
    {
        _3d = on;
        Map.Visible = !on;
        if (on) _sheet.Close();
        // WHY: the demo's keys and orbit camera only in 3D
        _demo.SetProcessUnhandledInput(on);
        _mapButton.SetPressedNoSignal(!on);
        _3dButton.SetPressedNoSignal(on);
        if (on && _3dStale) Build3D();
        _update3D.Visible = on;
    }

    void Build3D()
    {
        var (level, layout) = Inputs(Seed);
        _3dStale = false;
        _terrain.Apply(level, layout);
    }

    void OnTerrainGenerated()
    {
        // WHY: the demo's own reroll (R) picks a new seed: follow it
        if (_terrain.Level == null || _terrain.Level.Seed == Seed) return;
        Seed = _terrain.Level.Seed;
        _seedBox.SetValueNoSignal(Seed);
        Regenerate();
    }
}
