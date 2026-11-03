using System;
using System.Linq;
using Godot;
using Terrain.Core.Generation;
using Terrain.Core.Level;
using Terrain.Core.World;
using NVec = System.Numerics.Vector2;

namespace Terrain.Dev;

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
    // the place being dragged (or just dropped, until the layout with it arrives): drawn moved by the shift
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

    // ---- drawing

    public override void _Draw()
    {
        if (FitPending && Editor.Ground != null) Fit();
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.07f, 0.08f, 0.1f));
        float size = Editor.MapSize;
        if (Editor.Ground != null) DrawTextureRect(Editor.Ground, new Rect2(S(NVec.Zero), new Vector2(size, size) * _zoom), false);
        var font = ThemeDB.FallbackFont;
        var graph = Editor.Graph;
        if (graph == null)
        {
            Text(font, new Vector2(20, 30), "This layout has no graph. Right-click or use the inspector to add one.", Colors.White, 16);
            return;
        }
        var plan = Editor.Plan;
        var sel = Editor.Selected;
        if (_shiftId != null && _drag != Drag.Place && Editor.ResultVersion >= _shiftVersion) _shiftId = null;

        // boards
        if (plan != null)
            foreach (var zone in plan.Zones)
            {
                float cell = Editor.CellSize;
                var a = S(new NVec(zone.Origin[0], zone.Origin[1]) * cell);
                var b = S(new NVec(zone.Origin[0] + zone.Cells[0], zone.Origin[1] + zone.Cells[1]) * cell);
                DrawRect(new Rect2(a, b - a), new Color(1f, 0.9f, 0.3f, 0.7f), false, 1.5f);
            }

        // corridors and routes
        if (plan != null)
            foreach (var path in plan.Paths)
            {
                var pts = path.Points.Select(S).ToArray();
                bool selected = (sel.Kind == Pick.Path && IsPath(path, sel.Index)) || (sel.Kind == Pick.Pocket && path.Spur && path.To == sel.Id);
                var c = selected ? Selected : path.Main ? Colors.White : path.Spur ? PocketColor : new Color(0.8f, 0.82f, 0.85f);
                DrawPolyline(pts, new Color(c, selected ? 0.28f : 0.14f), path.Width * _zoom);
                DrawPolyline(pts, c, path.Road > 0 ? 3f : 1.5f, true);
            }

        // places: the circle where this seed put it, the diamond where it was authored
        foreach (var def in graph.Places)
        {
            var planned = plan?.Place(def.Id);
            var shift = _shiftId == def.Id ? _shift : NVec.Zero;
            var centre = (planned?.Centre ?? Editor.Anchor(def)) + shift;
            var c = RoleColor(def.Role);
            bool selected = sel.Id == def.Id && (sel.Kind == Pick.Place || (sel.Kind == Pick.Piece && sel.Owner == Pick.Place));
            Circle(centre, def.Radius, c, selected, dashed: planned == null);
            if (Editor.HasIssue(def.Id)) DrawArc(S(centre), def.Radius * _zoom + 4, 0, MathF.Tau, 64, IssueColor, 2f, true);
            var anchor = Editor.Anchor(def) + shift;
            if (NVec.Distance(anchor, centre) > 1f) DrawDashedLine(S(anchor), S(centre), new Color(c, 0.8f), 1f, 4f);
            Diamond(S(anchor), 5f, c);
            if (planned != null)
            {
                var o = planned.Origin + shift;
                DrawLine(S(o), S(o + planned.Forward * MathF.Min(def.Radius, 8f)), c, 2f, true);
            }
            if (selected)
            {
                if (def.Jitter > 0) DashedCircle(anchor, def.Jitter * size, new Color(c, 0.8f));
                DrawCircle(S(Rim(centre, def.Radius)), 6f, Selected);
            }
            Label(font, centre, def.Radius, def.Id + (def.Board != null ? " (board)" : ""), selected ? Selected : c);
        }
        if (plan != null)
            foreach (var p in plan.Places.Where(p => p.Role == PlaceRole.Pocket))
            {
                bool selected = sel.Id == p.Id && (sel.Kind == Pick.Pocket || (sel.Kind == Pick.Piece && sel.Owner == Pick.Pocket));
                Circle(p.Centre, p.Radius, PocketColor, selected, false);
                Label(font, p.Centre, p.Radius, $"{p.Id}: {(string.IsNullOrEmpty(p.Content) ? "empty" : p.Content)}", selected ? Selected : PocketColor);
            }

        // the selected owner's set pieces
        var (owner, ownerId) = PiecesOwner(sel);
        var (pieces, frame) = Editor.PiecesOf(owner, ownerId);
        if (pieces != null && frame != null)
        {
            var shift = _shiftId == ownerId ? _shift : NVec.Zero;
            for (int i = 0; i < pieces.Count; i++) Piece(font, frame, shift, pieces[i], sel.Kind == Pick.Piece && sel.Index == i);
        }

        if (_connectFrom != null && graph.Place(_connectFrom) is { } from)
        {
            DrawDashedLine(S(plan?.Place(from.Id)?.Centre ?? Editor.Anchor(from)), S(_mouse), Selected, 2f, 6f);
            Text(font, new Vector2(12, 24), $"Click the place to connect '{from.Id}' to (Esc cancels)", Selected, 16);
        }
        Text(font, new Vector2(12, Size.Y - 30), Readout(), new Color(0.9f, 0.92f, 0.95f), 14);
        Text(font, new Vector2(12, Size.Y - 10),
            "LMB select / drag · Ctrl+LMB connect · RMB menu · wheel zoom · MMB pan · Del delete · Q/E turn piece · F fit · [ ] seed · Tab 3D",
            new Color(0.75f, 0.78f, 0.82f), 13);
    }

    string Readout()
    {
        var w = Editor.Result?.World;
        if (w == null || _mouse.X < 0 || _mouse.Y < 0 || _mouse.X > w.Size || _mouse.Y > w.Size) return "";
        int i = w.Index(Math.Clamp((int)MathF.Round(_mouse.X / w.SampleSpacing), 0, w.Samples - 1), Math.Clamp((int)MathF.Round(_mouse.Y / w.SampleSpacing), 0, w.Samples - 1));
        var at = GraphPlanner.Unturn(_mouse / w.Size, Editor.Turning.turns, Editor.Turning.mirrored);
        return $"x {_mouse.X:F0} z {_mouse.Y:F0} m · plan [{at.X:F3}, {at.Y:F3}] · ground {w.Height[i]:F2} m · wall {w.Wall[i]:F2} · road {w.Path[i]:F2}";
    }

    void Circle(NVec centre, float radius, Color c, bool selected, bool dashed)
    {
        var s = S(centre);
        DrawCircle(s, radius * _zoom, new Color(c, selected ? 0.2f : 0.1f));
        if (dashed) DashedCircle(centre, radius, c);
        else DrawArc(s, radius * _zoom, 0, MathF.Tau, 64, selected ? Selected : c, selected ? 3f : 2f, true);
        DrawCircle(s, 3f, c);
    }

    void DashedCircle(NVec centre, float radius, Color c)
    {
        const int dashes = 24;
        for (int k = 0; k < dashes; k++)
            DrawArc(S(centre), radius * _zoom, k * MathF.Tau / dashes, (k + 0.5f) * MathF.Tau / dashes, 4, c, 1.5f, true);
    }

    void Diamond(Vector2 at, float r, Color c) =>
        DrawColoredPolygon(new[] { at + new Vector2(0, -r), at + new Vector2(r, 0), at + new Vector2(0, r), at + new Vector2(-r, 0) }, c);

    void Label(Font font, NVec centre, float radius, string text, Color c)
    {
        var at = S(centre) + new Vector2(-150, -radius * _zoom - 8);
        DrawStringOutline(font, at, text, HorizontalAlignment.Center, 300, 14, 4, new Color(0, 0, 0, 0.85f));
        DrawString(font, at, text, HorizontalAlignment.Center, 300, 14, c);
    }

    void Text(Font font, Vector2 at, string text, Color c, int fontSize)
    {
        DrawStringOutline(font, at, text, HorizontalAlignment.Left, -1, fontSize, 4, new Color(0, 0, 0, 0.85f));
        DrawString(font, at, text, HorizontalAlignment.Left, -1, fontSize, c);
    }

    /// <summary>A set piece's footprint: its centre, the model's x and z on the map, and half its size in metres.</summary>
    (NVec at, NVec x, NVec z, float hx, float hz) Shape(PlannedPlace frame, NVec shift, PlacementDefinition piece)
    {
        var off = piece.Offset is { Length: 2 } ? new NVec(piece.Offset[0], piece.Offset[1]) : NVec.Zero;
        var at = frame.Origin + shift + frame.Forward * off.X + frame.Side * off.Y;
        // as GraphPlanner.Compile turns it: the model's +x along the frame turned by the rotation, +z a quarter on (Godot's yaw)
        float r = piece.Rotation * MathF.PI / 180f;
        var x = frame.Forward * MathF.Cos(r) - frame.Side * MathF.Sin(r);
        var z = new NVec(-x.Y, x.X);
        int cx = piece.Cells is { Length: 2 } ? piece.Cells[0] : 1, cz = piece.Cells is { Length: 2 } ? piece.Cells[1] : 1;
        return (at, x, z, cx * Editor.CellSize * 0.5f, cz * Editor.CellSize * 0.5f);
    }

    void Piece(Font font, PlannedPlace frame, NVec shift, PlacementDefinition piece, bool selected)
    {
        var (at, x, z, hx, hz) = Shape(frame, shift, piece);
        var corners = new[] { at + x * hx + z * hz, at + x * hx - z * hz, at - x * hx - z * hz, at - x * hx + z * hz }.Select(S).ToArray();
        var c = selected ? Selected : piece.Decor ? new Color(1f, 0.7f, 0.45f) : Colors.White;
        DrawColoredPolygon(corners, new Color(c, 0.3f));
        DrawPolyline(corners.Append(corners[0]).ToArray(), c, selected ? 2.5f : 1.5f, true);
        DrawLine(S(at), S(at + x * MathF.Max(hx, 1f)), c, 2f, true);
        Text(font, S(at) + new Vector2(6, -6), piece.Id, c, 12);
    }

    static Color RoleColor(PlaceRole role) => role switch
    {
        PlaceRole.Entrance => new Color(0.3f, 0.95f, 0.4f),
        PlaceRole.Exit => new Color(1f, 0.35f, 0.3f),
        PlaceRole.Board => new Color(1f, 0.9f, 0.3f),
        PlaceRole.Landmark => new Color(1f, 0.45f, 0.95f),
        PlaceRole.Pocket => PocketColor,
        _ => Colors.White,
    };

    static NVec Rim(NVec centre, float radius) => centre + new NVec(radius, 0);

    bool IsPath(PlannedPath path, int index)
    {
        var graph = Editor.Graph;
        if (path.Spur || graph == null || index < 0 || index >= graph.Paths.Count) return false;
        var def = graph.Paths[index];
        return path.From == def.From && path.To == def.To;
    }

    /// <summary>Whose set pieces a selection shows.</summary>
    static (Pick kind, string id) PiecesOwner(Selection s) => s.Kind switch
    {
        Pick.Place or Pick.Pocket or Pick.Content => (s.Kind, s.Id),
        Pick.Piece => (s.Owner, s.Id),
        _ => (Pick.Graph, null),
    };

    // ---- picking

    /// <summary>What is under a map position: the selected owner's set pieces first, then the selected place's rim handle, places, pockets, paths.</summary>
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

    // ---- input

    public override void _GuiInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown, Pressed: true } wheel:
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
            case Drag.Piece when Editor.PiecesOf(sel.Owner, sel.Id) is ({ } pieces, { } frame) && sel.Index < pieces.Count:
                var local = LayoutEditor.Local(frame, _mouse) - _grab;
                pieces[sel.Index].Offset = new[] { LayoutEditor.Round(local.X, 0.25f), LayoutEditor.Round(local.Y, 0.25f) };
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

    // ---- context menu

    static readonly PlaceRole[] AddRoles = { PlaceRole.Clearing, PlaceRole.Landmark, PlaceRole.Board, PlaceRole.Entrance, PlaceRole.Exit };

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
            for (int k = 0; k < AddRoles.Length; k++) _menu.AddItem($"Add {AddRoles[k].ToString().ToLowerInvariant()} here", 1 + k);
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
            case 21: Editor.Edit(null, () => { var p = Editor.Graph.Paths[target.Index]; p.Loop = p.Loop > 0 ? 0 : 0.25f; }, true); break;
            case 22: Editor.Edit(null, () => { var p = Editor.Graph.Paths[target.Index]; p.Road = p.Road > 0 ? 0 : 2.5f; }, true); break;
            case 31: Editor.PickScene(scene => Editor.AddPiece(Pick.Pocket, target.Id, scene, at)); break;
            case 40: Editor.RotatePiece(90f); break;
            case 41: Editor.DeleteSelection(); break;
            case 50: Editor.AddGraph(); break;
        }
    }
}
