using Godot;

namespace Terrain;

/// <summary>
/// Draws the ground as square chunk meshes (one sample per vertex, so they cull separately and stay small), shaded by
/// ground.gdshader (ground_flat.gdshader for a set of procedural colours), and owns the height-map collision. At board
/// scale (200–500 m) no LOD is needed.
/// </summary>
internal sealed class GroundRenderer
{
    readonly Node3D _parent;
    readonly List<MeshInstance3D> _chunks = [];
    StaticBody3D _body;
    ShaderMaterial _material;

    public GroundRenderer(Node3D parent) => _parent = parent;

    /// <summary>Quads per chunk side.</summary>
    public int ChunkQuads { get; set; } = 64;

    /// <summary>Another material over the whole ground until the next build; null for its own paint.</summary>
    public void Cover(Material material)
    {
        foreach (var c in _chunks) c.MaterialOverride = material ?? _material;
    }

    /// <summary>The land things can stand on, the map without what lies beyond it; null for none.</summary>
    public WorldData Solid { get; set; }

    public void Clear()
    {
        foreach (var c in _chunks) c.QueueFree();
        _chunks.Clear();
        _body?.QueueFree();
        _body = null;
    }

    /// <param name="foliage">Cover colours painted under ground cover (CUSTOM2); null for none.</param>
    public async Task Build(WorldData w, GroundMaps g, GroundTextures textures, Pace pace, FoliageResult foliage = null)
    {
        Clear();
        _material ??= new ShaderMaterial();
        // WHY: a set of procedural colours has flat normals throughout: the flat variant skips its normal maps
        _material.Shader = GD.Load<Shader>(textures.Flat ? "res://src/features/Terrain/surface/ground_flat.gdshader"
            : "res://src/features/Terrain/surface/ground.gdshader");
        if (w.Land is { } land)
        {
            _material.Shader = GD.Load<Shader>("res://src/features/Terrain/surface/ground_painted.gdshader");
            var paint = Image.CreateFromData(land.Texels, land.Texels, false, Image.Format.Rgb8, land.Colour);
            paint.GenerateMipmaps();
            _material.SetShaderParameter("paint", ImageTexture.CreateFromImage(paint));
            _material.SetShaderParameter("map_size", w.Size);
        }
        _material.SetShaderParameter("flat_roughness", GroundTextures.ProceduralRoughness);
        _material.SetShaderParameter("albedo_height", textures.AlbedoArray);
        _material.SetShaderParameter("normal_rough", textures.NormalArray);
        _material.SetShaderParameter("uv_scale", textures.UvScales);
        _material.SetShaderParameter("strata", textures.Strata);
        _material.SetShaderParameter("strata_shade", textures.StrataShade);
        _material.SetShaderParameter("texture_count", textures.Count);
        _material.SetShaderParameter("detail_bias", textures.MipBias);
        _material.SetShaderParameter("normal_strength", textures.NormalStrength);
        _material.SetShaderParameter("tri_sharpness", textures.CliffSharpness);
        _material.SetShaderParameter("far_scale", textures.FarScale);
        _material.SetShaderParameter("far_blend", textures.FarBlend);
        _material.SetShaderParameter("blend_depth", textures.BlendDepths);
        _material.SetShaderParameter("hex_tiling", textures.HexTiling);
        _material.SetShaderParameter("hex_turn", textures.HexTurn);

        var weights = Weights(g);
        for (int z0 = 0; z0 < w.Samples - 1; z0 += ChunkQuads)
            for (int x0 = 0; x0 < w.Samples - 1; x0 += ChunkQuads)
            {
                int nx = Math.Min(ChunkQuads, w.Samples - 1 - x0), nz = Math.Min(ChunkQuads, w.Samples - 1 - z0);
                if (Chunk(w, g, weights, foliage, x0, z0, nx, nz) is not { } mesh) continue;
                var chunk = new MeshInstance3D
                {
                    Name = $"Ground_{x0 / ChunkQuads}_{z0 / ChunkQuads}",
                    Mesh = mesh,
                    MaterialOverride = _material,
                    // WHY: zone-grid decals project onto layer 1 only
                    Layers = 1,
                    // WHY: hills shadow the ground through the bake (ShadowBake.Terrain): cast in realtime, the ground
                    // shadowed itself in the sun's far cascade, a band that followed the camera
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                _parent.AddChild(chunk);
                _chunks.Add(chunk);
                await pace.Breathe();
            }

        if (Solid is not { } s) return;
        // WHY: HeightMapShape3D is centred and one unit per sample; scale the shape, never the body
        _body = new StaticBody3D { Name = "GroundCollision", Position = new Vector3(s.Size * 0.5f, 0, s.Size * 0.5f) };
        _body.AddChild(new CollisionShape3D
        {
            Shape = new HeightMapShape3D { MapWidth = s.Samples, MapDepth = s.Samples, MapData = s.Height },
            Scale = new Vector3(s.SampleSpacing, 1, s.SampleSpacing),
        });
        _parent.AddChild(_body);
    }

    /// <summary>
    /// The paint's weights as bytes, <see cref="GroundMaps.Slots"/> a sample (two RGBA8 custom attributes per vertex).
    /// </summary>
    static byte[] Weights(GroundMaps g)
    {
        var bytes = new byte[g.Weights.Length];
        for (int i = 0; i < bytes.Length; i++) bytes[i] = Maths.ToByte(g.Weights[i]);
        return bytes;
    }

    static ArrayMesh Chunk(WorldData w, GroundMaps g, byte[] weights, FoliageResult foliage, int x0, int z0, int nx,
        int nz)
    {
        int vx = nx + 1, vz = nz + 1, n = vx * vz;
        var verts = new Vector3[n];
        var normals = new Vector3[n];
        var tangents = new float[n * 4];
        var colors = new Color[n];
        var custom0 = new byte[n * 4];
        var custom1 = new byte[n * 4];
        var custom2 = new byte[n * 4];
        bool hasCover = foliage is { CoverAmount.Length: > 0 };
        for (int z = 0; z < vz; z++)
            for (int x = 0; x < vx; x++)
            {
                int sx = x0 + x, sz = z0 + z, s = w.Index(sx, sz), v = z * vx + x;
                verts[v] = new Vector3(w.Origin + sx * w.SampleSpacing, w.Height[s], w.Origin + sz * w.SampleSpacing);
                int xl = Math.Max(0, sx - 1), xr = Math.Min(w.Samples - 1, sx + 1), zu = Math.Max(0, sz - 1),
                    zd = Math.Min(w.Samples - 1, sz + 1);
                float dx = (w.H(xr, sz) - w.H(xl, sz)) / ((xr - xl) * w.SampleSpacing);
                float dz = (w.H(sx, zd) - w.H(sx, zu)) / ((zd - zu) * w.SampleSpacing);
                normals[v] = new Vector3(-dx, 1, -dz).Normalized();
                // WHY: tangent follows +x over the slope; w = -1 makes the binormal point +z, matching uv = world xz
                var t = new Vector3(1, dx, 0).Normalized();
                tangents[v * 4] = t.X; tangents[v * 4 + 1] = t.Y; tangents[v * 4 + 2] = t.Z; tangents[v * 4 + 3] = -1;
                var tint = g.Tint[s];
                colors[v] = new Color(tint.X, tint.Y, tint.Z).SrgbToLinear();
                Array.Copy(weights, s * GroundMaps.Slots, custom0, v * 4, 4);
                Array.Copy(weights, s * GroundMaps.Slots + 4, custom1, v * 4, 4);
                if (hasCover)
                {
                    var c = foliage.CoverColor[s];
                    custom2[v * 4] = Maths.ToByte(c.X); custom2[v * 4 + 1] = Maths.ToByte(c.Y); custom2[v * 4 + 2] =
                        Maths.ToByte(c.Z);
                    custom2[v * 4 + 3] = Maths.ToByte(foliage.CoverAmount[s]);
                }
            }

        var indices = new int[nx * nz * 6];
        int k = 0;
        for (int z = 0; z < nz; z++)
            for (int x = 0; x < nx; x++)
            {
                // WHY: one row of quads stays just inside the hole: they run down under the map's edge and close the seam
                if (x0 + x > w.Hole.From && x0 + x + 1 < w.Hole.To && z0 + z > w.Hole.From && z0 + z + 1 < w.Hole.To) continue;
                int a = z * vx + x, b = a + 1, c = a + vx, d = c + 1;
                // WHY: split each quad along the diagonal that follows the terrain better
                if (MathF.Abs(verts[a].Y - verts[d].Y) <= MathF.Abs(verts[b].Y - verts[c].Y))
                { indices[k++] = a; indices[k++] = b; indices[k++] = d; indices[k++] = a; indices[k++] =
                    d; indices[k++] = c; }
                else
                { indices[k++] = a; indices[k++] = b; indices[k++] = c; indices[k++] = b; indices[k++] =
                    d; indices[k++] = c; }
            }

        if (k == 0) return null;
        Array.Resize(ref indices, k);
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Tangent] = tangents;
        arrays[(int)Mesh.ArrayType.Color] = colors;
        arrays[(int)Mesh.ArrayType.Custom0] = custom0;
        arrays[(int)Mesh.ArrayType.Custom1] = custom1;
        arrays[(int)Mesh.ArrayType.Custom2] = custom2;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        const int rgba8 = (int)Mesh.ArrayCustomFormat.Rgba8Unorm;
        var format = rgba8 << (int)Mesh.ArrayFormat.FormatCustom0Shift
                   | (Mesh.ArrayFormat)(rgba8 << (int)Mesh.ArrayFormat.FormatCustom1Shift)
                   | rgba8 << (int)Mesh.ArrayFormat.FormatCustom2Shift;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, format);
        return mesh;
    }
}
