using Godot;
using NVec = System.Numerics.Vector2;

namespace Terrain;

/// <summary>
/// The layout editor's map: the ground as the current seed laid it out, with the plan drawn over it. Places are
/// circles in their role's colour (a diamond marks the authored spot, a dashed ring the jitter), paths are corridors
/// with their route (main route white), pockets are cyan, and the selected place's or pocket's set pieces are their
/// footprints. LMB selects and drags (a place moves its authored spot, the handle on its rim sets the radius, a set
/// piece moves in its place's frame), Ctrl+LMB connects the selected place to another, RMB opens a menu, wheel zooms,
/// MMB pans, Del deletes, Q/E turn a set piece, F fits the map.
/// </summary>
public partial class MapView : Control
{
    static readonly Color Selected = new(1f, 0.85f, 0.25f);
    static readonly Color PocketColor = new(0.3f, 0.9f, 1f);
    static readonly Color IssueColor = new(1f, 0.3f, 0.25f);

    public LayoutEditor Editor { get; set; }
    /// <summary>Fit the map to the view when the next ground image arrives.</summary>
    public bool FitPending { get; set; } = true;

    enum Drag { None, Pan, Place, Piece, Rim }
    Drag _drag;
    float _zoom = 4f;
    Vector2 _pan;
    bool _moved;
    // WHY: the place being dragged (or just dropped, until the layout with it arrives): drawn moved by the shift
    string _shiftId;
    NVec _shift, _anchorAtPress, _grab;
    int _shiftVersion;
    string _connectFrom;
    NVec _mouse;
    PopupMenu _menu;
    NVec _menuAt;
    Selection _menuTarget;

    public override void _Ready()
    {
        FocusMode = FocusModeEnum.All;
        MouseFilter = MouseFilterEnum.Stop;
        ClipContents = true;
        _menu = new PopupMenu();
        AddChild(_menu);
        _menu.IdPressed += id => OnMenu((int)id);
    }

    Vector2 S(NVec m) => _pan + new Vector2(m.X, m.Y) * _zoom;
    NVec M(Vector2 s) { var m = (s - _pan) / _zoom; return new NVec(m.X, m.Y); }

    public void Fit()
    {
        float size = Editor.MapSize;
        if (Size.X < 10 || Size.Y < 10) return;
        _zoom = MathF.Min(Size.X, Size.Y) * 0.96f / size;
        _pan = (Size - new Vector2(size, size) * _zoom) * 0.5f;
        FitPending = false;
        QueueRedraw();
    }

    public void StartConnect(string from)
    {
        _connectFrom = from;
        QueueRedraw();
    }

    // WHY: ---- picking

    /// <summary>
    /// What is under a map position: the selected owner's set pieces first, then the selected place's rim handle,
    /// places, pockets, paths.
    /// </summary>
    (Selection hit, bool rim) Hit(NVec m)
    {
        var graph = Editor.Graph;
        var plan = Editor.Plan;
        if (graph == null) return (null, false);
        var sel = Editor.Selected;
        var (owner, ownerId) = PiecesOwner(sel);
        var (pieces, frame) = Editor.PiecesOf(owner, ownerId);
        if (pieces != null && frame != null)
            for (int i = pieces.Count - 1; i >= 0; i--)
            {
                var (at, x, z, hx, hz) = Shape(frame, NVec.Zero, pieces[i]);
                var d = m - at;
                if (MathF.Abs(NVec.Dot(d, x)) <= MathF.Max(hx, 1f) && MathF.Abs(NVec.Dot(d, z)) <= MathF.Max(hz, 1f))
                    return (new Selection(Pick.Piece, ownerId, i, owner), false);
            }
        if (sel.Kind == Pick.Place && graph.Place(sel.Id) is { } selected)
        {
            var centre = plan?.Place(selected.Id)?.Centre ?? Editor.Anchor(selected);
            if ((S(Rim(centre, selected.Radius)) - S(m)).Length() < 9f) return (sel, true);
        }
        Selection best = null;
        float bestScore = 1f;
        foreach (var def in graph.Places)
        {
            var centre = plan?.Place(def.Id)?.Centre ?? Editor.Anchor(def);
            float score = NVec.Distance(m, centre) / MathF.Max(1f, def.Radius);
            if (score <= bestScore) { best = new Selection(Pick.Place, def.Id); bestScore = score; }
        }
        if (plan != null)
            foreach (var p in plan.Places.Where(p => p.Role == PlaceRole.Pocket))
            {
                float score = NVec.Distance(m, p.Centre) / MathF.Max(1f, p.Radius);
                if (score <= bestScore) { best = new Selection(Pick.Pocket, p.Id); bestScore = score; }
            }
        if (best != null || plan == null) return (best, false);
        float slack = 6f / _zoom;
        foreach (var path in plan.Paths)
        {
            if (GraphPlanner.DistanceToPolyline(m, path.Points) > MathF.Max(path.Width * 0.5f, slack)) continue;
            if (path.Spur) return (new Selection(Pick.Pocket, path.To), false);
            int index = graph.Paths.FindIndex(p => p.From == path.From && p.To == path.To);
            if (index >= 0) return (new Selection(Pick.Path, Index: index), false);
        }
        return (null, false);
    }

    // WHY: ---- input

    public override void _GuiInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown,
                Pressed: true } wheel:
                ZoomAt(wheel.Position, wheel.ButtonIndex == MouseButton.WheelUp ? 1.15f : 1f / 1.15f);
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Middle } mb:
                _drag = mb.Pressed ? Drag.Pan : Drag.None;
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } mb:
                OpenMenu(mb.Position);
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } mb:
                if (mb.Pressed) Press(mb.Position, mb.CtrlPressed);
                else Release();
                AcceptEvent();
                break;
            case InputEventMouseMotion mm:
                Motion(mm);
                break;
            case InputEventKey { Pressed: true } k:
                OnKey(k);
                break;
        }
    }

    void ZoomAt(Vector2 screen, float factor)
    {
        var before = M(screen);
        _zoom = Math.Clamp(_zoom * factor, 0.5f, 60f);
        _pan = screen - new Vector2(before.X, before.Y) * _zoom;
        QueueRedraw();
    }

    void Press(Vector2 screen, bool ctrl)
    {
        GrabFocus();
        var m = M(screen);
        var (hit, rim) = Hit(m);
        var sel = Editor.Selected;
        if (_connectFrom != null || (ctrl && sel.Kind == Pick.Place))
        {
            string from = _connectFrom ?? sel.Id;
            _connectFrom = null;
            if (hit?.Kind == Pick.Place && hit.Id != from) Editor.AddPath(from, hit.Id);
            QueueRedraw();
            return;
        }
        _moved = false;
        if (hit == null)
        {
            Editor.Select(Selection.Graph);
            return;
        }
        if (rim)
        {
            _drag = Drag.Rim;
            return;
        }
        Editor.Select(hit);
        if (hit.Kind == Pick.Piece)
        {
            var (pieces, frame) = Editor.PiecesOf(hit.Owner, hit.Id);
            var piece = pieces[hit.Index];
            var off = piece.Offset is { Length: 2 } ? new NVec(piece.Offset[0], piece.Offset[1]) : NVec.Zero;
            _grab = LayoutEditor.Local(frame, m) - off;
            _drag = Drag.Piece;
        }
        else if (hit.Kind == Pick.Place)
        {
            _anchorAtPress = Editor.Anchor(Editor.Graph.Place(hit.Id));
            _grab = m - _anchorAtPress;
            _shiftId = hit.Id;
            _shift = NVec.Zero;
            _drag = Drag.Place;
        }
    }

    void Release()
    {
        var drag = _drag;
        _drag = Drag.None;
        if (drag is Drag.Place or Drag.Piece or Drag.Rim && _moved)
        {
            Editor.Commit(null);
            _shiftVersion = Editor.Version;
        }
        else if (drag == Drag.Place) _shiftId = null;
        QueueRedraw();
    }

    void Motion(InputEventMouseMotion mm)
    {
        _mouse = M(mm.Position);
        var sel = Editor.Selected;
        switch (_drag)
        {
            case Drag.Pan:
                _pan += mm.Relative;
                break;
            case Drag.Place when Editor.Graph?.Place(_shiftId) is { } def:
                def.At = Editor.Unanchor(_mouse - _grab);
                _shift = Editor.Anchor(def) - _anchorAtPress;
                _moved = true;
                break;
            case Drag.Piece when Editor.PiecesOf(sel.Owner, sel.Id) is ({ } pieces, { } frame)
                && sel.Index < pieces.Count:
                var local = LayoutEditor.Local(frame, _mouse) - _grab;
                pieces[sel.Index].Offset = [LayoutEditor.Round(local.X, 0.25f), LayoutEditor.Round(local.Y, 0.25f)];
                _moved = true;
                break;
            case Drag.Rim when Editor.Graph?.Place(sel.Id) is { } def:
                var centre = Editor.Plan?.Place(def.Id)?.Centre ?? Editor.Anchor(def);
                def.Radius = Math.Clamp(LayoutEditor.Round(NVec.Distance(_mouse, centre), 0.5f), 2f, 80f);
                _moved = true;
                break;
        }
        QueueRedraw();
    }

    void OnKey(InputEventKey k)
    {
        switch (k.Keycode)
        {
            case Key.Delete or Key.Backspace:
                Editor.DeleteSelection();
                AcceptEvent();
                break;
            case Key.Q or Key.E when Editor.Selected.Kind == Pick.Piece:
                float step = k.ShiftPressed ? 5f : 15f;
                Editor.RotatePiece(k.Keycode == Key.Q ? -step : step);
                AcceptEvent();
                break;
            case Key.F:
                Fit();
                AcceptEvent();
                break;
            case Key.Escape:
                _connectFrom = null;
                Editor.Select(Selection.Graph);
                AcceptEvent();
                break;
        }
    }

    // WHY: ---- context menu

    static readonly PlaceRole[] AddRoles =
        [PlaceRole.Clearing, PlaceRole.Landmark, PlaceRole.Board, PlaceRole.Entrance, PlaceRole.Exit];

    void OpenMenu(Vector2 screen)
    {
        GrabFocus();
        _menuAt = M(screen);
        var (hit, _) = Hit(_menuAt);
        _menuTarget = hit;
        _menu.Clear();
        if (Editor.Graph == null) _menu.AddItem("Add a layout graph", 50);
        else if (hit?.Kind == Pick.Place)
        {
            Editor.Select(hit);
            _menu.AddItem($"Connect '{hit.Id}' to…", 10);
            _menu.AddItem("Add a set piece here…", 11);
            _menu.AddItem("Duplicate", 13);
            _menu.AddSeparator();
            _menu.AddItem($"Delete '{hit.Id}'", 12);
        }
        else if (hit?.Kind == Pick.Path)
        {
            Editor.Select(hit);
            var path = Editor.Graph.Paths[hit.Index];
            _menu.AddItem(path.Loop > 0 ? "Make it one route" : "Split it into a loop", 21);
            _menu.AddItem(path.Road > 0 ? "Take the road out" : "Give it a road", 22);
            _menu.AddSeparator();
            _menu.AddItem("Delete path", 20);
        }
        else if (hit?.Kind == Pick.Pocket)
        {
            Editor.Select(hit);
            _menu.AddItem("Add a set piece to this content here…", 31);
        }
        else if (hit?.Kind == Pick.Piece)
        {
            Editor.Select(hit);
            _menu.AddItem("Turn 90°", 40);
            _menu.AddItem("Delete set piece", 41);
        }
        else
            for (int k = 0; k < AddRoles.Length; k++)
                _menu.AddItem($"Add {AddRoles[k].ToString().ToLowerInvariant()} here", 1 + k);
        _menu.ResetSize();
        _menu.Position = (Vector2I)GetGlobalMousePosition();
        _menu.Popup();
    }

    void OnMenu(int id)
    {
        var target = _menuTarget;
        var at = _menuAt;
        switch (id)
        {
            case >= 1 and <= 5: Editor.AddPlace(AddRoles[id - 1], at); break;
            case 10: StartConnect(target.Id); break;
            case 11: Editor.PickScene(scene => Editor.AddPiece(Pick.Place, target.Id, scene, at)); break;
            case 12: Editor.DeleteSelection(); break;
            case 13: Editor.DuplicatePlace(target.Id); break;
            case 20: Editor.DeleteSelection(); break;
            case 21: Editor.Edit(null,
                () => { var p = Editor.Graph.Paths[target.Index]; p.Loop = p.Loop > 0 ? 0 : 0.25f; }, true); break;
            case 22: Editor.Edit(null,
                () => { var p = Editor.Graph.Paths[target.Index]; p.Road = p.Road > 0 ? 0 : 2.5f; }, true); break;
            case 31: Editor.PickScene(scene => Editor.AddPiece(Pick.Pocket, target.Id, scene, at)); break;
            case 40: Editor.RotatePiece(90f); break;
            case 41: Editor.DeleteSelection(); break;
            case 50: Editor.AddGraph(); break;
        }
    }
}
