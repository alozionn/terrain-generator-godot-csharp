using Godot;

namespace Terrain;

/// <summary>
/// The vendored ocean around the level: it calms its waves, adds surf and tints the shallows from the ground under it,
/// foams round the placements' waterlines, and carries the placements with a hull.
/// </summary>
public partial class DemoRoot
{
    readonly List<Node3D> _floaters = [];

    void FitOcean(global::Ocean.Ocean ocean)
    {
        var w = _terrain.World;
        ocean.SetSeaFloor(global::Ocean.SeaFloor.FromHeights(w.Height, w.Samples, w.Samples, w.SampleSpacing,
            System.Numerics.Vector2.Zero, seaLevel: ocean.GlobalPosition.Y));
        ocean.ClearBodies();
        foreach (var body in WaterBodies()) ocean.AddBody(body);
        AddFloaters(ocean);
    }

    /// <summary>The placements' waterline footprints, moved with their placed models, as the ocean's bodies.</summary>
    IEnumerable<global::Ocean.WaterBody> WaterBodies()
    {
        foreach (var p in _terrain.Placements)
        {
            var node = _terrain.PlacedNode(p.Id);
            if (node == null) continue;
            var xf = node.GlobalTransform;
            float scale = xf.Basis.Scale.X, yaw = node.GlobalRotation.Y;
            foreach (var f in p.Water)
            {
                var c = xf * new Vector3(f.At[0], 0, f.At[1]);
                var xz = new System.Numerics.Vector2(c.X, c.Z);
                float heading = yaw + Mathf.DegToRad(f.Heading);
                float length = f.Length * scale, beam = f.Beam * scale;
                var body = f.Shape switch
                {
                    "box" => global::Ocean.WaterBody.Box(xz, heading, length, beam, f.Top),
                    "hull" => global::Ocean.WaterBody.Hull(xz, heading, length, beam, f.Draft, f.Top),
                    _ => global::Ocean.WaterBody.Circle(xz, f.Radius * scale, f.Top),
                };
                if (f.Shape != "hull") body.Skirt = f.Skirt;
                body.Reach = f.Reach;
                yield return body;
            }
        }
    }

    /// <summary>
    /// Placements with a hull footprint ride the water: each placed model goes under an Ocean.Floater, level at its
    /// place and yaw, that samples the water over the hull's footprint. The last generation's floaters go with it.
    /// </summary>
    void AddFloaters(global::Ocean.Ocean ocean)
    {
        foreach (var f in _floaters)
            if (IsInstanceValid(f)) f.QueueFree();
        _floaters.Clear();
        foreach (var p in _terrain.Placements)
        {
            var node = _terrain.PlacedNode(p.Id);
            var hull = p.Water.Find(f => f.Shape == "hull");
            if (node == null || hull == null) continue;
            // WHY: the footprint in the model's frame, unscaled: length along the hull's heading
            float scale = node.GlobalTransform.Basis.Scale.X;
            var turn = new Basis(Vector3.Up, Mathf.DegToRad(hull.Heading));
            var centre = new Vector2(hull.At[0], hull.At[1]) * scale;
            var corners = global::Ocean.PlaneFit.Footprint(System.Numerics.Vector2.Zero,
                new System.Numerics.Vector2(hull.Length * scale, hull.Beam * scale));
            var points = Array.ConvertAll(corners, c =>
            {
                var r = turn * new Vector3(c.X, 0, c.Y);
                return centre + new Vector2(r.X, r.Z);
            });
            // WHY: placed before it enters the tree: it takes its heading and rest height in _Ready
            var floater = new global::Ocean.Floater
            {
                Name = $"{node.Name}Floater", Water = ocean, Points = points,
                Draft = node.GlobalPosition.Y - ocean.GlobalPosition.Y,
                Transform = new Transform3D(new Basis(Vector3.Up, node.Rotation.Y), node.Position),
            };
            node.GetParent().AddChild(floater);
            node.Reparent(floater);
            _floaters.Add(floater);
        }
    }
}
