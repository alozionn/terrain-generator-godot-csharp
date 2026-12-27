using Godot;

namespace Terrain;

/// <summary>
/// Distance versions: the windows where a mesh switches to its light and solid versions, the card-thinned light
/// version, and the wind and morph data the foliage shader reads.
/// </summary>
internal static partial class FoliageMeshes
{
    /// <summary>
    /// The camera distance bands [from, to) of a mesh's versions (<see cref="FoliageMeshDefinition.LightBeyond"/>,
    /// <see cref="FoliageMeshDefinition.SolidBeyond"/>): full, light, and light with solid cards. Null for a mesh
    /// that draws one version at every distance. <paramref name="versionScale"/> scales both distances
    /// (<see cref="Terrain.VersionScale"/>).
    /// </summary>
    public static Vector2[] Windows(FoliageMeshDefinition def, float versionScale = 1f)
    {
        if (def.LightBeyond <= 0 || IsClump(def) || def.Scene.StartsWith("procedural:", StringComparison.Ordinal)
            || !(def.Wind > 0 || def.Fade))
            return null;
        float light = def.LightBeyond * versionScale, solid = def.SolidBeyond * versionScale;
        return def.SolidBeyond > def.LightBeyond
            ? [new Vector2(0, light), new Vector2(light, solid), new Vector2(solid, 1e9f)]
            : [new Vector2(0, light), new Vector2(light, 1e9f)];
    }

    /// <summary>
    /// The light mesh drawn past <see cref="FoliageMeshDefinition.LightBeyond"/>. Leaf surfaces keep a share of their
    /// cards (<see cref="FoliageMeshDefinition.FarCards"/>), each grown about its own centre so the canopy stays as
    /// full. Wood takes the coarsest of the LODs Godot made on import.
    /// Materials carry over, so <see cref="WithWind(FoliageMeshDefinition, Mesh, Vector2, bool)"/> treats it like the
    /// source.
    /// </summary>
    static Mesh FarVersion(FoliageMeshDefinition def, Mesh source, float woodShare)
    {
        var far = new ArrayMesh();
        for (int s = 0; s < source.GetSurfaceCount(); s++)
        {
            var arrays = source.SurfaceGetArrays(s);
            var material = source.SurfaceGetMaterial(s);
            // WHY: that far off the cards are solid themselves, and the lumps would only add a draw per chunk
            if (woodShare == 0f && material?.ResourceName == CrownMaterial) continue;
            var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var indices = arrays[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil
                ? Enumerable.Range(0, verts.Length).ToArray() : arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            if (IsCard(material as BaseMaterial3D) && def.FarCards < 1f)
            {
                var (centres, keptCard, cardGrow) = Cards(def, verts, indices, s);
                var grow = cardGrow;
                for (int v = 0; v < verts.Length; v++) verts[v] = centres[v] + (verts[v] - centres[v]) * grow;
                var kept = new List<int>(indices.Length);
                for (int i = 0; i + 2 < indices.Length; i += 3)
                    if (keptCard[indices[i]]) { kept.Add(indices[i]); kept.Add(indices[i + 1]); kept.Add(indices[i
                        + 2]); }
                indices = kept.ToArray();
                arrays[(int)Mesh.ArrayType.Vertex] = verts;
            }
            else
            {
                // WHY: the coarsest import LOD that keeps woodShare of the wood: close up, coarser ones turn a trunk
                // into a cone
                int full = indices.Length;
                foreach (var entry in ImportLods(source, s))
                {
                    var lod = entry.Value.AsInt32Array();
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
    /// A leaf surface's cards (its connected pieces): each vertex's card centre, whether the light version keeps that
    /// card, and how much the kept cards grow there to cover for the dropped ones. The light version and the full one's
    /// morph toward it (<see cref="WithCards"/>) both use this, so they meet exactly.
    /// </summary>
    static (Vector3[] centre, bool[] kept, float grow) Cards(FoliageMeshDefinition def, Vector3[] verts, int[] indices,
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
            if (IsCard(material as BaseMaterial3D) && def.FarCards < 1f)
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
    /// with one version); <paramref name="solid"/> puts cut-out surfaces on the opaque shader.
    /// </summary>
    static Mesh WithWind(FoliageMeshDefinition def, Mesh source, Vector2 window, bool solid, float morphTo = 0)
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
            // WHY: the pack flags its bark as cut-out though trunks are solid; meshes tuned for cost (lightBeyond) draw
            // wood without the alpha test, which is paid for every overlapping layer in the depth prepass
            if (def.LightBeyond > 0 && !leaf) cutout = false;
            // WHY: opaque surfaces (the Kenney models) stay off the alpha-clip path
            var m = new ShaderMaterial { Shader = cutout && !solid ? _foliageCutoutShader : _foliageShader };
            m.SetShaderParameter("draw_window", window);
            m.SetShaderParameter("version_top_down", VersionTopDown);
            // WHY: the full version's cards morph into the light version's over the last metres before it takes over
            if (morphTo > 0 && IsCard(src) && def.FarCards < 1f) m.SetShaderParameter("card_morph",
                new Vector3(morphTo * 0.7f, morphTo, CardGrow(def)));
            if (src != null)
            {
                m.SetShaderParameter("albedo_texture", src.AlbedoTexture);
                m.SetShaderParameter("albedo_color", src.AlbedoColor);
                if (cutout && !solid) m.SetShaderParameter("alpha_cut", MathF.Max(0.05f, src.AlphaScissorThreshold));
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
