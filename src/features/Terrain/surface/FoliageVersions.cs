using Godot;

namespace Terrain;

/// <summary>
/// Shows each chunk of a distance version (<see cref="FoliageMeshes.Windows"/>) only while one of its instances can be in
/// that version's window, for the viewport's own camera: another one sees the trees near that camera at its detail.
/// </summary>
internal sealed partial class FoliageVersions : Node3D
{
    // WHY: Godot's visibility ranges can't do this: they measure to a chunk's centre and know nothing of the distance being
    // shortened looking down, so with the slack that needs a wood drew twice the triangles it showed
    readonly List<(GeometryInstance3D node, Aabb origins, Vector2 window)> _chunks = [];
    // WHY: metres of slack, so a camera that moves after this node has run is still covered
    const float Slack = 2f;
    Vector3 _eye = Vector3.Inf;

    // WHY: after the camera has moved, and also while the game is paused, as a camera may still fly then
    public FoliageVersions() => (ProcessPriority, ProcessMode) = (1000, ProcessModeEnum.Always);

    /// <param name="origins">Bounds of the instances' origins.</param>
    public void Add(GeometryInstance3D node, Aabb origins, Vector2 window) => _chunks.Add((node, origins, window));

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera || camera.GlobalPosition == _eye) return;
        _eye = camera.GlobalPosition;
        var eye = GlobalTransform.AffineInverse() * _eye;
        foreach (var (node, origins, window) in _chunks)
        {
            Vector3 low = origins.Position - eye, high = origins.End - eye;
            var far = low.Abs().Max(high.Abs());
            var near = low.Max(-high).Max(Vector3.Zero);
            node.Visible = Shortened(near) - Slack <= window.Y && Shortened(far) + Slack >= window.X;
        }
    }

    // WHY: as foliage_view_distance; it grows with both the way across and the way down, so a box's nearest and farthest
    // corners bound it
    static float Shortened(Vector3 to) => FoliageMeshes.VersionTopDown * to.Length()
        + (1f - FoliageMeshes.VersionTopDown) * new Vector2(to.X, to.Z).Length();
}
