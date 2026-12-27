using Godot;

namespace Terrain;

/// <summary>
/// The vendored ocean around the level: it calms its waves, adds surf and tints the shallows from the ground under it,
/// foams round the placements' waterlines, and carries the placements with a hull.
/// </summary>
public partial class DemoRoot
{
    readonly List<Node3D> _floaters = [];
    string _oceanPreset;

    void FitOcean(global::Ocean.Ocean ocean)
    {
        var w = _terrain.World;
        bool wet = w.Height.Min() < 0f;
        ocean.Visible = wet;
        ocean.ProcessMode = wet ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        if (!wet) return;
        string preset = _terrain.Level.Ocean is { Length: > 0 } id ? $"res://data/ocean_{id}.json" : ocean.ConfigPath;
        if (preset != (_oceanPreset ?? ocean.ConfigPath)) ocean.LoadConfig(preset);
        _oceanPreset = preset;
        var (floor, samples, spacing, origin) = w.Surround is { } ring ? WithSurround(w, ring)
            : (w.Height, w.Samples, w.SampleSpacing, 0f);
        ocean.SetSeaFloor(global::Ocean.SeaFloor.FromHeights(floor, samples, samples, spacing,
            new System.Numerics.Vector2(origin), seaLevel: ocean.GlobalPosition.Y));
        ocean.ClearBodies();
        foreach (var body in WaterBodies()) ocean.AddBody(body);
        AddFloaters(ocean);
    }

    /// <summary>The map's ground and the nearest of the land beyond it, so the water doesn't change at the map's edge.</summary>
    static (float[] Heights, int Samples, float Spacing, float Origin) WithSurround(WorldData w, WorldData ring)
    {
        const float spacing = 2f;
        float margin = MathF.Min(160f, -ring.Origin);
        int n = (int)((w.Size + 2f * margin) / spacing) + 1;
        var heights = new float[n * n];
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float px = x * spacing - margin, pz = z * spacing - margin;
                bool inside = px >= 0f && pz >= 0f && px <= w.Size && pz <= w.Size;
                heights[z * n + x] = inside ? w.HeightAt(px, pz) : ring.HeightAt(px - ring.Origin, pz - ring.Origin);
            }
        return (heights, n, spacing, -margin);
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
        // WHY: a suspended level keeps its floaters, and a resumed one already has them
        var afloat = _terrain.Placements.Select(p => _terrain.PlacedNode(p.Id)?.GetParent()).ToHashSet();
        foreach (var f in _floaters.Where(f => IsInstanceValid(f) && f.GetParent() == _terrain && !afloat.Contains(f)))
            f.QueueFree();
        _floaters.RemoveAll(f => !IsInstanceValid(f) || f.IsQueuedForDeletion());
        foreach (var p in _terrain.Placements)
        {
            var node = _terrain.PlacedNode(p.Id);
            var hull = p.Water.Find(f => f.Shape == "hull");
            if (node == null || hull == null || node.GetParent() is global::Ocean.Floater) continue;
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
