using System.Globalization;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Godot;

namespace Terrain;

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
/// godot --path . res://src/dev/layout_editor.tscn -- --level res://data/levels/coast_road.json [--seed 5] [--select
/// camp] [--sheet] [--3d]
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
    /// <summary>
    /// Counts changes to the layout; <see cref="ResultVersion"/> is the count the shown result was made from.
    /// </summary>
    public int Version { get; private set; }
    public int ResultVersion { get; private set; } = -1;
    public float MapSize => Result?.World.Size ?? Level?.Size ?? 200f;
    public float CellSize => Result?.World.CellSize ?? Level?.CellSize ?? 2f;
    /// <summary>The level's regional foliage sets, the biomes a place can ask for.</summary>
    public string[] Biomes => Result?.World.BiomeIds ?? [];
    public (int turns, bool mirrored) Turning => Plan is { } p ? (p.Turns, p.Mirrored) : (0, false);
    bool Dirty => _history.Count > 0 && _history[_historyAt] != _saved;

    string _levelPath;
    public List<FoliageSetDefinition> Sets { get; private set; } = [];
    // WHY: undo: the layout as JSON after each change; _historyAt is the one shown
    readonly List<string> _history = [];
    int _historyAt;
    string _lastKey, _saved;
    ulong _lastEditMs;
    int _ticket;
    double _regenAt = -1;
    // WHY: work finished on a background thread, run on the main thread
    readonly ConcurrentQueue<Action> _main = new();

    Node3D _demo;
    Terrain _terrain;
    bool _3d, _3dStale = true;

    public MapView Map { get; private set; }
    Inspector _inspector;
    SeedSheet _sheet;
    ItemList _issues;
    Label _status;
    SpinBox _seedBox;
    Button _saveButton, _mapButton, _3dButton, _update3D;
    CheckBox _authoredBox;
    OptionButton _levels;
    readonly List<string> _levelPaths = [];
    FileDialog _sceneDialog;
    Action<string> _sceneChosen;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        string Arg(string name,
            string fallback) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1]
            : fallback; }

        // WHY: the 3D view is the demo scene: same terrain node, ocean, camera and keys (it loads --level itself)
        _demo = GD.Load<PackedScene>("res://src/features/Demo/main.tscn").Instantiate<Node3D>();
        _terrain = _demo.GetNode<Terrain>("Terrain");
        _terrain.LevelPath = "";
        AddChild(_demo);
        _demo.GetNode<CanvasLayer>("Ui").Visible = false;
        _terrain.Generated += OnTerrainGenerated;

        BuildUi();
        Load(Arg("--level", "res://data/levels/coast_road.json"));
        if (args.Contains("--seed")) SetSeed(uint.Parse(Arg("--seed", "1"), CultureInfo.InvariantCulture));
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

    // WHY: ---- loading and saving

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
        Sets = level.Foliage.Select(id => Read<FoliageSetDefinition>($"{DataRoot}/foliage/sets/{id}.json")).Where(s =>
            s != null).ToList();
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
        Map.FitPending = true;
        FillLevels();
        Changed(true);
        Regenerate();
    }

    /// <summary>
    /// Writes the layout back to its file (fields at their defaults left out; JSON comments are not kept, notes are).
    /// </summary>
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
        if (FileAccess.FileExists(layoutPath)
            || FileAccess.FileExists(levelPath)) { _status.Text = $"'{id}' is taken"; return; }
        Layout.Id = id;
        var level = Copy(Level);
        level.Id = id;
        level.Layout = id;
        if (!WriteFile(layoutPath, LevelJson.SerializeCompact(Layout))
            || !WriteFile(levelPath, LevelJson.SerializeCompact(level))) return;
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
}
