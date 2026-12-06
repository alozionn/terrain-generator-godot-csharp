using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Terrain.Core.Foliage;
using Terrain.Core.Generation;
using Terrain.Core.Level;
using Terrain.Core.Shadows;

namespace Terrain.Surface;

/// <summary>
/// The LOD meshes for each foliage mesh: the MeshInstance3D meshes of a res:// scene in order, or generated ones for
/// "procedural:*". Multi-part stand-ins are one surface coloured per vertex; grass clumps get three LODs.
/// </summary>
internal static class FoliageMeshes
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
        var thin = def.Thin.Length >= 2 ? new Vector2(def.Thin[0], def.Thin[1]) : new Vector2(def.Range * 0.3f, def.Range * 0.9f);
        var fade = def.ThinMin > 0 ? new Vector2(MathF.Max(thin.Y, def.Range * 0.8f), def.Range * 0.97f) : new Vector2(1e6f, 2e6f);
        return (thin, fade);
    }

    public static Vector2 BladeThinning(FoliageMeshDefinition def) =>
        def.BladeThin.Length >= 2 ? new Vector2(def.BladeThin[0], def.BladeThin[1]) : new Vector2(def.LodDistance * 0.4f, def.Range * 0.3f);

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
        // distance versions repeat per mesh of the scene; the instancer sets their overlapping ranges
        if (Windows(def) != null) Array.Fill(ends, def.Range);
        return ends;
    }

    public static List<Mesh> Lods(FoliageMeshDefinition def, IReadOnlyDictionary<string, string> colors = null)
    {
        if (!def.Scene.StartsWith("procedural:")) return SceneMeshes(def, colors);

        var color = Hex.ToColor(def.Color);
        var lods = new List<Mesh>();
        switch (def.Scene["procedural:".Length..])
        {
            case "grass":
            case "flowers":
                bool flowers = def.Scene.EndsWith("flowers");
                var material = GrassMaterial(def);
                // the shader thins blades and clumps by each clump's own distance, a smooth circle around the camera;
                // the light mesh holds exactly the blades still drawn once thinning is done, so swapping never shows
                lods.Add(Clump(def, flowers, material, far: false));
                if (BladeThinning(def).Y / TopDown < def.Range) lods.Add(Clump(def, flowers, material, far: true));
                break;
            case "tree_round":
                lods.Add(Parts(
                    (new CylinderMesh { TopRadius = 0.18f, BottomRadius = 0.3f, Height = 3f, RadialSegments = 7 }, Bark, new Vector3(0, 1.5f, 0)),
                    (new SphereMesh { Radius = 1.7f, Height = 3f, RadialSegments = 10, Rings = 6 }, color, new Vector3(0, 3.8f, 0)),
                    (new SphereMesh { Radius = 1.1f, Height = 2f, RadialSegments = 8, Rings = 5 }, color.Lightened(0.1f), new Vector3(0.7f, 4.6f, 0.3f))));
                break;
            case "tree_pine":
                lods.Add(Parts(
                    (new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.22f, Height = 2f, RadialSegments = 6 }, Bark, new Vector3(0, 1f, 0)),
                    (new CylinderMesh { TopRadius = 0f, BottomRadius = 1.5f, Height = 2.6f, RadialSegments = 8 }, color, new Vector3(0, 2.6f, 0)),
                    (new CylinderMesh { TopRadius = 0f, BottomRadius = 1.1f, Height = 2.2f, RadialSegments = 8 }, color.Lightened(0.08f), new Vector3(0, 3.9f, 0))));
                break;
            case "bush":
                lods.Add(Parts((new SphereMesh { Radius = 0.8f, Height = 1.1f, RadialSegments = 9, Rings = 5 }, color, new Vector3(0, 0.4f, 0))));
                break;
            case "rock":
                var rock = new SphereMesh { Radius = 0.8f, Height = 1.1f, RadialSegments = 6, Rings = 3 };
                lods.Add(Merge((rock, color, new Transform3D(Basis.Identity.Scaled(new Vector3(1.2f, 0.7f, 1f)), new Vector3(0, 0.15f, 0)))));
                break;
            default:
                GD.PushError($"[Terrain] unknown procedural mesh '{def.Scene}'");
                break;
        }

        return lods;
    }

    static List<Mesh> SceneMeshes(FoliageMeshDefinition def, IReadOnlyDictionary<string, string> colors)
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
                if (Windows(def) is { } windows)
                {
                    // versions of the same mesh by camera distance: the full model, a light one (fewer, bigger cards),
                    // and the light one with its cards solid. Each draws only the instances inside its band (the
                    // shader collapses the others), so the switch is per instance, not per chunk.
                    // the light version keeps a third of the wood; the solid one, only ever seen from far off, the coarsest
                    var light = FarVersion(def, m, woodShare: 0.3f);
                    var far = windows.Length > 2 ? FarVersion(def, m, woodShare: 0f) : light;
                    for (int i = 0; i < windows.Length; i++)
                        lods.Add(i == 0 ? WithWind(def, WithCards(def, m), windows[i], solid: false, morphTo: windows[0].Y)
                                        : WithWind(def, i == 2 ? far : light, windows[i], solid: i == 2));
                }
                else lods.Add(def.Wind > 0 || def.Fade ? WithWind(def, m) : m);
            }
            foreach (var c in n.GetChildren()) Collect(c);
        }
        Collect(root);
        root.Free();
        return lods;
    }

    /// <summary>
    /// The camera distance bands [from, to) of a mesh's versions (<see cref="FoliageMeshDefinition.LightBeyond"/>,
    /// <see cref="FoliageMeshDefinition.SolidBeyond"/>): full, light, and light with solid cards. Null for a mesh
    /// that draws one version at every distance.
    /// </summary>
    public static Vector2[] Windows(FoliageMeshDefinition def)
    {
        if (def.LightBeyond <= 0 || IsClump(def) || def.Scene.StartsWith("procedural:") || !(def.Wind > 0 || def.Fade)) return null;
        float light = def.LightBeyond * VersionScale, solid = def.SolidBeyond * VersionScale;
        return def.SolidBeyond > def.LightBeyond
            ? new[] { new Vector2(0, light), new Vector2(light, solid), new Vector2(solid, 1e9f) }
            : new[] { new Vector2(0, light), new Vector2(light, 1e9f) };
    }

    /// <summary>
    /// Scales every mesh's version distances (lightBeyond, solidBeyond); read when meshes load, so a change takes a
    /// level reload. The demo panel sets it, to compare switch distances in motion; large values keep full detail.
    /// </summary>
    public static float VersionScale { get; set; } = 1f;

    /// <summary>
    /// The light mesh drawn past <see cref="FoliageMeshDefinition.LightBeyond"/>. Leaf surfaces keep a share of their
    /// cards (<see cref="FoliageMeshDefinition.FarCards"/>), each grown about its own centre so the canopy stays as
    /// full. Wood takes the coarsest of the LODs Godot made on import.
    /// Materials carry over, so <see cref="WithWind(FoliageMeshDefinition, Mesh, Vector2, bool)"/> treats it like the source.
    /// </summary>
    static Mesh FarVersion(FoliageMeshDefinition def, Mesh source, float woodShare)
    {
        var far = new ArrayMesh();
        for (int s = 0; s < source.GetSurfaceCount(); s++)
        {
            var arrays = source.SurfaceGetArrays(s);
            var material = source.SurfaceGetMaterial(s);
            var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var indices = arrays[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil
                ? Enumerable.Range(0, verts.Length).ToArray() : arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            float grow = 1f;
            if (IsLeaf(material as BaseMaterial3D) && def.FarCards < 1f)
            {
                var (centres, keptCard, cardGrow) = Cards(def, verts, indices, s);
                grow = cardGrow;
                for (int v = 0; v < verts.Length; v++) verts[v] = centres[v] + (verts[v] - centres[v]) * grow;
                var kept = new List<int>(indices.Length);
                for (int i = 0; i + 2 < indices.Length; i += 3)
                    if (keptCard[indices[i]]) { kept.Add(indices[i]); kept.Add(indices[i + 1]); kept.Add(indices[i + 2]); }
                indices = kept.ToArray();
                arrays[(int)Mesh.ArrayType.Vertex] = verts;
            }
            else
            {
                // the coarsest import LOD that keeps woodShare of the wood: close up, coarser ones turn a trunk into a cone (the server
                // keeps each LOD's index bytes)
                int full = indices.Length;
                var surface = RenderingServer.MeshGetSurface(source.GetRid(), s);
                if (surface.TryGetValue("lods", out var lods))
                    foreach (var entry in lods.AsGodotArray())
                    {
                        var bytes = entry.AsGodotDictionary()["index_data"].AsByteArray();
                        int width = verts.Length <= 65535 ? 2 : 4;
                        var lod = new int[bytes.Length / width];
                        for (int i = 0; i < lod.Length; i++)
                            lod[i] = width == 2 ? BitConverter.ToUInt16(bytes, i * 2) : (int)BitConverter.ToUInt32(bytes, i * 4);
                        if (lod.Length >= Math.Max(90, full * woodShare) && lod.Length < indices.Length) indices = lod;
                    }
            }
            if (indices.Length == 0) continue;
            arrays[(int)Mesh.ArrayType.Index] = indices;
            far.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            far.SurfaceSetMaterial(far.GetSurfaceCount() - 1, material);
        }
        return far;
    }

    /// <summary>
    /// A leaf surface's cards (its connected pieces): each vertex's card centre, whether the light version keeps that
    /// card, and how much the kept cards grow there to cover for the dropped ones. The light version and the full one's
    /// morph toward it (<see cref="WithCards"/>) both use this, so they meet exactly.
    /// </summary>
    static (Vector3[] centre, bool[] kept, float grow) Cards(FoliageMeshDefinition def, Vector3[] verts, int[] indices, int surface)
    {
        var parent = Enumerable.Range(0, verts.Length).ToArray();
        int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            int a = Find(indices[i]);
            parent[Find(indices[i + 1])] = a;
            parent[Find(indices[i + 2])] = a;
        }
        var sum = new Dictionary<int, (Vector3 total, int n)>();
        for (int v = 0; v < verts.Length; v++)
        {
            int r = Find(v);
            var (total, n) = sum.GetValueOrDefault(r);
            sum[r] = (total + verts[v], n + 1);
        }
        uint seed = Seeds.Derive(7, def.Scene);
        var centre = new Vector3[verts.Length];
        var kept = new bool[verts.Length];
        for (int v = 0; v < verts.Length; v++)
        {
            int r = Find(v);
            var (total, n) = sum[r];
            centre[v] = total / n;
            kept[v] = (Seeds.Hash(r, surface, seed) >> 8) / 16777216f < def.FarCards;
        }
        return (centre, kept, CardGrow(def));
    }

    /// <summary>How much the light version's kept cards grow, so a share of the cards covers as much.</summary>
    static float CardGrow(FoliageMeshDefinition def) => 0.9f / MathF.Sqrt(MathF.Max(def.FarCards, 0.05f));

    /// <summary>
    /// The full version of a mesh with light distance versions: its leaf surfaces carry each card's centre and whether
    /// the light version keeps it (CUSTOM0), so over the last metres before the switch the shader shrinks the dropped
    /// cards away and grows the kept ones to the light version's size, and the switch itself shows nothing.
    /// </summary>
    static Mesh WithCards(FoliageMeshDefinition def, Mesh source)
    {
        var mesh = new ArrayMesh();
        for (int s = 0; s < source.GetSurfaceCount(); s++)
        {
            var arrays = source.SurfaceGetArrays(s);
            var material = source.SurfaceGetMaterial(s);
            ulong format = (ulong)(Mesh.ArrayFormat)0;
            if (IsLeaf(material as BaseMaterial3D) && def.FarCards < 1f)
            {
                var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var indices = arrays[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil
                    ? Enumerable.Range(0, verts.Length).ToArray() : arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
                var (centre, kept, _) = Cards(def, verts, indices, s);
                var custom = new float[verts.Length * 4];
                for (int v = 0; v < verts.Length; v++)
                {
                    custom[v * 4] = centre[v].X; custom[v * 4 + 1] = centre[v].Y; custom[v * 4 + 2] = centre[v].Z;
                    custom[v * 4 + 3] = kept[v] ? 1f : 0f;
                }
                arrays[(int)Mesh.ArrayType.Custom0] = custom;
                format = (ulong)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift;
            }
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, (Mesh.ArrayFormat)format);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }
        return mesh;
    }

    /// <summary>A copy of the mesh whose surfaces take the scheme's colour for their material's name.</summary>
    static Mesh Recoloured(Mesh source, IReadOnlyDictionary<string, string> colors)
    {
        var mesh = (Mesh)source.Duplicate();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            if (source.SurfaceGetMaterial(s) is BaseMaterial3D src && colors.TryGetValue(src.ResourceName ?? "", out var hex))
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
        if (!def.BakedShadow) return Array.Empty<ShadowProxy>();
        var proxies = new List<ShadowProxy>();
        var leaves = new List<Vector3>();
        float barkHeight = 0;
        if (!def.Scene.StartsWith("procedural:") && ResourceLoader.Exists(def.Scene))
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
            proxies.Add(new ShadowProxy(new System.Numerics.Vector3(0, def.Canopy[2], 0), new System.Numerics.Vector3(def.Canopy[0], def.Canopy[1], def.Canopy[0]), density, def.Dapple));
        else if (leaves.Count > 0)
            // fitted to where the leaves are, not their bounds: a few lobes give the shadow the canopy's outline
            proxies.AddRange(CanopyFit.Lobes(leaves.ConvertAll(v => new System.Numerics.Vector3(v.X, v.Y, v.Z)), def.Lobes, density, def.Dapple));
        if (barkHeight > 0 && proxies.Count > 0)
        {
            // trunk: from the ground up to the lowest lobe's middle, as thick as a few percent of the tree is tall
            float top = proxies.Min(p => p.Centre.Y);
            float radius = MathF.Max(0.12f, barkHeight * 0.03f);
            if (top > 0.4f) proxies.Add(new ShadowProxy(new System.Numerics.Vector3(0, top * 0.5f, 0), new System.Numerics.Vector3(radius, top * 0.5f, radius), 6f));
        }
        return proxies.ToArray();
    }

    static bool IsLeaf(BaseMaterial3D src)
    {
        string name = (src?.ResourceName ?? "").ToLowerInvariant();
        bool cutout = src?.Transparency is BaseMaterial3D.TransparencyEnum.AlphaScissor or BaseMaterial3D.TransparencyEnum.Alpha;
        // the pack cuts out its bark too (alpha mask on Bark_*), so wood is recognised by name before the cut-out test
        if (name.Contains("bark") || name.Contains("trunk") || name.Contains("wood")) return false;
        return cutout || name.Contains("lea") || name.Contains("grass") || name.Contains("flower");
    }

    /// <summary>
    /// A copy of an imported mesh whose surfaces use foliage.gdshader (foliage_cutout.gdshader where the imported material
    /// cuts out), carrying over each material's texture, colour, alpha cut-out and normal map. Leaf surfaces (cut-out, or
    /// named leaf, leaves, grass or flower) also flutter and get soft canopy normals; bark only sways.
    /// </summary>
    static Mesh WithWind(FoliageMeshDefinition def, Mesh source) => WithWind(def, source, new Vector2(0, 1e9f), solid: false);

    /// <summary>
    /// <paramref name="window"/> is the camera distance band [from, to) in which instances draw; <paramref name="solid"/>
    /// puts cut-out surfaces on the opaque shader.
    /// </summary>
    static Mesh WithWind(FoliageMeshDefinition def, Mesh source, Vector2 window, bool solid, float morphTo = 0)
    {
        _foliageShader ??= GD.Load<Shader>("res://terrain/surface/foliage.gdshader");
        _foliageCutoutShader ??= GD.Load<Shader>("res://terrain/surface/foliage_cutout.gdshader");
        var mesh = (Mesh)source.Duplicate();
        float height = MathF.Max(0.1f, source.GetAabb().End.Y);
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var src = source.SurfaceGetMaterial(s) as BaseMaterial3D;
            string name = (src?.ResourceName ?? "").ToLowerInvariant();
            bool cutout = src?.Transparency is BaseMaterial3D.TransparencyEnum.AlphaScissor or BaseMaterial3D.TransparencyEnum.Alpha;
            bool leaf = IsLeaf(src);
            // the pack flags its bark as cut-out though trunks are solid; meshes tuned for cost (lightBeyond) draw wood
            // without the alpha test, which is paid for every overlapping layer in the depth prepass
            if (def.LightBeyond > 0 && !leaf) cutout = false;
            // opaque surfaces (the Kenney models) stay off the alpha-clip path
            var m = new ShaderMaterial { Shader = cutout && !solid ? _foliageCutoutShader : _foliageShader };
            m.SetShaderParameter("draw_window", window);
            m.SetShaderParameter("version_top_down", VersionTopDown);
            // the full version's cards morph into the light version's over the last metres before it takes over
            if (morphTo > 0 && leaf) m.SetShaderParameter("card_morph", new Vector3(morphTo * 0.7f, morphTo, CardGrow(def)));
            if (src != null)
            {
                m.SetShaderParameter("albedo_texture", src.AlbedoTexture);
                m.SetShaderParameter("albedo_color", src.AlbedoColor);
                if (cutout && !solid) m.SetShaderParameter("alpha_cut", MathF.Max(0.05f, src.AlphaScissorThreshold));
                m.SetShaderParameter("use_normal_map", src.NormalEnabled && src.NormalTexture != null);
                m.SetShaderParameter("normal_texture", src.NormalTexture);
            }
            // stiff models (trees) keep the trunk nearly still; leaves give a little more than the wood they hang on
            m.SetShaderParameter("sway", def.Wind * (1f - def.Stiffness * (leaf ? 0.6f : 1f)));
            m.SetShaderParameter("model_height", height);
            m.SetShaderParameter("flutter", leaf ? def.Wind * 0.12f : 0f);
            // stiff (tree-sized) models sway at about half the speed of grass
            m.SetShaderParameter("sway_speed", 1f - 0.55f * def.Stiffness);
            m.SetShaderParameter("leaf_normals", leaf ? def.LeafNormals : 0f);
            m.SetShaderParameter("canopy_height", height * 0.6f);
            if (def.Recolor.Length == 2 && (name.Contains("lea") || name.Contains("grass")))
            {
                m.SetShaderParameter("recolor", true);
                m.SetShaderParameter("root_color", Hex.ToColor(def.Recolor[0]));
                m.SetShaderParameter("tip_color", Hex.ToColor(def.Recolor[1]));
            }
            if (def.Fade) SetThinning(m, def);
            // things that cast a baked shadow stand above it; ground cover sits in it
            m.SetShaderParameter("receive_bake", def.ReceiveBake && !def.BakedShadow);
            // without realtime shadows a canopy would be lit evenly through; darken its inside and underside instead
            m.SetShaderParameter("canopy_ao", def.BakedShadow && leaf ? 0.2f : 0f);
            mesh.SurfaceSetMaterial(s, m);
        }
        return mesh;
    }

    /// <summary>
    /// A clump of curved, tapering blades. UV.y is height along the blade, UV.x marks flower heads (2), UV2 is the
    /// vertex's sideways offset from the blade's centre line (so the shader can widen blades), vertex colour gives each
    /// blade its own brightness and, in alpha, its distance cut-off. Blades lean outward from the clump centre.
    /// The far mesh keeps only the blades that survive thinning, with two segments instead of three.
    /// </summary>
    static ArrayMesh Clump(FoliageMeshDefinition def, bool flowers, Material material, bool far)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        uint seed = Seeds.Derive(1, def.Id + def.Blades);
        float Rand(int i, int k) => (Seeds.Hash(i, k, seed) >> 8) / 16777216f;
        int segs = far ? 2 : 3;

        for (int b = 0; b < def.Blades; b++)
        {
            float cutoff = Rand(b, 9);
            if (far && cutoff >= def.BladeMin) continue;
            float r = def.Radius * MathF.Sqrt(Rand(b, 0)), a = Rand(b, 1) * MathF.Tau;
            var basePos = new Vector3(MathF.Cos(a) * r, 0, MathF.Sin(a) * r);
            float h = Mathf.Lerp(def.BladeHeight[0], def.BladeHeight[^1], Rand(b, 2));
            float facing = Rand(b, 3) * MathF.Tau;
            var side = new Vector3(MathF.Cos(facing), 0, MathF.Sin(facing));
            // lean away from the centre, plus some randomness
            var lean = (new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * 0.6f + new Vector3(Rand(b, 4) - 0.5f, 0, Rand(b, 5) - 0.5f)).Normalized();
            float curve = 0.45f + 0.4f * Rand(b, 6); // strong lean so blades still read from a high camera
            float w = def.BladeWidth * (0.85f + 0.4f * Rand(b, 7));
            float brightness = 0.9f + 0.18f * Rand(b, 8);
            var shade = new Color(brightness, brightness, brightness, cutoff);
            var normal = lean.Cross(side).Normalized();
            if (normal.Y < 0) normal = -normal;

            Vector3 At(float t) => basePos + Vector3.Up * h * t + lean * h * curve * t * t;
            float Width(float t) => w * MathF.Pow(1 - t, 0.7f);
            Vertex Edge(float t, float sign)
            {
                var o = side * Width(t) * sign;
                return new Vertex(At(t) + o, t, new Vector2(o.X, o.Z));
            }

            for (int s = 0; s < segs; s++)
            {
                float t0 = (float)s / segs, t1 = (float)(s + 1) / segs;
                if (s == segs - 1)
                    Tri(st, Edge(t0, -1), Edge(t0, 1), new Vertex(At(1), 1f, Vector2.Zero), normal, shade, 0);
                else
                {
                    Tri(st, Edge(t0, -1), Edge(t0, 1), Edge(t1, 1), normal, shade, 0);
                    Tri(st, Edge(t0, -1), Edge(t1, 1), Edge(t1, -1), normal, shade, 0);
                }
            }

            // flowers: some blades carry a small five-petal head at their tip
            if (flowers && Rand(b, 10) < def.Heads)
            {
                var tip = At(1f);
                float pr = 0.08f;
                for (int p = 0; p < 5; p++)
                {
                    float pa = p * MathF.Tau / 5 + facing, pb = pa + MathF.Tau / 10;
                    var e0 = new Vector3(MathF.Cos(pa), 0.15f, MathF.Sin(pa)) * pr;
                    var e1 = new Vector3(MathF.Cos(pb), 0.15f, MathF.Sin(pb)) * pr * 0.6f;
                    var e2 = new Vector3(MathF.Cos(pa - MathF.Tau / 10), 0.15f, MathF.Sin(pa - MathF.Tau / 10)) * pr * 0.6f;
                    // petals widen with the blades, so heads stay visible as blades thin out
                    Vertex Petal(Vector3 e) => new(tip + e, 1f, new Vector2(e.X, e.Z));
                    var centre = new Vertex(tip, 1f, Vector2.Zero);
                    Tri(st, centre, Petal(e2), Petal(e0), Vector3.Up, shade, 2);
                    Tri(st, centre, Petal(e0), Petal(e1), Vector3.Up, shade, 2);
                }
            }
        }
        st.SetMaterial(material);
        return st.Commit();
    }

    readonly record struct Vertex(Vector3 P, float T, Vector2 Offset);

    static void Tri(SurfaceTool st, Vertex a, Vertex b, Vertex c, Vector3 n, Color shade, float mark)
    {
        foreach (var v in new[] { a, b, c })
        {
            st.SetNormal(n);
            st.SetColor(shade);
            st.SetUV(new Vector2(mark, v.T));
            st.SetUV2(v.Offset);
            st.AddVertex(v.P);
        }
    }

    static ShaderMaterial GrassMaterial(FoliageMeshDefinition def)
    {
        _grassShader ??= GD.Load<Shader>("res://terrain/surface/grass.gdshader");
        var m = new ShaderMaterial { Shader = _grassShader };
        m.SetShaderParameter("root_color", Hex.ToColor(def.RootColor));
        m.SetShaderParameter("tip_color", Hex.ToColor(def.Color));
        m.SetShaderParameter("head_color", Hex.ToColor(def.HeadColor));
        SetThinning(m, def);
        m.SetShaderParameter("blade_thin", BladeThinning(def));
        m.SetShaderParameter("blade_min", def.BladeMin);
        m.SetShaderParameter("blade_widen", def.BladeWiden);
        return m;
    }

    /// <summary>Distance thinning shared by grass.gdshader and foliage.gdshader (foliage_common.gdshaderinc).</summary>
    static void SetThinning(ShaderMaterial m, FoliageMeshDefinition def)
    {
        var (thin, fade) = Thinning(def);
        m.SetShaderParameter("thin", thin);
        m.SetShaderParameter("thin_min", def.ThinMin);
        m.SetShaderParameter("fade", fade);
        m.SetShaderParameter("compensate", def.Compensate);
        // blades thin later looking down (seen from above, the camera looks between them); a model plant does not: its
        // grow-in band would follow the camera's tilt, and plants would grow and shrink as it orbits
        m.SetShaderParameter("top_down", IsClump(def) ? TopDown : 1f);
        // grass grows in; anything else (ferns, flowers, mushrooms, pebbles) appears whole
        m.SetShaderParameter("pop_in", !IsGrass(def));
    }

    /// <summary>Generated clumps and the packs' grass models: what grows in with distance rather than appearing.</summary>
    static bool IsGrass(FoliageMeshDefinition def) => IsClump(def) || def.Id.Contains("grass", StringComparison.OrdinalIgnoreCase);

    static ArrayMesh Parts(params (PrimitiveMesh shape, Color color, Vector3 position)[] parts)
    {
        var placed = new (PrimitiveMesh, Color, Transform3D)[parts.Length];
        for (int i = 0; i < parts.Length; i++) placed[i] = (parts[i].shape, parts[i].color, new Transform3D(Basis.Identity, parts[i].position));
        return Merge(placed);
    }

    /// <summary>All parts in one surface, coloured per vertex, so a stand-in costs one draw call per pass instead of one per part.</summary>
    static ArrayMesh Merge(params (PrimitiveMesh shape, Color color, Transform3D xf)[] parts)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var (shape, color, xf) in parts)
        {
            var arrays = shape.GetMeshArrays();
            var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            foreach (int i in indices)
            {
                st.SetColor(color);
                st.SetNormal((xf.Basis * normals[i]).Normalized());
                st.AddVertex(xf * verts[i]);
            }
        }
        st.Index();
        st.SetMaterial(new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.9f });
        return st.Commit();
    }

}
