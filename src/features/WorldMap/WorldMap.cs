using Godot;

namespace Terrain;

/// <summary>
/// Markers on a level's places and a traveller that walks its roads. On <see cref="Entered"/> the game loads that level, and
/// calls <see cref="Open"/> on the way back; the camera is the game's too (follow <see cref="Traveller"/>).
/// </summary>
[GlobalClass]
public partial class WorldMap : Node3D
{
    /// <summary>Pixels round a marker's foot that the mouse picks it in.</summary>
    const float PickRadius = 60f;

    /// <summary>
    /// The terrain the map is drawn on; this node belongs at its origin. One of its own, next to the one the levels load
    /// into, so coming back to the map takes no time.
    /// </summary>
    [Export] public Terrain Terrain { get; set; }
    /// <summary>Metres a second.</summary>
    [Export] public float Speed { get; set; } = 32f;
    /// <summary>Optional: the figure that travels, its feet at the origin, facing -z. Null uses a plain game piece.</summary>
    [Export] public PackedScene Figure { get; set; }

    /// <summary>Raised when the traveller has come to a level and goes in.</summary>
    public event Action<WorldNodeDefinition> Entered;
    /// <summary>Raised when the traveller comes to rest at a place.</summary>
    public event Action<string> Arrived;

    readonly Dictionary<string, WorldMarker> _markers = [];
    WorldMapDefinition _map;
    WorldJourney _journey;
    WorldTrail _trail;
    Node3D _figure;
    TrailDots _dots;
    float _walked;
    string _to;

    /// <summary>The marker the player has picked; the traveller's own place at first.</summary>
    public string Selected { get; private set; } = "";
    public bool Travelling => _trail != null;
    /// <summary>Where the traveller is now, in world space.</summary>
    public Vector3 Traveller => _figure?.GlobalPosition ?? GlobalPosition;
    public WorldNodeDefinition Node(string place) => _map?.Nodes.Find(n => n.Place == place);
    public WorldNodeState State(string place) => Node(place) is { } node ? _journey.State(node) : WorldNodeState.Open;

    public override void _Ready() => Terrain.Generated += Reopen;

    public override void _ExitTree() => Terrain.Generated -= Reopen;

    void Reopen()
    {
        // WHY: another seed or level under an open map moves or removes its places; Open clears _map before it generates
        if (_map is { } map) Open(map, _journey.Progress);
    }

    /// <summary>Shows the map's level, generated on the first visit, with the journey as it stands.</summary>
    /// <returns>False when the definition doesn't fit its level; the reasons are in the log.</returns>
    public bool Open(WorldMapDefinition map, WorldProgress progress)
    {
        Clear();
        if (Terrain.Level?.Id == map.Level) Terrain.Resume();
        else Terrain.LoadLevel($"{Terrain.DataRoot}/levels/{map.Level}.json");
        var issues = WorldJourney.Check(map, Terrain.World?.Plan);
        foreach (var issue in issues) GD.PushError($"[WorldMap] {issue}");
        if (issues.Count > 0) return false;
        var plan = Terrain.World.Plan;
        if (plan.Place(progress.At) == null) progress.At = map.Start;
        (_map, _journey) = (map, new WorldJourney(map, plan, progress));
        foreach (var node in map.Nodes)
        {
            var marker = new WorldMarker { Name = $"Marker_{node.Place}", Title = node.Name, Position = Ground(node.Place) };
            AddChild(marker);
            _markers[node.Place] = marker;
        }
        AddChild(_dots = new TrailDots { Name = "Trail" });
        AddChild(_figure = Figure?.Instantiate<Node3D>() ?? GamePiece.Build());
        _figure.Position = Ground(progress.At);
        Select(progress.At);
        return true;
    }

    /// <summary>Puts the map and its terrain away until the next <see cref="Open"/>.</summary>
    public void Close()
    {
        Clear();
        Terrain.Suspend();
    }

    void Clear()
    {
        foreach (var child in GetChildren()) child.QueueFree();
        _markers.Clear();
        (_map, _journey, _trail, _figure, _dots) = (null, null, null, null, null);
    }

    /// <summary>Picks a place and shows the way there.</summary>
    public void Select(string place)
    {
        if (_map == null || Travelling) return;
        Selected = place;
        Refresh();
        _dots.Show(_journey.Route(place) is { } way ? new WorldTrail(Terrain.World, way) : null);
    }

    /// <summary>Sets off for a place, or goes into its level when the traveller stands there.</summary>
    /// <returns>False when the way is closed.</returns>
    public bool TravelTo(string place)
    {
        if (_map == null || Travelling) return false;
        Select(place);
        if (place == _journey.Progress.At)
        {
            if (Node(place) is { } node) Entered?.Invoke(node);
            return true;
        }
        if (_journey.Route(place) is not { } way) return false;
        (_trail, _walked, _to) = (new WorldTrail(Terrain.World, way), 0f, place);
        return true;
    }

    void Refresh()
    {
        foreach (var node in _map.Nodes) _markers[node.Place].Show(_journey.State(node), node.Place == Selected);
    }

    public override void _Process(double delta)
    {
        if (_trail == null) return;
        _walked += Speed * (float)delta;
        var at = _trail.At(_walked).ToGodot();
        var ahead = _trail.At(_walked + 3f).ToGodot() - at;
        // WHY: a hop per step, so the piece reads as walking and not as sliding
        _figure.Position = at + Vector3.Up * Mathf.Abs(Mathf.Sin(_walked * 0.7f)) * 0.6f;
        if (new Vector2(ahead.X, ahead.Z).LengthSquared() > 0.01f)
            _figure.Rotation = new Vector3(0, Mathf.LerpAngle(_figure.Rotation.Y, Mathf.Atan2(-ahead.X, -ahead.Z),
                1f - Mathf.Exp(-10f * (float)delta)), 0);
        if (_walked < _trail.Length) return;
        _figure.Position = _trail.At(_trail.Length).ToGodot();
        _journey.Progress.At = _to;
        _trail = null;
        Select(_to);
        Arrived?.Invoke(_to);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_map == null || !IsVisibleInTree()) return;
        if (Travelling)
        {
            // WHY: pressing on hurries the traveller to the end instead of doing nothing
            if (e.IsActionPressed("ui_accept") || e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                _walked = _trail.Length;
            return;
        }
        if (e.IsActionPressed("ui_accept")) TravelTo(Selected);
        else if (Direction(e) is { } direction)
        {
            if (Next(direction) is { } next) Select(next);
        }
        else if (e is InputEventMouseMotion motion && Under(motion.Position) is { } hovered && hovered != Selected)
            Select(hovered);
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click
            && Under(click.Position) is { } place) TravelTo(place);
        else return;
        GetViewport().SetInputAsHandled();
    }

    static System.Numerics.Vector2? Direction(InputEvent e) =>
        e.IsActionPressed("ui_left") ? new(-1, 0) : e.IsActionPressed("ui_right") ? new(1, 0)
        : e.IsActionPressed("ui_up") ? new(0, -1) : e.IsActionPressed("ui_down") ? new(0, 1) : null;

    string Next(System.Numerics.Vector2 direction)
    {
        var from = OnScreen(Selected);
        return WorldJourney.Toward(new(from.X, from.Y), direction, _markers.Keys.Where(p => p != Selected)
            .Select(p => (p, OnScreen(p))).Select(p => (p.p, new System.Numerics.Vector2(p.Item2.X, p.Item2.Y))));
    }

    string Under(Vector2 mouse) =>
        _markers.Keys.Where(p => OnScreen(p).DistanceTo(mouse) < PickRadius).MinBy(p => OnScreen(p).DistanceTo(mouse));

    /// <summary>A place's marker on the screen; far outside it when behind the camera.</summary>
    public Vector2 OnScreen(string place)
    {
        var at = ToGlobal(Ground(place));
        return GetViewport().GetCamera3D() is { } camera && !camera.IsPositionBehind(at) ? camera.UnprojectPosition(at)
            : new Vector2(-1e5f, -1e5f);
    }

    Vector3 Ground(string place)
    {
        var at = Terrain.World.Plan.Place(place).Centre;
        return new Vector3(at.X, Terrain.World.HeightAt(at.X, at.Y), at.Y);
    }
}
