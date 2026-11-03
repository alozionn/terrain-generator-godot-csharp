using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Terrain.Core.Foliage;
using Terrain.Core.Level;
using Terrain.Core.World;

namespace Terrain.Dev;

/// <summary>
/// Experiment: a camera-following GPU grass field instead of CPU-placed clump instances. A compute kernel
/// (gpu_grass_place.glsl) tests every grid cell around the camera and appends one blade per surviving cell into two
/// indirect MultiMeshes (near and far blade meshes), and places them again only once the camera has moved past
/// <see cref="Slack"/>. Nothing per blade runs on the CPU and the cost no longer scales with the map. What grows where
/// comes from the existing foliage placement: the clump grass instances are splatted into per-sample maps (blades per
/// m², tall and flower shares, tall colour and height, flower head colour), so biomes, clusters and the board's edge
/// carry over. After Waailand (github.com/Niekvdm/godot-waailand, MIT).
/// Indirect MultiMesh rules (from Waailand's notes): allocate with use_indirect THEN set the mesh; a custom AABB;
/// compute writes only word 1 of the draw command; never touch these MultiMeshes through the CPU-side API.
/// </summary>
public partial class GpuGrass : Node3D
{
    const int Stride = 20; // floats per instance: 3x4 transform, colour, custom
    const int ParamVec4 = 16;

    /// <summary>Metres between grid cells: at most one blade per cell.</summary>
    public float Pitch { get; set; } = 0.1f;
    public float Radius { get; set; } = 200f;
    public float EdgeFade { get; set; } = 30f;
    /// <summary>Thinning: full density to DMorph, down to KLo by DSwitch (where blades swap to the far mesh), then to KFar over Far.</summary>
    public float DMorph { get; set; } = 40f;
    public float DSwitch { get; set; } = 70f;
    public float KLo { get; set; } = 0.4f;
    public Vector2 Far { get; set; } = new(80f, 170f);
    public float KFar { get; set; } = 0.12f;
    public float WidthExp { get; set; } = 0.5f;
    public float WidthCap { get; set; } = 3.5f;
    public float GrowM { get; set; } = 2f;
    public float TopDown { get; set; } = 0.6f;
    public float ClumpCell { get; set; } = 0.45f;
    public float ClumpPull { get; set; } = 0.35f;
    /// <summary>Short grass is gone between half and all of this distance.</summary>
    public float ShortRange { get; set; } = 30f;
    public float MaxSlope { get; set; } = 40f;
    public float ShortHeight { get; set; } = 0.2f;
    public float FlowerHeight { get; set; } = 0.35f;
    public float BladeWidth { get; set; } = 0.07f;
    public Color ShortColor { get; set; } = new(0.66f, 0.81f, 0.36f);
    /// <summary>Scales the blades per m² from the foliage placement before they become a share of grid cells.</summary>
    public float DensityScale { get; set; } = 1.6f;
    public int CapHi { get; set; } = 400_000;
    public int CapLo { get; set; } = 400_000;
    /// <summary>Metres the frustum is widened by when blades are placed; the camera may move (or turn, at Radius) this far before they are placed again.</summary>
    public float Slack { get; set; } = 2f;

    /// <summary>Last frame's blade counts (near, far) and overflow bits, read with <see cref="ReadStats"/>.</summary>
    public (uint hi, uint lo, uint overflow) Stats { get; private set; }

    WorldData _world;
    Image _heights, _field, _tall, _head;
    ShaderMaterial _material;
    ArrayMesh _meshHi, _meshLo; // held here: the MultiMeshes only keep their RIDs, which die with these

    RenderingDevice _rd;
    Rid _placeShader, _finShader, _placePipe, _finPipe, _params, _counters, _stats, _sampler;
    Rid _texHeights, _texField, _texTall, _texHead, _placeSet, _finSet;
    readonly Rid[] _mm = new Rid[2], _inst = new Rid[2], _dst = new Rid[2], _cmd = new Rid[2];
    bool _live;
    Transform3D? _placedView;
    (float, float, float, Vector2) _placedLens;

    /// <summary>Clump meshes whose instances are turned into blades; the caller drops them from the instancer.</summary>
    public static IEnumerable<string> GrassMeshes(FoliageMeshSetDefinition meshes) =>
        meshes.Meshes.Where(Surface.FoliageMeshes.IsClump).Select(m => m.Id);

    public void Build(WorldData world, FoliageResult foliage, FoliageMeshSetDefinition meshes)
    {
        _world = world;
        int n = world.Samples;
        float area = world.SampleSpacing * world.SampleSpacing;
        var blades = new float[n * n];
        var tall = new float[n * n];
        var flower = new float[n * n];
        var tallH = new float[n * n];
        var tallC = new System.Numerics.Vector3[n * n];
        var headC = new System.Numerics.Vector3[n * n];
        foreach (var def in meshes.Meshes.Where(Surface.FoliageMeshes.IsClump))
        {
            if (!foliage.ByMesh.TryGetValue(def.Id, out var list)) continue;
            bool isFlower = def.Scene == "procedural:flowers";
            float h = (def.BladeHeight[0] + def.BladeHeight[^1]) * 0.5f;
            bool isTall = !isFlower && h > 0.3f;
            var color = LevelJson.ParseColor(def.Color);
            var head = LevelJson.ParseColor(def.HeadColor);
            foreach (var f in list)
            {
                int x = Math.Clamp((int)MathF.Round(f.X / world.SampleSpacing), 0, n - 1);
                int z = Math.Clamp((int)MathF.Round(f.Z / world.SampleSpacing), 0, n - 1);
                int i = z * n + x;
                float b = def.Blades * f.Scale * f.Scale / area;
                blades[i] += b;
                if (isFlower)
                {
                    float hb = b * def.Heads;
                    flower[i] += hb;
                    headC[i] += head * hb;
                    tall[i] += b - hb;
                    tallC[i] += color * (b - hb);
                    tallH[i] += h * f.Scale * (b - hb);
                }
                else if (isTall)
                {
                    tall[i] += b;
                    tallC[i] += color * b;
                    tallH[i] += h * f.Scale * b;
                }
            }
        }
        // clumps land on one sample each: spread them over their neighbours so density is a field, not dots
        for (int pass = 0; pass < 2; pass++)
        {
            blades = Blur(blades, n); tall = Blur(tall, n); flower = Blur(flower, n); tallH = Blur(tallH, n);
            tallC = Blur(tallC, n); headC = Blur(headC, n);
        }

        var field = new byte[n * n * 4];
        var tallBytes = new byte[n * n * 4];
        var headBytes = new byte[n * n * 4];
        var heights = new byte[n * n * 4];
        static byte B(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
        float cells = 1f / (Pitch * Pitch);
        for (int i = 0; i < n * n; i++)
        {
            BitConverter.TryWriteBytes(heights.AsSpan(i * 4), world.Height[i]);
            float total = blades[i];
            field[i * 4] = B(total * DensityScale / cells);
            if (total <= 1e-4f) continue;
            field[i * 4 + 1] = B(tall[i] / Math.Max(total - flower[i], 1e-4f));
            field[i * 4 + 2] = B(flower[i] / total);
            float tw = Math.Max(tall[i], 1e-4f);
            field[i * 4 + 3] = B(tallH[i] / tw * 0.5f);
            var tc = tallC[i] / tw;
            tallBytes[i * 4] = B(tc.X); tallBytes[i * 4 + 1] = B(tc.Y); tallBytes[i * 4 + 2] = B(tc.Z);
            var hc = headC[i] / Math.Max(flower[i], 1e-4f);
            headBytes[i * 4] = B(hc.X); headBytes[i * 4 + 1] = B(hc.Y); headBytes[i * 4 + 2] = B(hc.Z);
        }
        _heights = Image.CreateFromData(n, n, false, Image.Format.Rf, heights);
        _field = Image.CreateFromData(n, n, false, Image.Format.Rgba8, field);
        _tall = Image.CreateFromData(n, n, false, Image.Format.Rgba8, tallBytes);
        _head = Image.CreateFromData(n, n, false, Image.Format.Rgba8, headBytes);

        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://dev/gpu_grass/gpu_grass.gdshader") };
        var place = GD.Load<RDShaderFile>("res://dev/gpu_grass/gpu_grass_place.glsl");
        var fin = GD.Load<RDShaderFile>("res://dev/gpu_grass/gpu_grass_finalize.glsl");
        var scenario = GetWorld3D().Scenario;
        _meshHi = BladeMesh(far: false);
        _meshLo = BladeMesh(far: true);
        RenderingServer.CallOnRenderThread(Callable.From(() => RtInit(place, fin, scenario, _meshHi, _meshLo)));
    }

    static float[] Blur(float[] src, int n)
    {
        var dst = new float[src.Length];
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float s = 0; int c = 0;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx, zz = z + dz;
                        if (xx < 0 || zz < 0 || xx >= n || zz >= n) continue;
                        s += src[zz * n + xx]; c++;
                    }
                dst[z * n + x] = s / c;
            }
        return dst;
    }

    static System.Numerics.Vector3[] Blur(System.Numerics.Vector3[] src, int n)
    {
        var dst = new System.Numerics.Vector3[src.Length];
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                var s = System.Numerics.Vector3.Zero; int c = 0;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx, zz = z + dz;
                        if (xx < 0 || zz < 0 || xx >= n || zz >= n) continue;
                        s += src[zz * n + xx]; c++;
                    }
                dst[z * n + x] = s / c;
            }
        return dst;
    }

    /// <summary>A unit blade: UV.y 0 root .. 1 tip, x across (-0.5..0.5). Near: four pairs and a tip; far: one triangle.</summary>
    static ArrayMesh BladeMesh(bool far)
    {
        float[] ys = far ? new[] { 0f } : new[] { 0f, 0.3f, 0.6f, 0.85f };
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        foreach (var y in ys)
        {
            float half = 0.5f * (1f - y * 0.55f);
            verts.Add(new Vector3(-half, y, 0)); uvs.Add(new Vector2(0, y));
            verts.Add(new Vector3(half, y, 0)); uvs.Add(new Vector2(1, y));
        }
        verts.Add(new Vector3(0, 1, 0)); uvs.Add(new Vector2(0.5f, 1));
        var idx = new List<int>();
        for (int i = 0; i < ys.Length - 1; i++)
        {
            int a = i * 2;
            idx.AddRange(new[] { a, a + 1, a + 3, a, a + 3, a + 2 });
        }
        int t = (ys.Length - 1) * 2;
        idx.AddRange(new[] { t, t + 1, verts.Count - 1 });
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = Enumerable.Repeat(Vector3.Back, verts.Count).ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = Enumerable.Repeat(Colors.White, verts.Count).ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    Rid Texture(Image img, RenderingDevice.DataFormat format)
    {
        var tf = new RDTextureFormat
        {
            Width = (uint)img.GetWidth(), Height = (uint)img.GetHeight(), Format = format,
            UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanUpdateBit,
        };
        return _rd.TextureCreate(tf, new RDTextureView(), new Godot.Collections.Array<byte[]> { img.GetData() });
    }

    static RDUniform Uniform(RenderingDevice.UniformType type, int binding, params Rid[] ids)
    {
        var u = new RDUniform { UniformType = type, Binding = binding };
        foreach (var id in ids) u.AddId(id);
        return u;
    }

    void RtInit(RDShaderFile place, RDShaderFile fin, Rid scenario, ArrayMesh hi, ArrayMesh lo)
    {
        _rd = RenderingServer.GetRenderingDevice();
        if (_rd == null) { GD.PushError("[GpuGrass] no RenderingDevice"); return; }
        Rid Compile(RDShaderFile f)
        {
            var spirv = f.GetSpirV();
            if (!string.IsNullOrEmpty(spirv.CompileErrorCompute)) { GD.PushError("[GpuGrass] " + spirv.CompileErrorCompute); return default; }
            return _rd.ShaderCreateFromSpirV(spirv);
        }
        _placeShader = Compile(place);
        _finShader = Compile(fin);
        if (!_placeShader.IsValid || !_finShader.IsValid) return;
        _placePipe = _rd.ComputePipelineCreate(_placeShader);
        _finPipe = _rd.ComputePipelineCreate(_finShader);
        _params = _rd.StorageBufferCreate(ParamVec4 * 16);
        _counters = _rd.StorageBufferCreate(16, new byte[16]);
        _stats = _rd.StorageBufferCreate(16, new byte[16]);
        _sampler = _rd.SamplerCreate(new RDSamplerState
        {
            MinFilter = RenderingDevice.SamplerFilter.Linear, MagFilter = RenderingDevice.SamplerFilter.Linear,
            RepeatU = RenderingDevice.SamplerRepeatMode.ClampToEdge, RepeatV = RenderingDevice.SamplerRepeatMode.ClampToEdge,
        });
        _texHeights = Texture(_heights, RenderingDevice.DataFormat.R32Sfloat);
        _texField = Texture(_field, RenderingDevice.DataFormat.R8G8B8A8Unorm);
        _texTall = Texture(_tall, RenderingDevice.DataFormat.R8G8B8A8Unorm);
        _texHead = Texture(_head, RenderingDevice.DataFormat.R8G8B8A8Unorm);

        float size = _world.Size;
        var box = new Aabb(new Vector3(0, -50, 0), new Vector3(size, 200, size));
        int[] caps = { CapHi, CapLo };
        ArrayMesh[] meshes = { hi, lo };
        for (int i = 0; i < 2; i++)
        {
            // allocate with use_indirect THEN set the mesh: only set_mesh creates the command buffer
            _mm[i] = RenderingServer.MultimeshCreate();
            RenderingServer.MultimeshAllocateData(_mm[i], caps[i], RenderingServer.MultimeshTransformFormat.Transform3D, true, true, true);
            RenderingServer.MultimeshSetMesh(_mm[i], meshes[i].GetRid());
            RenderingServer.MultimeshSetCustomAabb(_mm[i], box);
            _inst[i] = RenderingServer.InstanceCreate2(_mm[i], scenario);
            RenderingServer.InstanceGeometrySetMaterialOverride(_inst[i], _material.GetRid());
            RenderingServer.InstanceGeometrySetCastShadowsSetting(_inst[i], RenderingServer.ShadowCastingSetting.Off);
            RenderingServer.InstanceSetLayerMask(_inst[i], Surface.FoliageInstancer.FoliageLayer);
            _dst[i] = RenderingServer.MultimeshGetBufferRdRid(_mm[i]);
            _cmd[i] = RenderingServer.MultimeshGetCommandBufferRdRid(_mm[i]);
            if (!_dst[i].IsValid || !_cmd[i].IsValid) { GD.PushError($"[GpuGrass] MultiMesh {i} has no GPU buffers"); return; }
        }

        var sampled = RenderingDevice.UniformType.SamplerWithTexture;
        var storage = RenderingDevice.UniformType.StorageBuffer;
        _placeSet = _rd.UniformSetCreate(new Godot.Collections.Array<RDUniform>
        {
            Uniform(storage, 0, _params), Uniform(sampled, 1, _sampler, _texHeights), Uniform(sampled, 2, _sampler, _texField),
            Uniform(sampled, 3, _sampler, _texTall), Uniform(sampled, 4, _sampler, _texHead), Uniform(storage, 5, _counters),
            Uniform(storage, 6, _dst[0]), Uniform(storage, 7, _dst[1]),
        }, _placeShader, 0);
        _finSet = _rd.UniformSetCreate(new Godot.Collections.Array<RDUniform>
        {
            Uniform(storage, 0, _counters), Uniform(storage, 1, _cmd[0]), Uniform(storage, 2, _cmd[1]), Uniform(storage, 3, _stats),
        }, _finShader, 0);
        _live = true;
    }

    public override void _Ready() => ProcessPriority = 1000; // after whatever moves the camera

    public override void _Process(double delta)
    {
        var cam = GetViewport().GetCamera3D();
        if (!_live || cam == null) return;
        // The field is a pure function of the camera, placed for a frustum widened by Slack: it stays valid until the
        // camera has moved, or turned at the edge of Radius, further than that. A still camera costs no compute at all.
        var view = cam.GlobalTransform;
        var lens = (cam.Fov, cam.Near, cam.Far, GetViewport().GetVisibleRect().Size);
        if (_placedView is { } last && lens == _placedLens)
        {
            float moved = view.Origin.DistanceTo(last.Origin);
            float turned = (last.Basis.Inverse() * view.Basis).GetRotationQuaternion().GetAngle();
            if (moved + turned * Radius <= Slack) return;
        }
        _placedView = view;
        _placedLens = lens;

        var c = view.Origin;
        var p = new float[ParamVec4 * 4];
        void Set(int v, float x, float y, float z, float w) { p[v * 4] = x; p[v * 4 + 1] = y; p[v * 4 + 2] = z; p[v * 4 + 3] = w; }
        Set(0, c.X, c.Y, c.Z, Pitch);
        var planes = cam.GetFrustum();
        // Godot's frustum planes face outward (n.p - d > 0 outside); the kernel keeps dot(n', p) + w >= -r
        for (int i = 0; i < 6; i++) Set(1 + i, -planes[i].Normal.X, -planes[i].Normal.Y, -planes[i].Normal.Z, planes[i].D + Slack);
        Set(7, Radius, EdgeFade, DMorph, DSwitch);
        Set(8, KLo, WidthExp, GrowM, TopDown);
        Set(9, KFar, Far.X, Far.Y, WidthCap);
        Set(10, _world.Samples, _world.SampleSpacing, CapHi, CapLo);
        Set(11, ClumpCell, ClumpPull, ShortRange, MathF.Cos(Mathf.DegToRad(MaxSlope)));
        Set(12, ShortHeight, FlowerHeight, BladeWidth, 0);
        Set(13, ShortColor.R, ShortColor.G, ShortColor.B, 0);
        var bytes = new byte[p.Length * 4];
        Buffer.BlockCopy(p, 0, bytes, 0, bytes.Length);

        // the tiles of 16 x 16 cells that the radius can reach, clipped to the map
        float tile = 16 * Pitch;
        int t0x = Math.Max(0, (int)MathF.Floor((c.X - Radius) / tile)), t0z = Math.Max(0, (int)MathF.Floor((c.Z - Radius) / tile));
        int t1x = Math.Min((int)MathF.Ceiling(_world.Size / tile), (int)MathF.Ceiling((c.X + Radius) / tile));
        int t1z = Math.Min((int)MathF.Ceiling(_world.Size / tile), (int)MathF.Ceiling((c.Z + Radius) / tile));
        if (t1x <= t0x || t1z <= t0z) return;
        var push = new byte[16];
        BitConverter.TryWriteBytes(push.AsSpan(0), t0x);
        BitConverter.TryWriteBytes(push.AsSpan(4), t0z);
        BitConverter.TryWriteBytes(push.AsSpan(8), t1x - t0x);
        BitConverter.TryWriteBytes(push.AsSpan(12), t1z - t0z);
        uint gx = (uint)(t1x - t0x), gz = (uint)(t1z - t0z);
        RenderingServer.CallOnRenderThread(Callable.From(() => RtFrame(bytes, push, gx, gz)));
    }

    void RtFrame(byte[] parameters, byte[] push, uint gx, uint gz)
    {
        _rd.BufferUpdate(_params, 0, (uint)parameters.Length, parameters);
        var fp = new byte[16];
        BitConverter.TryWriteBytes(fp.AsSpan(0), (uint)CapHi);
        BitConverter.TryWriteBytes(fp.AsSpan(4), (uint)CapLo);
        long cl = _rd.ComputeListBegin();
        _rd.ComputeListBindComputePipeline(cl, _placePipe);
        _rd.ComputeListBindUniformSet(cl, _placeSet, 0);
        _rd.ComputeListSetPushConstant(cl, push, (uint)push.Length);
        _rd.ComputeListDispatch(cl, gx, gz, 1);
        _rd.ComputeListAddBarrier(cl);
        _rd.ComputeListBindComputePipeline(cl, _finPipe);
        _rd.ComputeListBindUniformSet(cl, _finSet, 0);
        _rd.ComputeListSetPushConstant(cl, fp, (uint)fp.Length);
        _rd.ComputeListDispatch(cl, 1, 1, 1);
        _rd.ComputeListEnd();
    }

    /// <summary>Reads back last frame's counts (stalls the GPU: for tools only).</summary>
    public void ReadStats()
    {
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            if (!_live) return;
            var b = _rd.BufferGetData(_stats);
            Stats = (BitConverter.ToUInt32(b, 0), BitConverter.ToUInt32(b, 4), BitConverter.ToUInt32(b, 12));
        }));
    }

    public override void _ExitTree()
    {
        if (!_live) return;
        _live = false;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            // the uniform sets first: freeing a MultiMesh frees its buffers, and with them any set that uses them
            foreach (var r in new[] { _placeSet, _finSet, _texHeights, _texField, _texTall, _texHead, _sampler, _params, _counters, _stats, _placePipe, _finPipe, _placeShader, _finShader })
                if (r.IsValid) _rd.FreeRid(r);
            for (int i = 0; i < 2; i++) { RenderingServer.FreeRid(_inst[i]); RenderingServer.FreeRid(_mm[i]); }
        }));
    }
}
