using Godot;
using Plane2 = System.Numerics.Vector2;

namespace Terrain;

/// <summary>
/// A traveller that walks a level freely, and markers on the places with a level behind them. On <see cref="Entered"/> the
/// game loads that level, and calls <see cref="Open"/> on the way back; the camera is the game's (follow <see cref="Traveller"/>).
/// </summary>
[GlobalClass]
public partial class WorldMap : Node3D
{
    /// <summary>
    /// The terrain the map is drawn on; this node belongs at its origin. One of its own, next to the one the levels load
    /// into, so coming back to the map takes no time.
    /// </summary>
    [Export] public Terrain Terrain { get; set; }
    /// <summary>Metres a second.</summary>
    [Export] public float Speed { get; set; } = 26f;
    /// <summary>Optional: the figure that travels, its feet at the origin, facing -z. Null uses a plain game piece.</summary>
    [Export] public PackedScene Figure { get; set; }
    /// <summary>Input actions to walk left, right, up and down the screen.</summary>
    [Export] public string[] WalkActions { get; set; } = ["ui_left", "ui_right", "ui_up", "ui_down"];

    /// <summary>Raised when the player goes into a level that is open or cleared.</summary>
    public event Action<WorldNodeDefinition> Entered;
    /// <summary>Raised when a walk to a point starts, as after a click: that point, in world space.</summary>
    public event Action<Vector3> Headed;

    readonly Dictionary<string, WorldMarker> _markers = [];
    // WHY: kept when the land doesn't fit the map, so the next seed is tried; null while Open itself makes the land
    (WorldMapDefinition Map, WorldProgress Progress)? _asked;
    WorldMapDefinition _map;
    WorldJourney _journey;
    Node3D _figure;
    Plane2 _at, _velocity;
    float _walked;
    // WHY: the one of Way that is walked to next
    int _corner;

    /// <summary>The place the traveller stands at, whose level can be entered if it isn't locked; null out on the land.</summary>
    public WorldNodeDefinition Near { get; private set; }
    /// <summary>The corners of the clicked way being walked, its start first; empty when standing or steered by hand.</summary>
    public IReadOnlyList<Plane2> Way { get; private set; } = [];
    /// <summary>What can be walked on, in this node's space; null while the map is put away.</summary>
    public WorldGround Ground { get; private set; }
    public bool Walking => Way.Count > 0 || _velocity != default;
    /// <summary>Where the traveller is now, in world space.</summary>
    public Vector3 Traveller => _figure?.GlobalPosition ?? GlobalPosition;
    public bool IsOpen => _map != null;
    public WorldNodeState State(string place) => _journey.State(_map.Nodes.Find(n => n.Place == place));

    public override void _Ready() => Terrain.Generated += Reopen;

    public override void _ExitTree() => Terrain.Generated -= Reopen;

    void Reopen()
    {
        // WHY: another seed or level under an open map moves or removes its places
        if (_asked is { } asked) Open(asked.Map, asked.Progress);
    }

    /// <summary>Shows the map's level, generated on the first visit, with the journey as it stands.</summary>
    /// <returns>False when the definition doesn't fit its level; the reasons are in the log.</returns>
    public bool Open(WorldMapDefinition map, WorldProgress progress)
    {
        Clear();
        if (Terrain.Level?.Id == map.Level) Terrain.Resume();
        else Terrain.LoadLevel($"{Terrain.DataRoot}/levels/{map.Level}.json");
        _asked = (map, progress);
        Ground = Terrain.World == null ? null : new WorldGround(Terrain.World, Terrain.Placements);
        var plan = Terrain.World?.Plan;
        var issues = WorldJourney.Check(map, plan, Ground);
        foreach (var issue in issues) GD.PushError($"[WorldMap] {issue}");
        if (issues.Count > 0) return false;
        (_map, _journey) = (map, new WorldJourney(map, plan, progress));
        foreach (var node in map.Nodes)
        {
            var marker = new WorldMarker
            {
                Name = $"Marker_{node.Place}", Title = node.Name, Position = Ground.Stand(plan.Place(node.Place).Centre).ToGodot(),
            };
            AddChild(marker);
            _markers[node.Place] = marker;
        }
        AddChild(_figure = Figure?.Instantiate<Node3D>() ?? GamePiece.Build());
        _at = progress.At is [var x, var z] && Ground.Walkable(new(x, z)) ? new(x, z) : plan.Place(map.Start).Centre;
        _figure.Position = Ground.Stand(_at).ToGodot();
        progress.At = [_at.X, _at.Y];
        Near = _journey.At(_at);
        ShowMarkers();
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
        Way = [];
        _velocity = default;
        (_asked, _map, _journey, Ground, _figure, Near) = (null, null, null, null, null, null);
    }

    /// <summary>Walks to a point of the map, or as near as one can get on foot.</summary>
    public void WalkTo(Vector3 point)
    {
        if (_map == null) return;
        var to = ToLocal(point);
        (Way, _corner) = (Ground.Way(_at, new(to.X, to.Z)), 1);
        Headed?.Invoke(point);
    }

    /// <summary>Goes into the level of the place the traveller stands at.</summary>
    /// <returns>False out on the land, or when the level is locked.</returns>
    public bool Enter()
    {
        if (Near == null || _journey.State(Near) == WorldNodeState.Locked) return false;
        Entered?.Invoke(Near);
        return true;
    }

    void ShowMarkers()
    {
        foreach (var node in _map.Nodes) _markers[node.Place].Show(_journey.State(node), node == Near);
    }

    public override void _Process(double delta)
    {
        if (_map == null) return;
        float dt = (float)delta;
        var held = Held();
        if (held != default) Way = [];
        var next = Way.Count > 0 ? Follow(dt) : Steer(held, dt);
        _walked += Plane2.Distance(_at, next);
        var stride = next - _at;
        bool moved = stride != default;
        _at = next;
        // WHY: a hop per step, so the piece reads as walking and not as sliding
        var foot = Ground.Stand(_at).ToGodot() + Vector3.Up * (moved ? Mathf.Abs(Mathf.Sin(_walked * 0.7f)) * 0.6f : 0f);
        foot.Y = Mathf.Lerp(_figure.Position.Y, foot.Y, 1f - Mathf.Exp(-20f * dt));
        _figure.Position = foot;
        if (!moved) return;
        _figure.Rotation = new Vector3(0, Mathf.LerpAngle(_figure.Rotation.Y, Mathf.Atan2(-stride.X, -stride.Y),
            1f - Mathf.Exp(-12f * dt)), 0);
        (_journey.Progress.At[0], _journey.Progress.At[1]) = (_at.X, _at.Y);
        var near = _journey.At(_at);
        if (near == Near) return;
        Near = near;
        ShowMarkers();
    }

    /// <summary>The velocity asked for by the held direction, seen from the camera.</summary>
    Plane2 Held()
    {
        var held = Input.GetVector(WalkActions[0], WalkActions[1], WalkActions[2], WalkActions[3]);
        if (held == Vector2.Zero || GetViewport().GetCamera3D() is not { } camera) return default;
        var turned = held.Rotated(-camera.GlobalRotation.Y);
        return new Plane2(turned.X, turned.Y) * Speed;
    }

    /// <summary>On in the held direction, or gliding to a stop.</summary>
    Plane2 Steer(Plane2 held, float dt)
    {
        _velocity = Plane2.Lerp(_velocity, held, 1f - MathF.Exp(-14f * dt));
        if (held == default && _velocity.LengthSquared() < 1f) _velocity = default;
        return Ground.Step(_at, _velocity, _velocity.Length() * dt);
    }

    /// <summary>On along the clicked way, from corner to corner.</summary>
    Plane2 Follow(float dt)
    {
        // WHY: exactly on its lines, which are known to be free; momentum would swing it off them into a wall
        var at = _at;
        float left = Speed * dt;
        while (left > 0f && _corner < Way.Count)
        {
            var corner = Way[_corner];
            float far = Plane2.Distance(at, corner);
            if (far > 1e-4f) _velocity = (corner - at) / far * Speed;
            at = far <= left ? corner : at + (corner - at) * (left / far);
            if (far <= left) _corner++;
            left -= far;
        }
        if (_corner >= Way.Count) (Way, _velocity) = ([], default);
        return at;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_map == null || !IsVisibleInTree()) return;
        if (e.IsActionPressed("ui_accept")) Enter();
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click)
        {
            // WHY: a ray through a corner of the height map can slip between its triangles; one a pixel over then hits
            if ((Under(click.Position) ?? Under(click.Position + Vector2.One)) is not { } point) return;
            var to = ToLocal(point);
            // WHY: clicking the place one already stands at goes in, so the mouse alone is enough
            if (Near == null || _journey.At(new(to.X, to.Z)) != Near || !Enter()) WalkTo(point);
        }
        else return;
        GetViewport().SetInputAsHandled();
    }

    /// <summary>The ground under a point of the screen, or null over the sky and the land beyond the map.</summary>
    Vector3? Under(Vector2 mouse)
    {
        var camera = GetViewport().GetCamera3D();
        var from = camera.ProjectRayOrigin(mouse);
        var ray = PhysicsRayQueryParameters3D.Create(from, from + camera.ProjectRayNormal(mouse) * camera.Far);
        return GetWorld3D().DirectSpaceState.IntersectRay(ray) is { Count: > 0 } hit ? hit["position"].AsVector3() : null;
    }

    /// <summary>A place's marker, in world space.</summary>
    public Vector3 Spot(string place) => _markers[place].GlobalPosition;
}
