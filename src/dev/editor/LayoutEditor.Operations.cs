using System.Text.RegularExpressions;
using Godot;
using NVec = System.Numerics.Vector2;

namespace Terrain;

/// <summary>
/// The operations the map and inspector offer (add, duplicate, rename, delete), and map coordinates.
/// </summary>
public partial class LayoutEditor
{
    public void AddGraph()
    {
        if (Layout == null || Graph != null) return;
        Edit(null, () => Layout.Graph = StarterGraph(Layout.Falloff.LandHeight), true);
    }

    /// <summary>A new layout graph: an entrance at the bottom, an exit at the top, one path between them.</summary>
    static GraphDefinition StarterGraph(float landHeight) => new()
    {
        Orient = GraphOrient.Any,
        Places =
        {
            new PlaceDefinition { Id = "entrance", Role = PlaceRole.Entrance, At = [0.5f, 0.82f], Height = landHeight },
            new PlaceDefinition { Id = "exit", Role = PlaceRole.Exit, At = [0.5f, 0.18f], Height = landHeight },
        },
        Paths = { new PathDefinition { From = "entrance", To = "exit", Width = 10, Road = 3 } },
    };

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
        copy.At = [Math.Clamp(def.At[0] + 0.05f, 0f, 1f), Math.Clamp(def.At[1] + 0.05f, 0f, 1f)];
        Edit(null, () => Graph.Places.Add(copy));
        Select(new Selection(Pick.Place, copy.Id));
    }

    public static ZoneDefinition NewBoard(PlaceDefinition place) => new()
    {
        Cells = [14, 12], Height = [place.Height - 0.2f, place.Height + 0.2f], Corner = 4, Ragged = 3, Blend = 6,
    };

    public void RenamePlace(string from, string to)
    {
        to = to.Trim();
        if (from == to) return;
        if (Graph?.Place(to) != null
            || string.IsNullOrEmpty(to)) { _status.Text = $"can't rename '{from}' to '{to}': empty or taken"; return; }
        Edit(null, () => Graph.RenamePlace(from, to));
        Select(new Selection(Pick.Place, to));
    }

    public void AddPath(string from, string to)
    {
        if (Graph == null || from == to) return;
        int existing = Graph.Paths.FindIndex(p => (p.From == from && p.To == to) || (p.From == to && p.To == from));
        if (existing < 0)
        {
            Edit(null, () => Graph.Paths.Add(new PathDefinition { From = from, To = to, Width = 8, Road = 2,
                Wander = 0.15f }));
            existing = Graph.Paths.Count - 1;
        }
        Select(new Selection(Pick.Path, Index: existing));
    }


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
                // WHY: shown in the first pocket that picked it, if any did this seed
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
        var piece = new PlacementDefinition { Id = id, Scene = scene, Cells = [2, 2],
            Offset = [Round(offset.X, 0.25f), Round(offset.Y, 0.25f)] };
        Edit(null, () => pieces.Add(piece));
        Select(new Selection(Pick.Piece, ownerId, pieces.Count - 1, ownerKind));
    }

    public void RotatePiece(float degrees)
    {
        var s = Selected;
        if (s.Kind != Pick.Piece || PiecesOf(s.Owner, s.Id).pieces is not { } pieces) return;
        Edit("rotate", () => pieces[s.Index].Rotation = ((pieces[s.Index].Rotation + degrees) % 360f + 360f) % 360f,
            true);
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

    // WHY: ---- map coordinates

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
        return [Round(Math.Clamp(at.X, 0f, 1f), 0.001f), Round(Math.Clamp(at.Y, 0f, 1f), 0.001f)];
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
            Forward = GraphPlanner.Rotate(NVec.UnitX, Turning.turns, Turning.mirrored),
                Side = GraphPlanner.Rotate(NVec.UnitY, Turning.turns, Turning.mirrored),
        };
    }

    public static float Round(float v, float step) => MathF.Round(v / step) * step;

    /// <summary>Whether a rule failure names this place (as 'id' or in a path's name).</summary>
    public bool HasIssue(string id) => Result != null && Result.Issues.Any(i => Names(i, id));

    static bool Names(string issue, string id) =>
        issue.Contains($"'{id}'")
            || Regex.IsMatch(issue, $@"(^|[\s(]){Regex.Escape(id)}-|-{Regex.Escape(id)}($|[\s,)])");
}
