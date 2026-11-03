using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Godot;
using Terrain.Core.Debug;
using Terrain.Core.Foliage;
using Terrain.Core.Generation;
using Terrain.Core.Level;
using Terrain.Core.World;
using NVec = System.Numerics.Vector2;

namespace Terrain.Dev;

public enum Pick { Graph, Place, Path, Pocket, Content, Piece }

/// <summary>
/// What the inspector shows and the map highlights: the graph, a place (by id), a path (by index into the graph's
/// paths), a laid-out pocket (by its planned id), a pocket content (by id), or a set piece (by index, with the kind and
/// id of whatever owns it: a place, a pocket or a content).
/// </summary>
public sealed record Selection(Pick Kind, string Id = null, int Index = -1, Pick Owner = Pick.Graph)
{
    public static readonly Selection Graph = new(Pick.Graph);
}

/// <summary>
/// The layout editor: a level's layout graph drawn over its ground as one seed lays it out. Places, paths, set pieces
/// and pocket contents are moved on the map and edited in the inspector; every change is laid out again in the
/// background, so the map always shows what the generator makes of it, issues included. Flip through seeds one by one
/// or a sheet at a time, see the authored plan untouched, look at it in 3D (the demo scene, same keys), and save the
/// layout back to its JSON.
/// godot --path . res://dev/layout_editor.tscn -- --level res://data/levels/coast_road.json [--seed 5] [--select camp] [--sheet] [--3d]
/// </summary>
public partial class LayoutEditor : Node
{
    const string DataRoot = "res://data";
    /// <summary>Pixels per height sample in the ground image under the map.</summary>
    const int ImageScale = 4;

    public LevelDefinition Level { get; private set; }
    public LayoutDefinition Layout { get; private set; }
    public GraphDefinition Graph => Layout?.Graph;
    public PaletteDefinition Palette { get; private set; }
    public GenerationResult Result { get; private set; }
    public GraphPlan Plan => Result?.World.Plan;
    /// <summary>The ground under the map: bands, walls dimmed, roads.</summary>
    public ImageTexture Ground { get; private set; }
    public uint Seed { get; private set; } = 1;
    /// <summary>Lay the plan out as authored (not turned, no jitter) instead of as the seed would.</summary>
    public bool Authored { get; private set; }
    public Selection Selected { get; private set; } = Selection.Graph;
    /// <summary>Counts changes to the layout; <see cref="ResultVersion"/> is the count the shown result was made from.</summary>
    public int Version { get; private set; }
    public int ResultVersion { get; private set; } = -1;
    public float MapSize => Result?.World.Size ?? Level?.Size ?? 200f;
    public float CellSize => Result?.World.CellSize ?? Level?.CellSize ?? 2f;
    /// <summary>The level's regional foliage sets, the biomes a place can ask for.</summary>
    public string[] Biomes => Result?.World.BiomeIds ?? Array.Empty<string>();
    public (int turns, bool mirrored) Turning => Plan is { } p ? (p.Turns, p.Mirrored) : (0, false);
    bool Dirty => _history.Count > 0 && _history[_historyAt] != _saved;

    string _levelPath;
    List<FoliageSetDefinition> _sets = new();
    // undo: the layout as JSON after each change; _historyAt is the one shown
    readonly List<string> _history = new();
    int _historyAt;
    string _lastKey, _saved;
    ulong _lastEditMs;
    int _ticket;
    double _regenAt = -1;
    // work finished on a background thread, run on the main thread
    readonly ConcurrentQueue<Action> _main = new();

    Node3D _demo;
    Terrain _terrain;
    bool _3d, _3dStale = true;

    MapView _map;
    Inspector _inspector;
    SeedSheet _sheet;
    ItemList _issues;
    Label _status;
    SpinBox _seedBox;
    Button _saveButton, _mapButton, _3dButton, _update3D;
    CheckBox _authoredBox;
    OptionButton _levels;
    readonly List<string> _levelPaths = new();
    FileDialog _sceneDialog;
    Action<string> _sceneChosen;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        string Arg(string name, string fallback) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback; }

        // the 3D view is the demo scene: same terrain node, ocean, camera and keys (it loads --level itself)
        _demo = GD.Load<PackedScene>("res://demo/main.tscn").Instantiate<Node3D>();
        _terrain = _demo.GetNode<Terrain>("Terrain");
        _terrain.LevelPath = "";
        AddChild(_demo);
        _demo.GetNode<CanvasLayer>("Ui").Visible = false;
        _terrain.Generated += OnTerrainGenerated;

        BuildUi();
        Load(Arg("--level", "res://data/levels/coast_road.json"));
        if (args.Contains("--seed")) SetSeed(uint.Parse(Arg("--seed", "1")));
        _3dStale = _terrain.World == null || _terrain.Level?.Id != Level?.Id || _terrain.Level?.Seed != Seed;
        if (Arg("--select", null) is { } select)
        {
            var parts = select.Split('/');
            Select(parts.Length == 2 && Graph?.Place(parts[0]) is { } owner
                ? new Selection(Pick.Piece, parts[0], owner.Placements.FindIndex(p => p.Id == parts[1]), Pick.Place)
                : new Selection(Pick.Place, parts[0]));
        }
        Show3D(args.Contains("--3d"));
        if (args.Contains("--sheet")) _sheet.Open(Seed);
    }

    public override void _Process(double delta)
    {
        while (_main.TryDequeue(out var action)) action();
        if (_regenAt >= 0 && Time.GetTicksMsec() / 1000.0 >= _regenAt) Regenerate();
    }

    public override void _Input(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } k) return;
        bool typing = GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit;
        bool handled = true;
        if (k.CtrlPressed && k.Keycode == Key.S) Save();
        else if (typing) handled = false;
        else if (k.CtrlPressed && k.Keycode == Key.Z) { if (k.ShiftPressed) Redo(); else Undo(); }
        else if (k.CtrlPressed && k.Keycode == Key.Y) Redo();
        else if (k.Keycode == Key.Tab && !k.Echo) Show3D(!_3d);
        else if (k.Keycode == Key.Bracketleft) SetSeed(Math.Max(1, Seed - 1));
        else if (k.Keycode == Key.Bracketright) SetSeed(Seed + 1);
        else handled = false;
        if (handled) GetViewport().SetInputAsHandled();
    }

    // ---- loading and saving

    void Load(string path)
    {
        var level = Read<LevelDefinition>(path);
        var layout = level == null ? null : Read<LayoutDefinition>($"{DataRoot}/layouts/{level.Layout}.json");
        var palette = level == null ? null : Read<PaletteDefinition>($"{DataRoot}/palettes/{level.Palette}.json");
        if (layout == null || palette == null)
        {
            _status.Text = $"can't open {path}";
            return;
        }
        _levelPath = path;
        Level = level;
        Layout = layout;
        Palette = palette;
        _sets = level.Foliage.Select(id => Read<FoliageSetDefinition>($"{DataRoot}/foliage/sets/{id}.json")).Where(s => s != null).ToList();
        Seed = level.Seed;
        _seedBox.SetValueNoSignal(Seed);
        _history.Clear();
        _history.Add(LevelJson.Serialize(Layout));
        _historyAt = 0;
        _saved = _history[0];
        _lastKey = null;
        Result = null;
        Ground = null;
        Selected = Selection.Graph;
        _3dStale = true;
        _map.FitPending = true;
        FillLevels();
        Changed(true);
        Regenerate();
    }

    /// <summary>Writes the layout back to its file (fields at their defaults left out; JSON comments are not kept, notes are).</summary>
    public void Save()
    {
        if (Layout == null) return;
        string path = $"{DataRoot}/layouts/{Level.Layout}.json";
        if (!WriteFile(path, LevelJson.SerializeCompact(Layout))) return;
        _saved = _history[_historyAt];
        UpdateTitle();
        _status.Text = $"saved {path}";
    }

    /// <summary>Saves the layout and a copy of the level under a new id, and goes on editing those.</summary>
    void SaveAs(string id)
    {
        id = id.Trim();
        if (!Regex.IsMatch(id, "^[a-z0-9_]+$")) { _status.Text = "ids are lower-case letters, digits and _"; return; }
        string layoutPath = $"{DataRoot}/layouts/{id}.json", levelPath = $"{DataRoot}/levels/{id}.json";
        if (FileAccess.FileExists(layoutPath) || FileAccess.FileExists(levelPath)) { _status.Text = $"'{id}' is taken"; return; }
        Layout.Id = id;
        var level = Copy(Level);
        level.Id = id;
        level.Layout = id;
        if (!WriteFile(layoutPath, LevelJson.SerializeCompact(Layout)) || !WriteFile(levelPath, LevelJson.SerializeCompact(level))) return;
        Level = level;
        _levelPath = levelPath;
        _history[_historyAt] = LevelJson.Serialize(Layout);
        _saved = _history[_historyAt];
        FillLevels();
        UpdateTitle();
        _status.Text = $"saved {layoutPath} and {levelPath}";
    }

    bool WriteFile(string path, string text)
    {
        using var f = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        if (f == null)
        {
            _status.Text = $"can't write {path}: {FileAccess.GetOpenError()}";
            return false;
        }
        f.StoreString(text + "\n");
        return true;
    }

    static T Read<T>(string path) where T : class, new()
    {
        if (!FileAccess.FileExists(path))
        {
            GD.PushError($"[LayoutEditor] missing file: {path}");
            return null;
        }
        try { return LevelJson.Deserialize<T>(FileAccess.GetFileAsString(path)); }
        catch (Exception e)
        {
            GD.PushError($"[LayoutEditor] {path}: {e.Message}");
            return null;
        }
    }

    static T Copy<T>(T value) where T : new() => LevelJson.Deserialize<T>(LevelJson.Serialize(value));

    // ---- edits and undo

    /// <summary>
    /// Makes a change to the layout as one undo step (changes with the same key within a second merge into one, so
    /// a spin box's clicks are one step; a null key never merges), then lays it out again.
    /// </summary>
    public void Edit(string key, Action change, bool rebuildInspector = false)
    {
        change();
        Commit(key, rebuildInspector);
    }

    /// <summary>Records the layout as it is now (after the map changed it directly while dragging).</summary>
    public void Commit(string key, bool rebuildInspector = true)
    {
        string json = LevelJson.Serialize(Layout);
        if (json == _history[_historyAt])
        {
            if (rebuildInspector) _inspector.Inspect(Selected);
            return;
        }
        ulong now = Time.GetTicksMsec();
        bool merge = key != null && key == _lastKey && now - _lastEditMs < 1000 && _historyAt > 0;
        _history.RemoveRange(_historyAt + 1, _history.Count - _historyAt - 1);
        if (merge) _history[_historyAt] = json;
        else
        {
            _history.Add(json);
            _historyAt++;
        }
        _lastKey = key;
        _lastEditMs = now;
        Changed(rebuildInspector);
    }

    public void Undo()
    {
        if (_historyAt == 0) return;
        _historyAt--;
        Restore();
    }

    public void Redo()
    {
        if (_historyAt >= _history.Count - 1) return;
        _historyAt++;
        Restore();
    }

    void Restore()
    {
        Layout = LevelJson.Deserialize<LayoutDefinition>(_history[_historyAt]);
        _lastKey = null;
        Changed(true);
    }

    void Changed(bool rebuildInspector)
    {
        Version++;
        _3dStale = true;
        ValidateSelection();
        if (rebuildInspector) _inspector.Inspect(Selected);
        UpdateTitle();
        _map.QueueRedraw();
        // lay out again once the edits pause
        _regenAt = Time.GetTicksMsec() / 1000.0 + 0.15;
    }

    public void Select(Selection s)
    {
        Selected = s ?? Selection.Graph;
        ValidateSelection();
        _inspector.Inspect(Selected);
        _map.QueueRedraw();
    }

    void ValidateSelection()
    {
        var s = Selected;
        bool ok = s.Kind switch
        {
            Pick.Place => Graph?.Place(s.Id) != null,
            Pick.Path => Graph != null && s.Index >= 0 && s.Index < Graph.Paths.Count,
            Pick.Pocket => Plan?.Place(s.Id) is { Role: PlaceRole.Pocket },
            Pick.Content => Graph?.Pockets.Contents.Any(c => c.Id == s.Id) == true,
            Pick.Piece => PiecesOf(s.Owner, s.Id).pieces is { } list && s.Index >= 0 && s.Index < list.Count,
            _ => true,
        };
        if (!ok) Selected = s.Kind == Pick.Piece && PiecesOf(s.Owner, s.Id).pieces != null ? new Selection(s.Owner, s.Id) : Selection.Graph;
    }

    // ---- the operations the map and inspector offer

    public void AddGraph()
    {
        if (Layout == null || Graph != null) return;
        Edit(null, () => Layout.Graph = new GraphDefinition
        {
            Orient = GraphOrient.Any,
            Places =
            {
                new PlaceDefinition { Id = "entrance", Role = PlaceRole.Entrance, At = new[] { 0.5f, 0.82f }, Height = Layout.Falloff.LandHeight },
                new PlaceDefinition { Id = "exit", Role = PlaceRole.Exit, At = new[] { 0.5f, 0.18f }, Height = Layout.Falloff.LandHeight },
            },
            Paths = { new PathDefinition { From = "entrance", To = "exit", Width = 10, Road = 3 } },
        }, true);
    }

    public void AddPlace(PlaceRole role, NVec at)
    {
        if (Graph == null) return;
        var def = new PlaceDefinition
        {
            Id = Graph.FreeId(role.ToString().ToLowerInvariant()), Role = role, At = Unanchor(at),
            Radius = role == PlaceRole.Board ? 18f : 9f, Height = Layout.Falloff.LandHeight,
        };
        if (role == PlaceRole.Board) def.Board = NewBoard(def);
        Edit(null, () => Graph.Places.Add(def));
        Select(new Selection(Pick.Place, def.Id));
    }

    public void DuplicatePlace(string id)
    {
        if (Graph?.Place(id) is not { } def) return;
        var copy = Copy(def);
        copy.Id = Graph.FreeId(def.Id);
        copy.At = new[] { Math.Clamp(def.At[0] + 0.05f, 0f, 1f), Math.Clamp(def.At[1] + 0.05f, 0f, 1f) };
        Edit(null, () => Graph.Places.Add(copy));
        Select(new Selection(Pick.Place, copy.Id));
    }

    public static ZoneDefinition NewBoard(PlaceDefinition place) => new()
    {
        Cells = new[] { 14, 12 }, Height = new[] { place.Height - 0.2f, place.Height + 0.2f }, Corner = 4, Ragged = 3, Blend = 6,
    };

    public void RenamePlace(string from, string to)
    {
        to = to.Trim();
        if (from == to) return;
        if (Graph?.Place(to) != null || string.IsNullOrEmpty(to)) { _status.Text = $"can't rename '{from}' to '{to}': empty or taken"; return; }
        Edit(null, () => Graph.RenamePlace(from, to));
        Select(new Selection(Pick.Place, to));
    }

    public void AddPath(string from, string to)
    {
        if (Graph == null || from == to) return;
        int existing = Graph.Paths.FindIndex(p => (p.From == from && p.To == to) || (p.From == to && p.To == from));
        if (existing < 0)
        {
            Edit(null, () => Graph.Paths.Add(new PathDefinition { From = from, To = to, Width = 8, Road = 2, Wander = 0.15f }));
            existing = Graph.Paths.Count - 1;
        }
        Select(new Selection(Pick.Path, Index: existing));
    }

    public void StartConnect(string from) => _map.StartConnect(from);

    public void AddContent()
    {
        if (Graph == null) return;
        string id = "content";
        for (int k = 2; Graph.Pockets.Contents.Any(c => c.Id == id); k++) id = "content" + k;
        Edit(null, () => Graph.Pockets.Contents.Add(new PocketContentDefinition { Id = id }));
        Select(new Selection(Pick.Content, id));
    }

    /// <summary>
    /// The set pieces something owns (a place's, the content a pocket picked this seed, a content's) and the frame
    /// they are laid out in on the map: null when it isn't on the map this seed.
    /// </summary>
    public (List<PlacementDefinition> pieces, PlannedPlace frame) PiecesOf(Pick kind, string id)
    {
        switch (kind)
        {
            case Pick.Place when Graph?.Place(id) is { } def:
                return (def.Placements, Plan?.Place(id) ?? PreviewFrame(def));
            case Pick.Pocket when Plan?.Place(id) is { Role: PlaceRole.Pocket } pocket:
                var content = Graph?.Pockets.Contents.Find(c => c.Id == pocket.Content);
                return content == null ? (null, null) : (content.Placements, pocket);
            case Pick.Content when Graph?.Pockets.Contents.Find(c => c.Id == id) is { } c:
                // shown in the first pocket that picked it, if any did this seed
                return (c.Placements, Plan?.Places.Find(p => p.Role == PlaceRole.Pocket && p.Content == id));
        }
        return (null, null);
    }

    public void AddPiece(Pick ownerKind, string ownerId, string scene, NVec? at)
    {
        var (pieces, frame) = PiecesOf(ownerKind, ownerId);
        if (pieces == null || string.IsNullOrEmpty(scene)) return;
        string name = System.IO.Path.GetFileNameWithoutExtension(scene).ToLowerInvariant(), id = name;
        for (int k = 2; pieces.Any(p => p.Id == id); k++) id = name + k;
        var offset = at is { } m && frame != null ? Local(frame, m) : NVec.Zero;
        var piece = new PlacementDefinition { Id = id, Scene = scene, Cells = new[] { 2, 2 }, Offset = new[] { Round(offset.X, 0.25f), Round(offset.Y, 0.25f) } };
        Edit(null, () => pieces.Add(piece));
        Select(new Selection(Pick.Piece, ownerId, pieces.Count - 1, ownerKind));
    }

    public void RotatePiece(float degrees)
    {
        var s = Selected;
        if (s.Kind != Pick.Piece || PiecesOf(s.Owner, s.Id).pieces is not { } pieces) return;
        Edit("rotate", () => pieces[s.Index].Rotation = ((pieces[s.Index].Rotation + degrees) % 360f + 360f) % 360f, true);
    }

    public void DeleteSelection()
    {
        var s = Selected;
        switch (s.Kind)
        {
            case Pick.Place:
                Edit(null, () => Graph.RemovePlace(s.Id));
                Select(Selection.Graph);
                break;
            case Pick.Path:
                Edit(null, () => Graph.Paths.RemoveAt(s.Index));
                Select(Selection.Graph);
                break;
            case Pick.Content:
                Edit(null, () => Graph.Pockets.Contents.RemoveAll(c => c.Id == s.Id));
                Select(Selection.Graph);
                break;
            case Pick.Piece when PiecesOf(s.Owner, s.Id).pieces is { } pieces:
                Edit(null, () => pieces.RemoveAt(s.Index));
                Select(new Selection(s.Owner, s.Id));
                break;
        }
    }

    /// <summary>Asks for a model or scene under res://, then calls back with its path.</summary>
    public void PickScene(Action<string> chosen)
    {
        _sceneChosen = chosen;
        _sceneDialog.PopupCentered(new Vector2I(1000, 650));
    }

    // ---- map coordinates

    /// <summary>Where a place's authored position lands on the map this seed (metres).</summary>
    public NVec Anchor(PlaceDefinition def)
    {
        var at = def.At is { Length: 2 } ? new NVec(def.At[0], def.At[1]) : new NVec(0.5f);
        return GraphPlanner.Turn(at, Turning.turns, Turning.mirrored) * MapSize;
    }

    /// <summary>A map position (metres) back to the authored plan's fractions, rounded to a thousandth.</summary>
    public float[] Unanchor(NVec map)
    {
        var at = GraphPlanner.Unturn(map / MapSize, Turning.turns, Turning.mirrored);
        return new[] { Round(Math.Clamp(at.X, 0f, 1f), 0.001f), Round(Math.Clamp(at.Y, 0f, 1f), 0.001f) };
    }

    /// <summary>A map position in a place's frame: x along its facing, z to its side.</summary>
    public static NVec Local(PlannedPlace frame, NVec map)
    {
        var d = map - frame.Origin;
        return new NVec(NVec.Dot(d, frame.Forward), NVec.Dot(d, frame.Side));
    }

    /// <summary>The frame an authored place would get, for one the seed hasn't laid out yet.</summary>
    PlannedPlace PreviewFrame(PlaceDefinition def)
    {
        var at = Anchor(def);
        return new PlannedPlace
        {
            Id = def.Id, Role = def.Role, Radius = def.Radius, Height = def.Height, Centre = at, Origin = at,
            Forward = GraphPlanner.Rotate(NVec.UnitX, Turning.turns, Turning.mirrored), Side = GraphPlanner.Rotate(NVec.UnitY, Turning.turns, Turning.mirrored),
        };
    }

    public static float Round(float v, float step) => MathF.Round(v / step) * step;

    /// <summary>Whether a rule failure names this place (as 'id' or in a path's name).</summary>
    public bool HasIssue(string id) => Result != null && Result.Issues.Any(i => Names(i, id));

    static bool Names(string issue, string id) =>
        issue.Contains($"'{id}'") || Regex.IsMatch(issue, $@"(^|[\s(]){Regex.Escape(id)}-|-{Regex.Escape(id)}($|[\s,)])");

    // ---- laying out

    /// <summary>The level and layout as the map and the 3D view lay them out: copies at a seed, fixed and without jitter in the authored view.</summary>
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

    public GenerationResult Generate(LevelDefinition level, LayoutDefinition layout) => LevelGenerator.Generate(level, layout, Palette, _sets);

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
        Background(() =>
        {
            var clock = Stopwatch.StartNew();
            GenerationResult result;
            try { result = Generate(level, layout); }
            catch (Exception e) { return () => { if (ticket == _ticket) Failed(e); }; }
            var image = StageImages.Plan(result.World, palette, ImageScale, overlay: false);
            long ms = clock.ElapsedMilliseconds;
            return () => { if (ticket == _ticket) Generated(result, image, ms, version); };
        });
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
        // the inspector shows what the seed made (where a place landed, what a pocket holds); leave it be while typing in it
        var focus = GetViewport().GuiGetFocusOwner();
        if (focus == null || !_inspector.IsAncestorOf(focus) || s != Selected) _inspector.Inspect(Selected);
        var plan = result.World.Plan;
        _status.Text = $"seed {Seed}" + (plan == null ? "" : $" · {plan.Turns} quarter turns{(plan.Mirrored ? ", mirrored" : "")} · attempt {plan.Attempt + 1}")
                       + $" · {ms} ms · {(result.Issues.Count == 0 ? "no issues" : $"{result.Issues.Count} issues")}" + (_3d && _3dStale ? " · 3D out of date" : "");
        ShowIssues();
        _map.QueueRedraw();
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
        foreach (var issue in Result.Issues) _issues.SetItemCustomFgColor(_issues.AddItem(issue), new Color(1f, 0.55f, 0.45f));
        foreach (var note in Plan?.Notes ?? new List<string>()) _issues.SetItemCustomFgColor(_issues.AddItem(note), new Color(0.7f, 0.72f, 0.75f));
        if (Result.Issues.Count == 0) _issues.SetItemCustomFgColor(_issues.AddItem($"seed {Seed}: no issues"), new Color(0.55f, 0.9f, 0.55f));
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

    // ---- 3D

    void Show3D(bool on)
    {
        _3d = on;
        _map.Visible = !on;
        if (on) _sheet.Close();
        // the demo's keys and orbit camera only in 3D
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
        // the demo's own reroll (R) picks a new seed: follow it
        if (_terrain.Level == null || _terrain.Level.Seed == Seed) return;
        Seed = _terrain.Level.Seed;
        _seedBox.SetValueNoSignal(Seed);
        Regenerate();
    }

    // ---- UI

    void BuildUi()
    {
        var layer = new CanvasLayer { Layer = 5 };
        AddChild(layer);
        var root = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        root.AddThemeConstantOverride("separation", 0);
        layer.AddChild(root);

        var toolbar = new HBoxContainer();
        toolbar.AddThemeConstantOverride("separation", 6);
        root.AddChild(Panel(toolbar, new Vector2(0, 0)));
        _levels = new OptionButton { TooltipText = "Level to edit (its layout is what gets edited)" };
        _levels.ItemSelected += OnLevelPicked;
        toolbar.AddChild(_levels);
        _saveButton = ToolButton(toolbar, "Save", Save, "Write the layout back to its JSON (Ctrl+S)");
        ToolButton(toolbar, "Save as…", AskSaveAs, "Save the layout and a copy of the level under a new id");
        toolbar.AddChild(new VSeparator());
        ToolButton(toolbar, "Undo", Undo, "Ctrl+Z");
        ToolButton(toolbar, "Redo", Redo, "Ctrl+Shift+Z / Ctrl+Y");
        toolbar.AddChild(new VSeparator());
        toolbar.AddChild(new Label { Text = "Seed" });
        _seedBox = new SpinBox { MinValue = 1, MaxValue = uint.MaxValue, Step = 1, Rounded = true, CustomMinimumSize = new Vector2(110, 0), TooltipText = "[ and ] step the seed" };
        _seedBox.ValueChanged += v => SetSeed((uint)v);
        toolbar.AddChild(_seedBox);
        ToolButton(toolbar, "◀", () => SetSeed(Math.Max(1, Seed - 1)), "Previous seed ([)");
        ToolButton(toolbar, "▶", () => SetSeed(Seed + 1), "Next seed (])");
        ToolButton(toolbar, "Random", () => SetSeed(GD.Randi() % 100000 + 1), "A random seed");
        ToolButton(toolbar, "Seeds…", () => _sheet.Open(Seed), "Twelve seeds side by side");
        _authoredBox = new CheckBox { Text = "Authored", TooltipText = "Lay the plan out as authored: not turned or mirrored, no jitter" };
        _authoredBox.Toggled += SetAuthored;
        toolbar.AddChild(_authoredBox);
        toolbar.AddChild(new VSeparator());
        _mapButton = ToolButton(toolbar, "Map", () => Show3D(false), "Tab switches map and 3D");
        _3dButton = ToolButton(toolbar, "3D", () => Show3D(true), "Tab switches map and 3D; in 3D: RMB orbit, MMB pan, wheel zoom, R reroll, P palette, L lighting, G grid");
        _mapButton.ToggleMode = _3dButton.ToggleMode = true;
        _update3D = ToolButton(toolbar, "Update 3D", Build3D, "Lay the edited layout out in 3D again");
        toolbar.AddChild(new VSeparator());
        _status = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true };
        toolbar.AddChild(_status);

        var body = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        body.AddThemeConstantOverride("separation", 0);
        root.AddChild(body);
        var centre = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        body.AddChild(centre);
        _map = new MapView { Editor = this };
        _map.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        centre.AddChild(_map);
        _sheet = new SeedSheet { Editor = this, Visible = false };
        _sheet.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        centre.AddChild(_sheet);

        _inspector = new Inspector { Editor = this, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _inspector.AddThemeConstantOverride("separation", 4);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var margin = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        margin.AddThemeConstantOverride("margin_right", 10);
        margin.AddChild(_inspector);
        scroll.AddChild(margin);
        body.AddChild(Panel(scroll, new Vector2(430, 0)));

        _issues = new ItemList { CustomMinimumSize = new Vector2(0, 104), TooltipText = "Issues (red) and notes for this seed; click one to select what it names" };
        _issues.ItemSelected += OnIssueClicked;
        root.AddChild(Panel(_issues, Vector2.Zero));

        _sceneDialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Resources, Title = "Choose a model or scene",
            CurrentDir = "res://assets", Filters = new[] { "*.glb, *.gltf, *.tscn ; Models and scenes" },
        };
        _sceneDialog.FileSelected += path => _sceneChosen?.Invoke(path);
        AddChild(_sceneDialog);
    }

    static PanelContainer Panel(Control content, Vector2 minSize)
    {
        var panel = new PanelContainer { CustomMinimumSize = minSize };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.11f, 0.12f, 0.14f, 0.97f), ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 6, ContentMarginBottom = 6,
        });
        panel.AddChild(content);
        return panel;
    }

    static Button ToolButton(Container bar, string text, Action pressed, string tip)
    {
        var b = new Button { Text = text, TooltipText = tip };
        b.Pressed += pressed;
        bar.AddChild(b);
        return b;
    }

    void FillLevels()
    {
        _levels.Clear();
        _levelPaths.Clear();
        foreach (var file in DirAccess.GetFilesAt($"{DataRoot}/levels").Where(f => f.EndsWith(".json")).Order())
        {
            _levelPaths.Add($"{DataRoot}/levels/{file}");
            _levels.AddItem(file[..^5]);
        }
        _levels.Select(_levelPaths.IndexOf(_levelPath));
    }

    void OnLevelPicked(long index)
    {
        string path = _levelPaths[(int)index];
        if (path == _levelPath) return;
        if (!Dirty) { Load(path); return; }
        _levels.Select(_levelPaths.IndexOf(_levelPath));
        var ask = new ConfirmationDialog { Title = "Unsaved changes", DialogText = $"Drop the unsaved changes to '{Layout.Id}' and open '{System.IO.Path.GetFileNameWithoutExtension(path)}'?" };
        ask.Confirmed += () => Load(path);
        AddChild(ask);
        ask.PopupCentered();
    }

    void AskSaveAs()
    {
        var ask = new ConfirmationDialog { Title = "Save as", DialogText = "New id for the layout and its level (lower-case, digits, _):" };
        var edit = new LineEdit { Text = Layout.Id + "_copy", CustomMinimumSize = new Vector2(320, 0) };
        ask.AddChild(edit);
        ask.RegisterTextEnter(edit);
        ask.Confirmed += () => SaveAs(edit.Text);
        AddChild(ask);
        ask.PopupCentered();
        edit.GrabFocus();
    }

    void UpdateTitle()
    {
        if (Level == null) return;
        _saveButton.Text = Dirty ? "Save *" : "Save";
        GetWindow().Title = $"Layout editor · {Level.Id}{(Dirty ? " *" : "")}";
    }
}
