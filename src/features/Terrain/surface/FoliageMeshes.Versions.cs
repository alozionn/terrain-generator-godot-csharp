using Godot;

namespace Terrain;

/// <summary>
/// Distance versions: the windows where a mesh switches from one to the next, the versions themselves with their thinned
/// leaf cards, and the wind and card data the foliage shader reads.
/// </summary>
internal static partial class FoliageMeshes
{
    /// <summary>Trees and bushes are gone at this many times their range.</summary>
    public const float RangeFade = 1.2f;

    /// <summary>
    /// The camera distance bands [from, to) of a mesh's versions, from <see cref="FoliageMeshDefinition.LightBeyond"/>
    /// times <paramref name="versionScale"/>. Null for a mesh that draws one version at every distance.
    /// </summary>
    public static Vector2[] Windows(FoliageMeshDefinition def, float versionScale = 1f)
    {
        if (def.LightBeyond <= 0 || IsClump(def) || def.Scene.StartsWith("procedural:", StringComparison.Ordinal)
            || !(def.Wind > 0 || def.Fade))
            return null;
        float light = def.LightBeyond * versionScale;
        return [new Vector2(0, light * 1.5f), new Vector2(light * 1.5f, light * 3f), new Vector2(light * 3f, light * 7.5f),
            new Vector2(light * 7.5f, 1e9f)];
    }

    /// <summary>
    /// Share of the leaf cards left at a camera distance, as foliage.gdshaderinc has it: it falls as the tree gets smaller
    /// on screen, so a card dropped and the ones grown over it are always about as small.
    /// </summary>
    static float CardsLeft(FoliageMeshDefinition def, float distance, float versionScale) =>
        Math.Clamp(def.LightBeyond * versionScale / MathF.Max(distance, 0.01f), def.FarCards, 1f);

    /// <summary>
    /// The mesh drawn from a camera distance on: the leaf cards still there at that distance, each vertex with its card's
    /// centre and rank (CUSTOM0) for the shader to drop the rest one by one, and wood and crown lumps as simple as that
    /// distance hides. The shader sizes cards by distance alone, so where one version replaces another both draw the
    /// same leaves.
    /// </summary>
    static Mesh Version(FoliageMeshDefinition def, Mesh source, float from, float versionScale)
    {
        // WHY: the shader starts shrinking a card a fifth of the share before its turn
        float ranks = 1.2f * CardsLeft(def, from, versionScale);
        var mesh = new ArrayMesh();
        for (int s = 0; s < source.GetSurfaceCount(); s++)
        {
            var arrays = source.SurfaceGetArrays(s);
            var material = source.SurfaceGetMaterial(s);
            var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var indices = arrays[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil
                ? Enumerable.Range(0, verts.Length).ToArray() : arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            ulong format = 0;
            if (IsCard(material as BaseMaterial3D))
            {
                var (centre, rank) = Cards(def, verts, indices, s);
                var custom = new float[verts.Length * 4];
                for (int v = 0; v < verts.Length; v++)
                {
                    custom[v * 4] = centre[v].X; custom[v * 4 + 1] = centre[v].Y; custom[v * 4 + 2] = centre[v].Z;
                    custom[v * 4 + 3] = rank[v];
                }
                arrays[(int)Mesh.ArrayType.Custom0] = custom;
                format = (ulong)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift;
                indices = [.. indices.Chunk(3).Where(t => rank[t[0]] < ranks).SelectMany(t => t)];
            }
            else
                // WHY: 0.4 m off in the second version, 0.9 m in the third, on wood mostly under leaves: a few pixels there.
                // By lightBeyond rather than metres, as a small tree has a short one. The last takes the simplest there is
                foreach (var entry in ImportLods(source, s))
                {
                    var lod = entry.Value.AsInt32Array();
                    float error = entry.Key.AsSingle() / 0.29f, allowed = from / (def.LightBeyond * versionScale);
                    bool enough = error <= allowed || (allowed > 7f && lod.Length >= 90);
                    if (enough && lod.Length < indices.Length) indices = lod;
                }
            arrays[(int)Mesh.ArrayType.Index] = indices;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, (Mesh.ArrayFormat)format);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }
        return mesh;
    }

    /// <summary>The LODs Godot made on import, as AddSurfaceFromArrays takes them: edge length to indices.</summary>
    static Godot.Collections.Dictionary ImportLods(Mesh source, int surface)
    {
        var result = new Godot.Collections.Dictionary();
        var data = RenderingServer.MeshGetSurface(source.GetRid(), surface);
        if (!data.TryGetValue("lods", out var lods)) return result;
        // WHY: the server keeps each LOD's index bytes, two a vertex index for meshes it can count that way
        int width = data["vertex_count"].AsInt32() <= 65535 ? 2 : 4;
        foreach (var entry in lods.AsGodotArray())
        {
            var bytes = entry.AsGodotDictionary()["index_data"].AsByteArray();
            var indices = new int[bytes.Length / width];
            for (int i = 0; i < indices.Length; i++)
                indices[i] = width == 2 ? BitConverter.ToUInt16(bytes, i * 2) : (int)BitConverter.ToUInt32(bytes, i * 4);
            result[entry.AsGodotDictionary()["edge_length"]] = indices;
        }
        return result;
    }

    /// <summary>
    /// A leaf surface's cards (its connected pieces): each vertex's card centre and its card's rank, 0..1:
    /// cards go in order of rank, highest first.
    /// </summary>
    static (Vector3[] centre, float[] rank) Cards(FoliageMeshDefinition def, Vector3[] verts, int[] indices,
        int surface)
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
        // WHY: ranks by order, not the hash itself: the lowest is 0, so a surface of a few cards never loses them all
        var order = sum.Keys.OrderBy(r => Seeds.Hash(r, surface, seed)).Select((r, i) => (r, i)).ToDictionary(x => x.r, x => x.i);
        var centre = new Vector3[verts.Length];
        var rank = new float[verts.Length];
        for (int v = 0; v < verts.Length; v++)
        {
            int r = Find(v);
            var (total, n) = sum[r];
            centre[v] = total / n;
            rank[v] = order[r] / (float)order.Count;
        }
        return (centre, rank);
    }

    /// <summary>Leaves made of loose cards, which the light version thins; not the solid lumps of a crown.</summary>
    static bool IsCard(BaseMaterial3D src) => IsLeaf(src) && src.ResourceName != CrownMaterial;

    static bool IsLeaf(BaseMaterial3D src)
    {
        string name = (src?.ResourceName ?? "").ToLowerInvariant();
        bool cutout = src?.Transparency
            is BaseMaterial3D.TransparencyEnum.AlphaScissor or BaseMaterial3D.TransparencyEnum.Alpha;
        // WHY: the pack cuts out its bark too (alpha mask on Bark_*), so wood is recognised by name before the cut-out
        // test
        if (name.Contains("bark") || name.Contains("trunk") || name.Contains("wood")) return false;
        return cutout || name.Contains("lea") || name.Contains("grass") || name.Contains("flower");
    }

    /// <summary>
    /// A copy of an imported mesh whose surfaces use foliage.gdshader (foliage_cutout.gdshader where the imported
    /// material cuts out), carrying over each material's texture, colour, alpha cut-out and normal map. Leaf surfaces
    /// (cut-out, or named leaf, leaves, grass or flower) also flutter and get soft canopy normals; bark only sways.
    /// <paramref name="window"/> is the camera distance band [from, to) in which instances draw (0 to 1e9 for a mesh
    /// with one version); <paramref name="cardThin"/> is the distance past which leaf cards thin out, and the share left;
    /// <paramref name="solidFrom"/> where they have become solid.
    /// </summary>
    static Mesh WithWind(FoliageMeshDefinition def, Mesh source, Vector2 window, Vector2 cardThin = default,
        float solidFrom = 1e9f)
    {
        _foliageShader ??= GD.Load<Shader>("res://src/features/Terrain/surface/foliage.gdshader");
        _foliageCutoutShader ??= GD.Load<Shader>("res://src/features/Terrain/surface/foliage_cutout.gdshader");
        var mesh = (Mesh)source.Duplicate();
        float height = MathF.Max(0.1f, source.GetAabb().End.Y);
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var src = source.SurfaceGetMaterial(s) as BaseMaterial3D;
            string name = (src?.ResourceName ?? "").ToLowerInvariant();
            bool cutout = src?.Transparency
                is BaseMaterial3D.TransparencyEnum.AlphaScissor or BaseMaterial3D.TransparencyEnum.Alpha;
            bool leaf = IsLeaf(src);
            // WHY: the pack flags its bark as cut-out though trunks are solid; the alpha test is paid for every overlapping
            // layer in the depth prepass
            if (!leaf) cutout = false;
            // WHY: opaque surfaces (the Kenney models) stay off the alpha-clip path, but for small plants: they dissolve in
            bool clip = (cutout && window.X < solidFrom) || (def.Fade && !IsGrass(def));
            var m = new ShaderMaterial { Shader = clip ? _foliageCutoutShader : _foliageShader };
            m.SetShaderParameter("draw_window", window);
            m.SetShaderParameter("version_top_down", VersionTopDown);
            if (IsCard(src) && solidFrom < 1e9f)
            {
                m.SetShaderParameter("card_thin", cardThin);
                m.SetShaderParameter("card_solid", new Vector2(solidFrom * 0.55f, solidFrom));
            }
            if (src != null)
            {
                m.SetShaderParameter("albedo_texture", src.AlbedoTexture);
                m.SetShaderParameter("albedo_color", src.AlbedoColor);
                if (clip && cutout) m.SetShaderParameter("alpha_cut", MathF.Max(0.05f, src.AlphaScissorThreshold));
                m.SetShaderParameter("use_normal_map", src.NormalEnabled && src.NormalTexture != null);
                m.SetShaderParameter("normal_texture", src.NormalTexture);
            }
            // WHY: stiff models (trees) keep the trunk nearly still; leaves give a little more than the wood they hang
            // on
            m.SetShaderParameter("sway", def.Wind * (1f - def.Stiffness * (leaf ? 0.6f : 1f)));
            m.SetShaderParameter("model_height", height);
            m.SetShaderParameter("flutter", leaf ? def.Wind * 0.12f : 0f);
            // WHY: stiff (tree-sized) models sway at about half the speed of grass
            m.SetShaderParameter("sway_speed", 1f - 0.55f * def.Stiffness);
            // WHY: a crown's own normals already round each lump; bending them to one centre would flatten the lumps again
            m.SetShaderParameter("leaf_normals", leaf ? def.Crown > 0 ? 0.15f : def.LeafNormals : 0f);
            m.SetShaderParameter("canopy_height", height * 0.6f);
            if (def.Recolor.Length == 2 && (name.Contains("lea") || name.Contains("grass")))
            {
                m.SetShaderParameter("recolor", true);
                m.SetShaderParameter("root_color", Hex.ToColor(def.Recolor[0]));
                m.SetShaderParameter("tip_color", Hex.ToColor(def.Recolor[1]));
            }
            if (def.Fade) SetThinning(m, def);
            // WHY: all stand up to the range; past it they sink one by one, instead of a chunk at once
            else m.SetShaderParameter("fade", new Vector2(def.Range, def.Range * RangeFade));
            // WHY: things that cast a baked shadow stand above it; ground cover sits in it
            m.SetShaderParameter("receive_bake", def.ReceiveBake && !def.BakedShadow);
            // WHY: without realtime shadows a canopy would be lit evenly through; darken its inside and underside
            // instead
            m.SetShaderParameter("canopy_ao", def.BakedShadow && leaf ? 0.2f : 0f);
            mesh.SurfaceSetMaterial(s, m);
        }
        return mesh;
    }
}
