using Godot;

namespace Terrain;

/// <summary>
/// The LOD meshes for each foliage mesh: the MeshInstance3D meshes of a res:// scene in order, or generated ones for
/// "procedural:*". Multi-part stand-ins are one surface coloured per vertex; grass clumps get three LODs.
/// </summary>
internal static partial class FoliageMeshes
{
    static readonly Color Bark = new(0.42f, 0.29f, 0.2f);
    static Shader _grassShader;
    static Shader _foliageShader, _foliageCutoutShader;

    /// <summary>Thinning distance scale when looking straight down (the shaders' top_down).</summary>
    public const float TopDown = 0.6f;

    /// <summary>
    /// The same for picking a mesh's distance versions (the shader's version_top_down): an orbit camera tilted up over
    /// the trees in front of it moves away from them, and this keeps them as detailed as they were.
    /// </summary>
    public const float VersionTopDown = 0.7f;

    public static bool IsClump(FoliageMeshDefinition def) => def.Scene is "procedural:grass" or "procedural:flowers";

    /// <summary>Where instances thin out, and where the last ones fade (true distance).</summary>
    public static (Vector2 thin, Vector2 fade) Thinning(FoliageMeshDefinition def)
    {
        var thin = def.Thin.Length >= 2 ? new Vector2(def.Thin[0], def.Thin[1])
            : new Vector2(def.Range * 0.3f, def.Range * 0.9f);
        var fade = def.ThinMin > 0 ? new Vector2(MathF.Max(thin.Y, def.Range * 0.8f), def.Range * 0.97f)
            : new Vector2(1e6f, 2e6f);
        return (thin, fade);
    }

    public static Vector2 BladeThinning(FoliageMeshDefinition def) =>
        def.BladeThin.Length >= 2 ? new Vector2(def.BladeThin[0], def.BladeThin[1])
            : new Vector2(def.LodDistance * 0.4f, def.Range * 0.3f);

    /// <summary>
    /// Distance where each LOD stops drawing: LOD i ends at LodDistance x 3^i, the last at Range. Clumps switch to
    /// their light mesh once blade thinning is complete even when looking straight down, plus the reach of a chunk
    /// (visibility ranges are measured to its centre), so the switch never shows.
    /// </summary>
    public static float[] LodEnds(FoliageMeshDefinition def, int count, float chunkReach = 23f)
    {
        var ends = new float[count];
        for (int i = 0; i < count; i++)
            ends[i] = i == count - 1 ? def.Range : MathF.Min(def.Range, def.LodDistance * MathF.Pow(3, i));
        if (IsClump(def) && count == 2) ends[0] = MathF.Min(def.Range, BladeThinning(def).Y / TopDown + chunkReach);
        // WHY: distance versions repeat per mesh of the scene; the instancer sets their overlapping ranges
        if (Windows(def) != null) Array.Fill(ends, def.Range);
        return ends;
    }

    /// <param name="versionScale">Scales the mesh's version distances (<see cref="Windows"/>).</param>
    public static List<Mesh> Lods(FoliageMeshDefinition def, IReadOnlyDictionary<string, string> colors = null,
        float versionScale = 1f)
    {
        if (!def.Scene.StartsWith("procedural:", StringComparison.Ordinal))
            return SceneMeshes(def, colors, versionScale);

        var color = Hex.ToColor(def.Color);
        var lods = new List<Mesh>();
        switch (def.Scene["procedural:".Length..])
        {
            case "grass":
            case "flowers":
                bool flowers = def.Scene.EndsWith("flowers", StringComparison.Ordinal);
                var material = GrassMaterial(def);
                // WHY: the shader thins blades and clumps by each clump's own distance, a smooth circle around the
                // camera; the light mesh holds exactly the blades still drawn once thinning is done, so swapping never
                // shows
                lods.Add(Clump(def, flowers, material, far: false));
                if (BladeThinning(def).Y / TopDown < def.Range) lods.Add(Clump(def, flowers, material, far: true));
                break;
            case "tree_round":
                lods.Add(Parts(
                    (new CylinderMesh { TopRadius = 0.18f, BottomRadius = 0.3f, Height = 3f, RadialSegments = 7 },
                        Bark, new Vector3(0, 1.5f, 0)),
                    (new SphereMesh { Radius = 1.7f, Height = 3f, RadialSegments = 10, Rings = 6 }, color,
                        new Vector3(0, 3.8f, 0)),
                    (new SphereMesh { Radius = 1.1f, Height = 2f, RadialSegments = 8, Rings = 5 },
                        color.Lightened(0.1f), new Vector3(0.7f, 4.6f, 0.3f))));
                break;
            case "tree_pine":
                lods.Add(Parts(
                    (new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.22f, Height = 2f, RadialSegments = 6 },
                        Bark, new Vector3(0, 1f, 0)),
                    (new CylinderMesh { TopRadius = 0f, BottomRadius = 1.5f, Height = 2.6f, RadialSegments = 8 },
                        color, new Vector3(0, 2.6f, 0)),
                    (new CylinderMesh { TopRadius = 0f, BottomRadius = 1.1f, Height = 2.2f, RadialSegments = 8 },
                        color.Lightened(0.08f), new Vector3(0, 3.9f, 0))));
                break;
            case "bush":
                lods.Add(Parts((new SphereMesh { Radius = 0.8f, Height = 1.1f, RadialSegments = 9, Rings = 5 }, color,
                    new Vector3(0, 0.4f, 0))));
                break;
            case "rock":
                var rock = new SphereMesh { Radius = 0.8f, Height = 1.1f, RadialSegments = 6, Rings = 3 };
                lods.Add(Merge((rock, color,
                    new Transform3D(Basis.Identity.Scaled(new Vector3(1.2f, 0.7f, 1f)), new Vector3(0, 0.15f, 0)))));
                break;
            default:
                GD.PushError($"[Terrain] unknown procedural mesh '{def.Scene}'");
                break;
        }

        return lods;
    }

    static List<Mesh> SceneMeshes(FoliageMeshDefinition def, IReadOnlyDictionary<string, string> colors,
        float versionScale)
    {
        var lods = new List<Mesh>();
        if (!ResourceLoader.Exists(def.Scene))
        {
            GD.PushError($"[Terrain] missing foliage scene {def.Scene}");
            return lods;
        }
        var root = GD.Load<PackedScene>(def.Scene).Instantiate();
        void Collect(Node n)
        {
            if (n is MeshInstance3D { Mesh: { } m })
            {
                if (colors is { Count: > 0 }) m = Recoloured(m, colors);
                if (def.Crown > 0) m = WithCrown(def, m);
                if (Windows(def, versionScale) is { } windows)
                {
                    // WHY: versions of the same mesh by camera distance: the full model, a light one (fewer, bigger
                    // cards), and the light one with its cards solid. Each draws only the instances inside its band
                    // (the shader collapses the others), so the switch is per instance, not per chunk. the light
                    // version keeps a third of the wood; the solid one, only ever seen from far off, the coarsest
                    var light = FarVersion(def, m, woodShare: 0.3f);
                    var far = windows.Length > 2 ? FarVersion(def, m, woodShare: 0f) : light;
                    for (int i = 0; i < windows.Length; i++)
                        lods.Add(i == 0 ? WithWind(def, WithCards(def, m), windows[i], solid: false,
                            morphTo: windows[0].Y)
                                        : WithWind(def, i == 2 ? far : light, windows[i], solid: i == 2));
                }
                else lods.Add(def.Wind > 0 || def.Fade ? WithWind(def, m, new Vector2(0, 1e9f), solid: false) : m);
            }
            foreach (var c in n.GetChildren()) Collect(c);
        }
        Collect(root);
        root.Free();
        return lods;
    }

    /// <summary>A copy of the mesh whose surfaces take the scheme's colour for their material's name.</summary>
    static Mesh Recoloured(Mesh source, IReadOnlyDictionary<string, string> colors)
    {
        var mesh = (Mesh)source.Duplicate();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            if (source.SurfaceGetMaterial(s) is BaseMaterial3D src
                && colors.TryGetValue(src.ResourceName ?? "", out var hex))
            {
                var m = (BaseMaterial3D)src.Duplicate();
                m.AlbedoColor = Hex.ToColor(hex);
                mesh.SurfaceSetMaterial(s, m);
            }
        return mesh;
    }

    /// <summary>
    /// Shadow proxies for a mesh with <see cref="FoliageMeshDefinition.BakedShadow"/>: a squashed sphere for the
    /// canopy, measured from the leaf surfaces' bounds (or given as "canopy"), and a thin one for the trunk when the
    /// model has bark. Empty for meshes that keep realtime shadows.
    /// </summary>
    public static ShadowProxy[] Proxies(FoliageMeshDefinition def)
    {
        if (!def.BakedShadow) return [];
        var proxies = new List<ShadowProxy>();
        var leaves = new List<Vector3>();
        float barkHeight = 0;
        if (!def.Scene.StartsWith("procedural:", StringComparison.Ordinal) && ResourceLoader.Exists(def.Scene))
        {
            var root = GD.Load<PackedScene>(def.Scene).Instantiate();
            void Collect(Node n)
            {
                if (n is MeshInstance3D { Mesh: { } m })
                    for (int s = 0; s < m.GetSurfaceCount(); s++)
                    {
                        var verts = m.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                        if (IsLeaf(m.SurfaceGetMaterial(s) as BaseMaterial3D)) leaves.AddRange(verts);
                        else foreach (var v in verts) barkHeight = MathF.Max(barkHeight, v.Y);
                    }
                foreach (var c in n.GetChildren()) Collect(c);
            }
            Collect(root);
            root.Free();
        }

        float density = def.ShadowDensity;
        if (def.Canopy.Length >= 3)
            proxies.Add(new ShadowProxy(new System.Numerics.Vector3(0, def.Canopy[2], 0),
                new System.Numerics.Vector3(def.Canopy[0], def.Canopy[1], def.Canopy[0]), density, def.Dapple));
        else if (leaves.Count > 0)
            // WHY: fitted to where the leaves are, not their bounds: a few lobes give the shadow the canopy's outline
            proxies.AddRange(CanopyFit.Lobes(leaves.ConvertAll(v => new System.Numerics.Vector3(v.X, v.Y, v.Z)),
                def.Lobes, density, def.Dapple));
        if (barkHeight > 0 && proxies.Count > 0)
        {
            // WHY: trunk: from the ground up to the lowest lobe's middle, as thick as a few percent of the tree is tall
            float top = proxies.Min(p => p.Centre.Y);
            float radius = MathF.Max(0.12f, barkHeight * 0.03f);
            if (top > 0.4f) proxies.Add(new ShadowProxy(new System.Numerics.Vector3(0, top * 0.5f, 0),
                new System.Numerics.Vector3(radius, top * 0.5f, radius), 6f));
        }
        return proxies.ToArray();
    }
}
