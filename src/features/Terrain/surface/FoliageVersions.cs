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
    // WHY: metres, for rounding, and for the demo's --pop, which moves the shader's eye but not the camera
    const float Slack = 2f;
    Vector3 _eye = Vector3.Inf;

    /// <param name="origins">Bounds of the instances' origins.</param>
    public void Add(GeometryInstance3D node, Aabb origins, Vector2 window)
    {
        _chunks.Add((node, origins, window));
        // WHY: taking a tree's pictures draws a frame in the middle of a build; the chunks after it still need a look
        _eye = Vector3.Inf;
    }

    // WHY: at the draw, not in _Process: tweens and deferred calls may still move the camera after that, and a cut would
    // draw one frame with the old place's versions
    public override void _EnterTree() => RenderingServer.FramePreDraw += Update;

    public override void _ExitTree() => RenderingServer.FramePreDraw -= Update;

    void Update()
    {
        if (GetViewport().GetCamera3D() is not { } camera) return;
        // WHY: with the camera's offsets and interpolation, as the shader's CAMERA_POSITION_WORLD has them
        var at = camera.GetCameraTransform().Origin;
        if (at == _eye) return;
        _eye = at;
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
