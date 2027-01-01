using Godot;

namespace Terrain;

/// <summary>What the field needs from the engine's side to place blades: which ground, looking how.</summary>
internal readonly record struct GrassView(Vector3 Eye, Godot.Collections.Array<Plane> Frustum);

/// <summary>Where the blades' instances go when the field starts.</summary>
internal readonly record struct GrassSpot(Rid Scenario, Vector3 Origin, bool Visible);

/// <summary>Grass drawn on the GPU around the camera: grass_place.glsl picks the blades, grass_field.gdshader draws them.</summary>
public partial class GrassField : Node3D
{
    const int ParamVec4 = 13, Octaves = 4, Capacity = 300_000;
    /// <summary>Metres the camera may move, or the edge of the view swing, before blades are picked again.</summary>
    const float Slack = 2f;
    const float TopDown = FoliageMeshes.TopDown;
    /// <summary>Metres a texel of the cleared map.</summary>
    const float ClearedTexel = 0.25f;
    static readonly Vector2 MeshMorph = new(8f, 14f);

    WorldData _world;
    GrassMaps _maps;
    GrassDefinition _def;
    internal ShaderMaterial Material { get; private set; }
    // WHY: held here: the MultiMeshes only keep their RIDs, which die with these
    readonly ArrayMesh[] _meshes = [Blade([0f, 0.25f, 0.5f, 0.75f]), Blade([0f, 0.5f])];
    byte[] _open;
    int _openSize;
    float _downwind;
    bool _openChanged;

    RenderingDevice _rd;
    Rid _placeShader, _finShader, _placePipe, _finPipe, _params, _counters, _stats, _sampler, _cleared, _placeSet, _finSet;
    readonly List<Rid> _textures = [];
    readonly Rid[] _mm = new Rid[2], _inst = new Rid[2];
    bool _live;
    Transform3D? _placedView;
    Projection _placedLens;

    /// <summary>Blades drawn (full mesh, light mesh) and overflow bits, as of the last <see cref="ReadStats"/>.</summary>
    public (uint Near, uint Far, uint Overflow) Stats { get; private set; }

    internal void Build(WorldData world, GrassMaps maps, GrassDefinition def)
    {
        (_world, _maps, _def) = (world, maps, def);
        Position = new Vector3(world.Origin, 0f, world.Origin);
        // WHY: the wind the project starts with: a lawn is combed by the wind it usually has, not by each change of it
        _downwind = ProjectSettings.GetSetting("shader_globals/wind_direction").AsGodotDictionary()["value"].AsVector2().Angle();
        _openSize = Mathf.CeilToInt(world.Size / ClearedTexel);
        _open = new byte[_openSize * _openSize];
        Array.Fill(_open, (byte)255);
        Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://src/features/Terrain/grass/grass_field.gdshader") };
        Material.SetShaderParameter("blade_width", def.Width);
        Material.SetShaderParameter("near_distance", def.Near);
        Material.SetShaderParameter("max_widen", def.MaxWiden);
        Material.SetShaderParameter("root_shade", def.RootShade);
        Material.SetShaderParameter("lean", def.Lean);
        Material.SetShaderParameter("lawn_height", def.Height);
        Material.SetShaderParameter("tufts", def.Tufts);
        Material.SetShaderParameter("view_top_down", TopDown);
        Material.SetShaderParameter("mesh_morph", MeshMorph);
        float end = Reach(Octaves - 1);
        Material.SetShaderParameter("calm", new Vector2(end * 0.5f, end * 0.95f));
        if (IsInsideTree()) Start();
    }

    // WHY: leaving the tree frees the GPU side, and a terrain may be built before it enters: both start here
    public override void _EnterTree()
    {
        if (_world != null) Start();
    }

    void Start()
    {
        _placedView = null;
        var place = GD.Load<RDShaderFile>("res://src/features/Terrain/grass/grass_place.glsl");
        var finalize = GD.Load<RDShaderFile>("res://src/features/Terrain/grass/grass_finalize.glsl");
        var spot = new GrassSpot(GetWorld3D().Scenario, GlobalPosition, IsVisibleInTree());
        var open = (byte[])_open.Clone();
        RenderingServer.CallOnRenderThread(Callable.From(() => RtInit(place, finalize, spot, open)));
    }

    /// <summary>How much grass an area of the terrain keeps, 0..1 (local xz metres), easing over the last 0.4 m inside it.</summary>
    public void SetOpen(Rect2 area, float amount)
    {
        const float ease = 0.4f;
        area.Position -= new Vector2(_world.Origin, _world.Origin);
        int x0 = Math.Max(0, (int)(area.Position.X / ClearedTexel)), z0 = Math.Max(0, (int)(area.Position.Y / ClearedTexel));
        int x1 = Math.Min(_openSize, Mathf.CeilToInt(area.End.X / ClearedTexel));
        int z1 = Math.Min(_openSize, Mathf.CeilToInt(area.End.Y / ClearedTexel));
        for (int z = z0; z < z1; z++)
            for (int x = x0; x < x1; x++)
            {
                float px = (x + 0.5f) * ClearedTexel, pz = (z + 0.5f) * ClearedTexel;
                float across = MathF.Min(px - area.Position.X, area.End.X - px), along = MathF.Min(pz - area.Position.Y, area.End.Y - pz);
                float inside = MathF.Min(across, along);
                float share = Mathf.SmoothStep(0f, ease, inside);
                // WHY: growing back is whole: easing it would leave the ring the clearing had eased
                if (amount >= 1f) share = 1f;
                ref byte open = ref _open[z * _openSize + x];
                open = Maths.ToByte(Mathf.Lerp(open / 255f, amount, share));
            }
        _openChanged = true;
    }

    /// <summary>The camera distance at which an octave's last blade is gone, as grass_place.glsl has it.</summary>
    float Reach(int octave) => 2f * _def.Near * (1 << octave);

    /// <summary>A blade as (across, up) pairs in UV and a tip; the shader shapes it.</summary>
    static ArrayMesh Blade(float[] rows)
    {
        var uvs = new List<Vector2>();
        var indices = new List<int>();
        foreach (float y in rows) uvs.AddRange([new Vector2(0, y), new Vector2(1, y)]);
        uvs.Add(new Vector2(0.5f, 1));
        for (int i = 0; i < rows.Length - 1; i++)
        {
            int a = i * 2;
            indices.AddRange([a, a + 1, a + 3, a, a + 3, a + 2]);
        }
        indices.AddRange([uvs.Count - 3, uvs.Count - 2, uvs.Count - 1]);
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = uvs.Select(u => new Vector3(u.X - 0.5f, u.Y, 0)).ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = Enumerable.Repeat(Vector3.Up, uvs.Count).ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = Enumerable.Repeat(Colors.White, uvs.Count).ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    public override void _Ready()
    {
        // WHY: after whatever moves the camera
        ProcessPriority = 1000;
        // WHY: the blades are the RenderingServer's own instances, which don't follow this node
        VisibilityChanged += () =>
        {
            bool visible = IsVisibleInTree();
            RenderingServer.CallOnRenderThread(Callable.From(() => RtShow(visible)));
        };
    }

    public override void _Process(double delta)
    {
        var camera = GetViewport().GetCamera3D();
        if (!_live || camera == null || !IsVisibleInTree()) return;
        // WHY: the blades picked cover every view within Slack of this one, so a still camera costs no compute at all
        var view = camera.GlobalTransform;
        var lens = camera.GetCameraProjection();
        if (!_openChanged && _placedView is { } last && lens == _placedLens)
        {
            float moved = view.Origin.DistanceTo(last.Origin);
            float turned = (last.Basis.Inverse() * view.Basis).GetRotationQuaternion().GetAngle();
            if (moved + turned * Reach(Octaves - 1) <= Slack) return;
        }
        (_placedView, _placedLens) = (view, lens);
        var eye = view.Origin - GlobalPosition;
        var parameters = Parameters(new GrassView(eye, camera.GetFrustum()));
        var open = _openChanged ? (byte[])_open.Clone() : null;
        _openChanged = false;
        var passes = Enumerable.Range(0, Octaves).Select(o => Tiles(eye, o)).Where(t => t.Size.X > 0 && t.Size.Y > 0).ToArray();
        RenderingServer.CallOnRenderThread(Callable.From(() => RtPlace(parameters, open, passes)));
    }

    /// <summary>The kernel's P.v[], in its order.</summary>
    byte[] Parameters(GrassView view)
    {
        var p = new List<float> { view.Eye.X, view.Eye.Y, view.Eye.Z, Slack };
        // WHY: Godot's frustum planes face outward; the kernel wants inward ones, in the terrain's space, widened by Slack
        foreach (var plane in view.Frustum.Take(6))
            p.AddRange([-plane.Normal.X, -plane.Normal.Y, -plane.Normal.Z, plane.D - plane.Normal.Dot(GlobalPosition) + Slack]);
        var tip = Maths.ToLinear(LevelJson.ParseColor(_def.TipTint)) * _def.TipLight;
        p.AddRange([_def.Near, _def.Spacing, TopDown, MeshMorph.Y]);
        p.AddRange([GlobalPosition.X, GlobalPosition.Y, GlobalPosition.Z, _world.SampleSpacing]);
        p.AddRange([_world.Samples, Capacity, _def.Height, _def.TallColor]);
        p.AddRange([tip.X, tip.Y, tip.Z, 2f]);
        // WHY: ground.gdshaderinc's cover_fade, cover_near and cover_far
        p.AddRange([25f, 140f, 0.3f, 0.85f]);
        p.AddRange([_def.Dab, _def.Comb, _def.Tufts, _downwind]);
        var bytes = new byte[ParamVec4 * 16];
        Buffer.BlockCopy(p.ToArray(), 0, bytes, 0, bytes.Length);
        return bytes;
    }

    /// <summary>The tiles of 16 x 16 blades an octave can reach from the eye, on the map.</summary>
    (int Octave, Rect2I Tiles, Vector2I Size) Tiles(Vector3 eye, int octave)
    {
        float tile = 16 * _def.Spacing * (1 << octave), reach = Reach(octave) / TopDown + Slack;
        int last = Mathf.CeilToInt(_world.Size / tile);
        var from = new Vector2I(Math.Clamp(Mathf.FloorToInt((eye.X - reach) / tile), 0, last),
            Math.Clamp(Mathf.FloorToInt((eye.Z - reach) / tile), 0, last));
        var to = new Vector2I(Math.Clamp(Mathf.CeilToInt((eye.X + reach) / tile), 0, last),
            Math.Clamp(Mathf.CeilToInt((eye.Z + reach) / tile), 0, last));
        return (octave, new Rect2I(from, to - from), to - from);
    }

    /// <summary>Reads the blade counts back (stalls the GPU: for tools only).</summary>
    public void ReadStats() => RenderingServer.CallOnRenderThread(Callable.From(() =>
    {
        if (!_live) return;
        var b = _rd.BufferGetData(_stats);
        Stats = (BitConverter.ToUInt32(b, 0), BitConverter.ToUInt32(b, 4), BitConverter.ToUInt32(b, 12));
    }));
}
