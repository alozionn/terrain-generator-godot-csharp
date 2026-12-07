using Godot;
using NVec = System.Numerics.Vector2;

namespace Terrain;

/// <summary>
/// Drawing the plan: places, paths, pockets, pieces, the hover readout and the key line.
/// </summary>
public partial class MapView
{
    public override void _Draw()
    {
        if (FitPending && Editor.Ground != null) Fit();
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.07f, 0.08f, 0.1f));
        float size = Editor.MapSize;
        if (Editor.Ground != null) DrawTextureRect(Editor.Ground,
            new Rect2(S(NVec.Zero), new Vector2(size, size) * _zoom), false);
        var font = ThemeDB.FallbackFont;
        var graph = Editor.Graph;
        if (graph == null)
        {
            Text(font, new Vector2(20, 30), "This layout has no graph. Right-click or use the inspector to add one.",
                Colors.White, 16);
            return;
        }
        var plan = Editor.Plan;
        var sel = Editor.Selected;
        if (_shiftId != null && _drag != Drag.Place && Editor.ResultVersion >= _shiftVersion) _shiftId = null;

        // WHY: boards
        if (plan != null)
            foreach (var zone in plan.Zones)
            {
                float cell = Editor.CellSize;
                var a = S(new NVec(zone.Origin[0], zone.Origin[1]) * cell);
                var b = S(new NVec(zone.Origin[0] + zone.Cells[0], zone.Origin[1] + zone.Cells[1]) * cell);
                DrawRect(new Rect2(a, b - a), new Color(1f, 0.9f, 0.3f, 0.7f), false, 1.5f);
            }

        // WHY: corridors and routes
        if (plan != null)
            foreach (var path in plan.Paths)
            {
                var pts = path.Points.Select(S).ToArray();
                bool selected = (sel.Kind == Pick.Path && IsPath(path, sel.Index))
                    || (sel.Kind == Pick.Pocket && path.Spur && path.To == sel.Id);
                var c = selected ? Selected : path.Main ? Colors.White : path.Spur ? PocketColor
                    : new Color(0.8f, 0.82f, 0.85f);
                DrawPolyline(pts, new Color(c, selected ? 0.28f : 0.14f), path.Width * _zoom);
                DrawPolyline(pts, c, path.Road > 0 ? 3f : 1.5f, true);
            }

        // WHY: places: the circle where this seed put it, the diamond where it was authored
        foreach (var def in graph.Places)
        {
            var planned = plan?.Place(def.Id);
            var shift = _shiftId == def.Id ? _shift : NVec.Zero;
            var centre = (planned?.Centre ?? Editor.Anchor(def)) + shift;
            var c = RoleColor(def.Role);
            bool selected = sel.Id == def.Id
                && (sel.Kind == Pick.Place || (sel.Kind == Pick.Piece && sel.Owner == Pick.Place));
            Circle(centre, def.Radius, c, selected, dashed: planned == null);
            if (Editor.HasIssue(def.Id)) DrawArc(S(centre), def.Radius * _zoom + 4, 0, MathF.Tau, 64, IssueColor, 2f,
                true);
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
                bool selected = sel.Id == p.Id
                    && (sel.Kind == Pick.Pocket || (sel.Kind == Pick.Piece && sel.Owner == Pick.Pocket));
                Circle(p.Centre, p.Radius, PocketColor, selected, false);
                Label(font, p.Centre, p.Radius, $"{p.Id}: {(string.IsNullOrEmpty(p.Content) ? "empty" : p.Content)}",
                    selected ? Selected : PocketColor);
            }

        // WHY: the selected owner's set pieces
        var (owner, ownerId) = PiecesOwner(sel);
        var (pieces, frame) = Editor.PiecesOf(owner, ownerId);
        if (pieces != null && frame != null)
        {
            var shift = _shiftId == ownerId ? _shift : NVec.Zero;
            for (int i = 0; i < pieces.Count; i++) Piece(font, frame, shift, pieces[i],
                sel.Kind == Pick.Piece && sel.Index == i);
        }

        if (_connectFrom != null && graph.Place(_connectFrom) is { } from)
        {
            DrawDashedLine(S(plan?.Place(from.Id)?.Centre ?? Editor.Anchor(from)), S(_mouse), Selected, 2f, 6f);
            Text(font, new Vector2(12, 24), $"Click the place to connect '{from.Id}' to (Esc cancels)", Selected, 16);
        }
        Text(font, new Vector2(12, Size.Y - 30), Readout(), new Color(0.9f, 0.92f, 0.95f), 14);
        Text(font, new Vector2(12, Size.Y - 10),
            "LMB select / drag · Ctrl+LMB connect · RMB menu · wheel zoom · MMB pan · Del delete · Q/E turn piece · " +
            "F fit · [ ] seed · Tab 3D",
            new Color(0.75f, 0.78f, 0.82f), 13);
    }

    string Readout()
    {
        var w = Editor.Result?.World;
        if (w == null || _mouse.X < 0 || _mouse.Y < 0 || _mouse.X > w.Size || _mouse.Y > w.Size) return "";
        int i = w.Index(Math.Clamp((int)MathF.Round(_mouse.X / w.SampleSpacing), 0, w.Samples - 1),
            Math.Clamp((int)MathF.Round(_mouse.Y / w.SampleSpacing), 0, w.Samples - 1));
        var at = GraphPlanner.Unturn(_mouse / w.Size, Editor.Turning.turns, Editor.Turning.mirrored);
        return $"x {_mouse.X:F0} z {_mouse.Y:F0} m · plan [{at.X:F3}, {at.Y:F3}] · ground {w.Height[i]:F2} m · " +
               $"wall {w.Wall[i]:F2} · road {w.Path[i]:F2}";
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
            DrawArc(S(centre), radius * _zoom, k * MathF.Tau / dashes, (k + 0.5f) * MathF.Tau / dashes, 4, c, 1.5f,
                true);
    }

    void Diamond(Vector2 at, float r, Color c) =>
        DrawColoredPolygon([at + new Vector2(0, -r), at + new Vector2(r, 0), at + new Vector2(0, r),
            at + new Vector2(-r, 0)], c);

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

    /// <summary>
    /// A set piece's footprint: its centre, the model's x and z on the map, and half its size in metres.
    /// </summary>
    (NVec at, NVec x, NVec z, float hx, float hz) Shape(PlannedPlace frame, NVec shift, PlacementDefinition piece)
    {
        var off = piece.Offset is { Length: 2 } ? new NVec(piece.Offset[0], piece.Offset[1]) : NVec.Zero;
        var at = frame.Origin + shift + frame.Forward * off.X + frame.Side * off.Y;
        // WHY: as GraphPlanner.Compile turns it: the model's +x along the frame turned by the rotation, +z a quarter on
        // (Godot's yaw)
        float r = piece.Rotation * MathF.PI / 180f;
        var x = frame.Forward * MathF.Cos(r) - frame.Side * MathF.Sin(r);
        var z = new NVec(-x.Y, x.X);
        int cx = piece.Cells is { Length: 2 } ? piece.Cells[0] : 1,
            cz = piece.Cells is { Length: 2 } ? piece.Cells[1] : 1;
        return (at, x, z, cx * Editor.CellSize * 0.5f, cz * Editor.CellSize * 0.5f);
    }

    void Piece(Font font, PlannedPlace frame, NVec shift, PlacementDefinition piece, bool selected)
    {
        var (at, x, z, hx, hz) = Shape(frame, shift, piece);
        var corners = new[] { at + x * hx + z * hz, at + x * hx - z * hz, at - x * hx - z * hz,
            at - x * hx + z * hz }.Select(S).ToArray();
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
}
