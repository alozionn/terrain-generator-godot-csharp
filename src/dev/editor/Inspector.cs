using Godot;

namespace Terrain;

/// <summary>
/// The layout editor's property panel for whatever is selected: the graph (orientation, walls, pockets and their
/// contents), a place (role, position, size, floor, shore, facing, biome, board, set pieces), a path (ends, corridor,
/// road, wander, loop), a laid-out pocket or a content, or a set piece. Every field edits the layout through
/// <see cref="LayoutEditor.Edit"/>, so it is undoable and laid out again at once.
/// </summary>
public partial class Inspector : VBoxContainer
{
    static readonly Color Accent = new(1f, 0.85f, 0.4f);
    static readonly Color Dim = new(0.68f, 0.7f, 0.74f);

    public LayoutEditor Editor { get; set; }
    Selection _pending;

    /// <summary>
    /// Shows a selection, rebuilt at the end of the frame (a field may be what asked, from inside its own signal).
    /// </summary>
    public void Inspect(Selection s)
    {
        bool queued = _pending != null;
        _pending = s;
        if (!queued) Callable.From(Rebuild).CallDeferred();
    }

    void Rebuild()
    {
        var s = _pending;
        _pending = null;
        if (s == null) return;
        foreach (var child in GetChildren())
        {
            RemoveChild(child);
            child.QueueFree();
        }
        if (Editor.Layout == null) return;
        var g = Editor.Graph;
        switch (s.Kind)
        {
            case Pick.Place when g?.Place(s.Id) is { } place: Place(place); break;
            case Pick.Path when g != null && s.Index >= 0
                && s.Index < g.Paths.Count: Path(g.Paths[s.Index], s.Index); break;
            case Pick.Pocket: Pocket(s.Id); break;
            case Pick.Content when g?.Pockets.Contents.Find(c => c.Id == s.Id) is { } content: Content(content); break;
            case Pick.Piece: Piece(s); break;
            default: Graph(); break;
        }
    }

    // WHY: ---- sections

    void Graph()
    {
        var level = Editor.Level;
        var g = Editor.Graph;
        Heading($"Layout · {Editor.Layout.Id}");
        Info($"Level '{level.Id}': {level.Size:F0} m, palette {level.Palette}, " +
             $"foliage {string.Join(", ", level.Foliage)}.");
        if (g == null)
        {
            Info("No layout graph: the ground comes from the falloff, stamps, detail and erosion alone.");
            Action("Add a layout graph", Editor.AddGraph);
            return;
        }
        Text("Note", g.Note, v => g.Note = v, "graph.note");
        Enum("Orientation", g.Orient, v => g.Orient = v);
        Info("Per seed: fixed keeps the plan as drawn, flip may mirror it, any also turns it a quarter at a time.");
        Float("Max grade", g.MaxGrade, v => g.MaxGrade = v, 0.01f, 0.5f, 0.01f, "graph.grade");
        Int("Attempts", g.Attempts, v => g.Attempts = v, 1, 200, "graph.attempts");

        Sub("Walls (the ground off the plan)");
        var w = g.Walls;
        Float("Height m", w.Height, v => w.Height = v, 0f, 30f, 0.5f, "walls.height");
        Float("Width m", w.Width, v => w.Width = v, 1f, 60f, 0.5f, "walls.width");
        Float("Ragged m", w.Ragged, v => w.Ragged = v, 0f, 20f, 0.5f, "walls.ragged");
        Float("Height noise", w.Noise, v => w.Noise = v, 0f, 1f, 0.05f, "walls.noise");
        Float("Floor detail", w.FloorDetail, v => w.FloorDetail = v, 0f, 1f, 0.05f, "walls.floor");
        Float("Open-ground decor", w.OpenDecor, v => w.OpenDecor = v, 0f, 1f, 0.05f, "walls.decor");

        Sub("Pockets (side areas off the main route)");
        var pk = g.Pockets;
        IntPair("Count min, max", pk.Count, v => pk.Count = v, 0, 12, "pockets.count");
        Pair("Reach m", pk.Reach, v => pk.Reach = v, 4f, 80f, 0.5f, "pockets.reach");
        Pair("Radius m", pk.Radius, v => pk.Radius = v, 2f, 30f, 0.5f, "pockets.radius");
        Pair("Rise m", pk.Rise, v => pk.Rise = v, -10f, 10f, 0.1f, "pockets.rise");
        Float("Spur width m", pk.Width, v => pk.Width = v, 1f, 30f, 0.5f, "pockets.width");
        Float("Spur road m", pk.Road, v => pk.Road = v, 0f, 10f, 0.5f, "pockets.road");
        Float("Spur wander", pk.Wander, v => pk.Wander = v, 0f, 0.6f, 0.01f, "pockets.wander");
        Sub("Pocket contents (picked by weight)");
        foreach (var c in pk.Contents)
        {
            string what = string.Join(", ",
                new[] { string.IsNullOrEmpty(c.Biome) ? null : c.Biome,
                c.Placements.Count > 0 ? $"{c.Placements.Count} pieces" : null }.Where(x => x != null));
            Action($"{c.Id} · weight {c.Weight:0.#}{(what.Length > 0 ? " · " + what : "")}",
                () => Editor.Select(new Selection(Pick.Content, c.Id)));
        }
        Action("+ Add a content", Editor.AddContent);

        Sub("Places");
        foreach (var p in g.Places) Action($"{p.Id} · {RoleName(p.Role)}",
            () => Editor.Select(new Selection(Pick.Place, p.Id)));
        Sub("Paths");
        for (int i = 0; i < g.Paths.Count; i++)
        {
            int index = i;
            var p = g.Paths[i];
            Action($"{p.From} → {p.To}{(p.Loop > 0 ? " · loop" : "")}{(p.Road > 0 ? "" : " · no road")}",
                () => Editor.Select(new Selection(Pick.Path, Index: index)));
        }
        Gap();
        Info("Right-click the map to add places; Ctrl+click a place to connect the selected one to it; " +
             "drag places, rims and set pieces.");
    }

    void Place(PlaceDefinition p)
    {
        Heading($"{RoleName(p.Role)} · {p.Id}");
        var planned = Editor.Plan?.Place(p.Id);
        var world = Editor.Result?.World;
        Info(planned == null ? "Not laid out yet."
            : $"This seed: at ({planned.Centre.X:F0}, {planned.Centre.Y:F0}) m, " +
              $"ground {world.HeightAt(planned.Centre.X, planned.Centre.Y):F2} m" +
              (string.IsNullOrEmpty(planned.Biome) ? "" : $", biome {planned.Biome}") + ".");
        Text("Id", p.Id, v => Editor.RenamePlace(p.Id, v), null, apply: false);
        Enum("Role", p.Role, v => p.Role = v, PlaceRole.Pocket);
        Text("Note", p.Note, v => p.Note = v, $"{p.Id}.note");
        Pair("At (plan x, z)", p.At, v => p.At = v, 0f, 1f, 0.005f, $"{p.Id}.at");
        Float("Jitter", p.Jitter, v => p.Jitter = v, 0f, 0.3f, 0.005f, $"{p.Id}.jitter");
        Float("Radius m", p.Radius, v => p.Radius = v, 1f, 80f, 0.5f, $"{p.Id}.radius");
        Float("Floor height m", p.Height, v => p.Height = v, -2f, 30f, 0.1f, $"{p.Id}.height");
        Bool("On the shore", p.Shore, v => p.Shore = v);
        Enum("Pieces face", p.Facing, v => p.Facing = v);
        Choice("Biome", new[] { "" }.Concat(Editor.Biomes).ToArray(), p.Biome, v => p.Biome = v);
        Bool("Board (playable)", p.Board != null, on => p.Board = on ? LayoutEditor.NewBoard(p) : null, rebuild: true);
        if (p.Board is { } b)
        {
            IntPair("Board cells", b.Cells, v => b.Cells = v, 1, 80, $"{p.Id}.board.cells");
            Pair("Height window m", b.Height, v => b.Height = v, -2f, 30f, 0.1f, $"{p.Id}.board.height");
            Float("Corner cells", b.Corner, v => b.Corner = v, 0f, 20f, 0.5f, $"{p.Id}.board.corner");
            Float("Ragged cells", b.Ragged, v => b.Ragged = v, 0f, 10f, 0.5f, $"{p.Id}.board.ragged");
            Float("Blend m", b.Blend, v => b.Blend = v, 0f, 30f, 0.5f, $"{p.Id}.board.blend");
        }
        Pieces(Pick.Place, p.Id, p.Placements);
        Gap();
        Action("Connect to… (then click a place)", () => Editor.Map.StartConnect(p.Id));
        Action("Duplicate", () => Editor.DuplicatePlace(p.Id));
        Action("Delete place", Editor.DeleteSelection);
    }

    void Path(PathDefinition p, int index)
    {
        Heading($"Path · {p.From} → {p.To}");
        var ids = Editor.Graph.Places.Select(x => x.Id).ToArray();
        Choice("From", ids, p.From, v => p.From = v, rebuild: true);
        Choice("To", ids, p.To, v => p.To = v, rebuild: true);
        Text("Note", p.Note, v => p.Note = v, $"path{index}.note");
        Float("Corridor width m", p.Width, v => p.Width = v, 1f, 60f, 0.5f, $"path{index}.width");
        Float("Road width m", p.Road, v => p.Road = v, 0f, 12f, 0.5f, $"path{index}.road");
        Info("0 for no road (a track). Roads must join the entrance's roads; " +
             "one that doesn't is reported and left out.");
        Float("Wander", p.Wander, v => p.Wander = v, 0f, 0.8f, 0.01f, $"path{index}.wander");
        Float("Loop", p.Loop, v => p.Loop = v, 0f, 0.8f, 0.01f, $"path{index}.loop");
        Info("Above 0: two routes, bowing out either side by this share of the length, with a wall between.");
        Gap();
        Action("Delete path", Editor.DeleteSelection);
    }

    void Pocket(string id)
    {
        var planned = Editor.Plan?.Place(id);
        Heading($"Pocket · {id}");
        if (planned == null) return;
        string holds = string.IsNullOrEmpty(planned.Content) ? "nothing" : planned.Content;
        Info($"Laid out this seed at ({planned.Centre.X:F0}, {planned.Centre.Y:F0}) m with '{holds}'. " +
             "Pockets come and go with the seed; what you edit here is the content, for every pocket that picks it.");
        if (Editor.Graph.Pockets.Contents.Find(c => c.Id == planned.Content) is { } content) ContentFields(content,
            Pick.Pocket, id);
    }

    void Content(PocketContentDefinition c)
    {
        Heading($"Pocket content · {c.Id}");
        Info(Editor.PiecesOf(Pick.Content, c.Id).frame == null
            ? "No pocket picked this content this seed, so its pieces aren't on the map; flip seeds to find one."
            : "Shown in the first pocket that picked it this seed.");
        ContentFields(c, Pick.Content, c.Id);
    }

    void ContentFields(PocketContentDefinition c, Pick owner, string ownerId)
    {
        Text("Content id", c.Id, v => c.Id = v.Trim(), null, rebuild: true);
        Text("Note", c.Note, v => c.Note = v, $"{c.Id}.note");
        Float("Weight", c.Weight, v => c.Weight = v, 0f, 50f, 0.5f, $"{c.Id}.weight");
        Choice("Biome", new[] { "" }.Concat(Editor.Biomes).ToArray(), c.Biome, v => c.Biome = v);
        Pieces(owner, ownerId, c.Placements);
        Gap();
        Action("Delete content", () => { Editor.Select(new Selection(Pick.Content, c.Id)); Editor.DeleteSelection(); });
    }

    void Pieces(Pick owner, string ownerId, List<PlacementDefinition> pieces)
    {
        Sub("Set pieces");
        Info(owner == Pick.Place
            ? "Metres from the place's centre (a shore place's coast point) in its frame: x along its facing, " +
              "z to the side. On a board they take cells; elsewhere they are decor."
            : "Metres from the pocket's centre: x away from the route, z to the side.");
        for (int i = 0; i < pieces.Count; i++)
        {
            int index = i;
            Action($"{pieces[i].Id} · {System.IO.Path.GetFileName(pieces[i].Scene)}",
                () => Editor.Select(new Selection(Pick.Piece, ownerId, index, owner)));
        }
        Action("+ Add a set piece…", () => Editor.PickScene(scene => Editor.AddPiece(owner, ownerId, scene, null)));
    }

    void Piece(Selection s)
    {
        var (pieces, _) = Editor.PiecesOf(s.Owner, s.Id);
        if (pieces == null || s.Index < 0 || s.Index >= pieces.Count) return;
        var p = pieces[s.Index];
        string key = $"{s.Id}/{s.Index}";
        Heading($"Set piece · {p.Id}");
        Info($"In {RoleName(s.Owner)} '{s.Id}'. Drag it on the map; Q/E turn it 15° (Shift: 5°).");
        Text("Id", p.Id, v => p.Id = v.Trim(), null, rebuild: true);
        var scene = Text("Scene", p.Scene, v => p.Scene = v.Trim(), null);
        var browse = new Button { Text = "…", TooltipText = "Choose a model or scene" };
        browse.Pressed += () => Editor.PickScene(path => Editor.Edit(null, () => p.Scene = path, true));
        scene.GetParent().AddChild(browse);
        Pair("Offset m (x, z)", p.Offset is { Length: 2 } ? p.Offset : [0f, 0f], v => p.Offset = v, -200f, 200f, 0.25f,
            key + ".offset");
        Float("Rotation °", p.Rotation, v => p.Rotation = v, -360f, 360f, 5f, key + ".rotation");
        IntPair("Cells", p.Cells, v => p.Cells = v, 1, 40, key + ".cells");
        Bool("Fixed height", p.Elevation.HasValue, on => p.Elevation = on ? 0f : null, rebuild: true);
        if (p.Elevation.HasValue) Float("Height m (0 = sea)", p.Elevation.Value, v => p.Elevation = v, -20f, 40f,
            0.05f, key + ".elevation");
        Bool("Fit to its cells", p.Fit, v => p.Fit = v);
        Bool("Decor (no cells)", p.Decor, v => p.Decor = v);
        if (p.Water.Count > 0) Info($"{p.Water.Count} waterline footprints (edit those in the JSON).");
        Gap();
        Action($"Back to '{s.Id}'", () => Editor.Select(new Selection(s.Owner, s.Id)));
        Action("Delete set piece", Editor.DeleteSelection);
    }
}
