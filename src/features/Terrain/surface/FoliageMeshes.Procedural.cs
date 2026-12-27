using Godot;

namespace Terrain;

/// <summary>
/// The procedural meshes: grass and flower clumps with their shader, and the coloured primitive stand-ins.
/// </summary>
internal static partial class FoliageMeshes
{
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
            // WHY: lean away from the centre, plus some randomness
            var lean = (new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * 0.6f
                + new Vector3(Rand(b, 4) - 0.5f, 0, Rand(b, 5) - 0.5f)).Normalized();
            // WHY: strong lean so blades still read from a high camera
            float curve = 0.45f + 0.4f * Rand(b, 6);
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

            // WHY: flowers: some blades carry a small five-petal head at their tip
            if (flowers && Rand(b, 10) < def.Heads)
            {
                var tip = At(1f);
                float pr = 0.08f;
                for (int p = 0; p < 5; p++)
                {
                    float pa = p * MathF.Tau / 5 + facing, pb = pa + MathF.Tau / 10;
                    var e0 = new Vector3(MathF.Cos(pa), 0.15f, MathF.Sin(pa)) * pr;
                    var e1 = new Vector3(MathF.Cos(pb), 0.15f, MathF.Sin(pb)) * pr * 0.6f;
                    var e2 = new Vector3(MathF.Cos(pa - MathF.Tau / 10), 0.15f, MathF.Sin(pa - MathF.Tau / 10)) * pr
                        * 0.6f;
                    // WHY: petals widen with the blades, so heads stay visible as blades thin out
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
        _grassShader ??= GD.Load<Shader>("res://src/features/Terrain/surface/grass.gdshader");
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
        // WHY: blades thin later looking down (seen from above, the camera looks between them); a model plant does not:
        // its grow-in band would follow the camera's tilt, and plants would grow and shrink as it orbits
        m.SetShaderParameter("top_down", IsClump(def) ? TopDown : 1f);
        // WHY: grass grows in; anything else (ferns, flowers, mushrooms, pebbles) dissolves in at full size
        m.SetShaderParameter("dissolve", !IsGrass(def));
    }

    /// <summary>
    /// Generated clumps and the packs' grass models: what grows in with distance rather than dissolving in.
    /// </summary>
    static bool IsGrass(FoliageMeshDefinition def) => IsClump(def)
        || def.Id.Contains("grass", StringComparison.OrdinalIgnoreCase);

    static ArrayMesh Parts(params (PrimitiveMesh shape, Color color, Vector3 position)[] parts)
    {
        var placed = new (PrimitiveMesh, Color, Transform3D)[parts.Length];
        for (int i = 0; i < parts.Length; i++) placed[i] =
            (parts[i].shape, parts[i].color, new Transform3D(Basis.Identity, parts[i].position));
        return Merge(placed);
    }

    /// <summary>
    /// All parts in one surface, coloured per vertex, so a stand-in costs one draw call per pass instead of one per
    /// part.
    /// </summary>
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
        st.SetMaterial(new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true,
            Roughness = 0.9f });
        return st.Commit();
    }
}
