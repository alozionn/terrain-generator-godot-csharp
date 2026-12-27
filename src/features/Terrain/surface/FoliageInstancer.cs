using Godot;

namespace Terrain;

/// <summary>
/// Draws placed foliage: per mesh, per square chunk, one MultiMeshInstance3D for each LOD, each limited to its
/// distance band with Godot's visibility ranges. Chunks keep culling coarse but cheap; the grass shader's own
/// per-blade and per-clump thinning hides where a chunk switches.
/// </summary>
internal sealed class FoliageInstancer
{
    /// <summary>Render layer bit for foliage (layer 2), so decals limited to layer 1 skip it.</summary>
    public const uint FoliageLayer = 2;

    readonly Node3D _parent;
    readonly Dictionary<string, (FoliageMeshDefinition def, List<Mesh> lods, float[] ends)> _meshes = [];
    Node3D _root;
    float _versionScale = 1f;

    public FoliageInstancer(Node3D parent) => _parent = parent;

    /// <summary>
    /// Chunk side in metres for short-range ground cover; long-range meshes (trees, rocks) use
    /// <see cref="FarChunkSize"/>.
    /// </summary>
    public float ChunkSize { get; set; } = 32f;
    /// <summary>
    /// Chunk side for meshes drawn beyond <see cref="FarRange"/>: they cull rarely, so bigger chunks mean fewer draw
    /// calls.
    /// </summary>
    public float FarChunkSize { get; set; } = 64f;
    public float FarRange { get; set; } = 200f;
    /// <summary>
    /// A mesh (not a clump) with fewer instances per chunk than this doubles its chunk size, up to
    /// <see cref="MaxChunkSize"/>.
    /// </summary>
    public int MinChunkInstances { get; set; } = 16;
    public float MaxChunkSize { get; set; } = 256f;

    public int MultiMeshCount { get; private set; }

    readonly Dictionary<string, ShadowProxy[]> _proxies = [];
    /// <summary>Baked-shadow proxies per mesh id, for meshes that cast a baked shadow.</summary>
    public IReadOnlyDictionary<string, ShadowProxy[]> Proxies => _proxies;

    /// <param name="versionScale">Scales the meshes' version distances (<see cref="Terrain.VersionScale"/>).</param>
    public void LoadMeshes(FoliageMeshSetDefinition set, float versionScale)
    {
        _meshes.Clear();
        _versionScale = versionScale;
        _proxies.Clear();
        foreach (var def in set.Meshes)
        {
            var lods = FoliageMeshes.Lods(def, set.ColorSchemes.GetValueOrDefault(def.Colors), versionScale);
            if (lods.Count > 0) _meshes[def.Id] =
                (def, lods, FoliageMeshes.LodEnds(def, lods.Count, ChunkSize * 0.71f));
            if (FoliageMeshes.Proxies(def) is { Length: > 0 } proxies) _proxies[def.Id] = proxies;
        }
    }

    /// <summary>A foliage mesh as the instances draw it (full detail, coloured, swaying), or null.</summary>
    public Mesh Mesh(string id) => _meshes.TryGetValue(id, out var mesh) ? mesh.lods[0] : null;

    public void Build(FoliageResult foliage, string[] hidden = null, ICollection<string> replaced = null)
    {
        _root?.QueueFree();
        _root = new Node3D { Name = "Foliage" };
        _parent.AddChild(_root);
        MultiMeshCount = 0;

        foreach (var (meshId, list) in foliage.ByMesh)
        {
            if (list.Count == 0 || replaced?.Contains(meshId) == true) continue;
            if (hidden != null && Array.Exists(hidden, meshId.StartsWith)) continue;
            if (!_meshes.TryGetValue(meshId, out var mesh))
            {
                GD.PushError($"[Terrain] foliage mesh '{meshId}' is not in meshes.json");
                continue;
            }

            // WHY: clumps stay on small chunks: their LOD switch distance allows for exactly that chunk reach
            // meshes with a light version stay on small chunks too: a chunk can only skip its full or its light version
            // when all of it is on one side of the switch distance
            var windows = FoliageMeshes.Windows(mesh.def, _versionScale);
            bool split = windows != null;
            bool plain = mesh.def.Wind <= 0 && !mesh.def.Fade && !FoliageMeshes.IsClump(mesh.def);
            float chunk = mesh.def.Range >= FarRange && !FoliageMeshes.IsClump(mesh.def) && !split ? FarChunkSize
                : ChunkSize;
            var chunks = Chunks(list, chunk);
            // WHY: a sparse mesh takes bigger chunks until they hold a few instances each: a handful of draws, not one
            // per chunk it touches (clumps keep theirs, as above)
            while (!FoliageMeshes.IsClump(mesh.def) && !split && chunk < MaxChunkSize
                && list.Count < MinChunkInstances * chunks.Count)
                chunks = Chunks(list, chunk *= 2);

            // WHY: baked shadows replace realtime ones: steady, soft, and no leaf cards in the shadow pass
            var shadows = mesh.def.CastShadows && !mesh.def.BakedShadow ? GeometryInstance3D.ShadowCastingSetting.On
                : GeometryInstance3D.ShadowCastingSetting.Off;
            // WHY: the farther a distance version draws, the bigger its chunks: from a board camera the far ones are the only
            // ones drawn, and there every chunk is a draw call that culls nothing
            float[] sizes = split ? [ChunkSize, ChunkSize, FarChunkSize, MaxChunkSize] : [chunk];
            foreach (float size in sizes.Distinct())
            foreach (var instances in (size == chunk ? chunks : Chunks(list, size)).Values)
            {
                var buffer = InstanceBuffer(instances);
                for (int lod = 0; lod < mesh.lods.Count; lod++)
                {
                    if (split && sizes[lod % windows.Length] != size) continue;
                    var mm = new MultiMesh
                    {
                        TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                        UseColors = true,
                        Mesh = mesh.lods[lod],
                        InstanceCount = instances.Count,
                    };
                    mm.Buffer = buffer;
                    bool fades = plain && lod == mesh.lods.Count - 1;
                    float begin = lod == 0 ? 0 : mesh.ends[lod - 1];
                    // WHY: the last LOD is padded by half a chunk diagonal: the range is measured to the chunk's
                    // centre, and must not cut instances that are still within reach of the camera
                    float end = mesh.ends[lod] + (lod == mesh.lods.Count - 1 ? chunk * 0.71f : 0f);
                    if (split)
                    {
                        // WHY: distance versions of one mesh: the shader picks per instance, so a chunk only skips a
                        // version when none of its instances can be inside that version's band. A version that draws
                        // still runs its vertices for the instances it collapses, so the reach is this chunk's own.
                        var window = windows[lod % windows.Length];
                        float reach = Reach(instances);
                        // WHY: the band is in the shader's shortened distance (VersionTopDown): looking down, an
                        // instance in it can be up to 1/VersionTopDown times as far in true distance, which is what
                        // ranges use
                        begin = MathF.Max(0, window.X - reach);
                        end = window.Y > 1e8f ? mesh.def.Range + MaxChunkSize * 0.71f
                            : window.Y / FoliageMeshes.VersionTopDown + reach;
                    }
                    _root.AddChild(new MultiMeshInstance3D
                    {
                        Multimesh = mm,
                        Layers = FoliageLayer,
                        CastShadow = shadows,
                        VisibilityRangeBegin = begin,
                        VisibilityRangeEnd = end,
                        // WHY: foliage.gdshader brings its own instances in; what keeps its imported material (rocks,
                        // dead trees) fades by chunk instead
                        VisibilityRangeEndMargin = fades ? mesh.def.Range * 0.1f : 0f,
                        VisibilityRangeFadeMode = fades ? GeometryInstance3D.VisibilityRangeFadeModeEnum.Self
                            : GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                    });
                    MultiMeshCount++;
                }
            }
        }
    }

    /// <summary>
    /// How far a chunk's instances can be from the point Godot measures its visibility range to (the centre of its
    /// bounds): the farthest instance from the middle of their footprint, plus a margin for the models' own height.
    /// </summary>
    static float Reach(List<FoliageInstance> instances)
    {
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (var f in instances)
        {
            minX = MathF.Min(minX, f.X); maxX = MathF.Max(maxX, f.X);
            minZ = MathF.Min(minZ, f.Z); maxZ = MathF.Max(maxZ, f.Z);
        }
        return 0.5f * MathF.Sqrt((maxX - minX) * (maxX - minX) + (maxZ - minZ) * (maxZ - minZ)) + 8f;
    }

    static Dictionary<(int, int), List<FoliageInstance>> Chunks(List<FoliageInstance> list, float chunk)
    {
        var chunks = new Dictionary<(int, int), List<FoliageInstance>>();
        foreach (var f in list)
        {
            var key = ((int)MathF.Floor(f.X / chunk), (int)MathF.Floor(f.Z / chunk));
            if (!chunks.TryGetValue(key, out var c)) chunks[key] = c = [];
            c.Add(f);
        }
        return chunks;
    }

    /// <summary>
    /// The instances in MultiMesh.Buffer's layout, set once per chunk for all its LODs: a row-major 3x4 transform, then
    /// RGBA.
    /// </summary>
    static float[] InstanceBuffer(List<FoliageInstance> instances)
    {
        var b = new float[instances.Count * 16];
        for (int i = 0; i < instances.Count; i++)
        {
            var f = instances[i];
            var basis = (Basis.FromEuler(new Vector3(f.TiltX, 0, f.TiltZ))
                * new Basis(Vector3.Up, f.Yaw)).Scaled(Vector3.One * f.Scale);
            int o = i * 16;
            b[o] = basis.X.X; b[o + 1] = basis.Y.X; b[o + 2] = basis.Z.X; b[o + 3] = f.X;
            b[o + 4] = basis.X.Y; b[o + 5] = basis.Y.Y; b[o + 6] = basis.Z.Y; b[o + 7] = f.Y;
            b[o + 8] = basis.X.Z; b[o + 9] = basis.Y.Z; b[o + 10] = basis.Z.Z; b[o + 11] = f.Z;
            b[o + 12] = f.Tint; b[o + 13] = f.Tint; b[o + 14] = f.Tint; b[o + 15] = 1f;
        }
        return b;
    }
}
