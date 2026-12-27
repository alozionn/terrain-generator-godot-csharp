using Godot;

namespace Terrain;

/// <summary>
/// Pictures of a tree from all round and above, taken as a level first draws it, for foliage_impostor.gdshader to show on
/// one card where the tree is far. They show whatever model it has, so a new one needs nothing of its own.
/// </summary>
internal static class FoliageImpostor
{
    const int Frames = 8;
    static readonly StringName ModelMeta = "impostor_model", DistanceMeta = "impostor_distance";
    static readonly string[] Shared =
        ["version_top_down", "impostor_from", "fade", "thin", "thin_min", "compensate", "top_down", "dissolve", "sway_speed",
            "model_height", "receive_bake"];
    static Shader _card, _bake;

    /// <summary>The card for a model version, blank until <see cref="Bake"/>, showing it as at <paramref name="like"/> metres.</summary>
    public static Mesh Card(Mesh model, float from, float like)
    {
        _card ??= GD.Load<Shader>("res://src/features/Terrain/surface/foliage_impostor.gdshader");
        var material = new ShaderMaterial { Shader = _card };
        for (int s = 0; s < model.GetSurfaceCount(); s++)
        {
            var source = (ShaderMaterial)model.SurfaceGetMaterial(s);
            foreach (var name in Shared) material.SetShaderParameter(name, source.GetShaderParameter(name));
            // WHY: the wood and the leaves differ in these, and the card is mostly leaves
            foreach (var name in new[] { "sway", "canopy_ao" })
            {
                float most = MathF.Max(material.GetShaderParameter(name).AsSingle(), source.GetShaderParameter(name).AsSingle());
                material.SetShaderParameter(name, most);
            }
            float leaf = source.GetShaderParameter("leaf_normals").AsSingle();
            if (leaf > 0f) material.SetShaderParameter("leaf_light", leaf);
        }
        material.SetShaderParameter("draw_window", new Vector2(from, 1e9f));
        material.SetShaderParameter("frames", (float)Frames);
        material.SetShaderParameter("frame_pixels", 0f);

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new Vector3[] { new(-1, -1, 0), new(1, -1, 0), new(1, 1, 0), new(-1, 1, 0) };
        arrays[(int)Mesh.ArrayType.Normal] = new Vector3[] { Vector3.Back, Vector3.Back, Vector3.Back, Vector3.Back };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 2, 1, 0, 3, 2 };
        var card = new ArrayMesh();
        card.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        card.SurfaceSetMaterial(0, material);
        card.SetMeta(ModelMeta, model);
        card.SetMeta(DistanceMeta, like);
        return card;
    }

    /// <summary>Takes the card's pictures, unless it has them sharp enough for the largest instance. Draws a frame: for loading time.</summary>
    public static void Bake(Node host, Mesh card, float largest)
    {
        if (!card.HasMeta(ModelMeta) || DisplayServer.GetName() == "headless") return;
        var model = (Mesh)card.GetMeta(ModelMeta);
        var material = (ShaderMaterial)card.SurfaceGetMaterial(0);
        float like = card.GetMeta(DistanceMeta).AsSingle();
        var centre = model.GetAabb().GetCenter();
        float baked = material.GetShaderParameter("frame_pixels").AsSingle();
        float radius = baked > 0f ? material.GetShaderParameter("radius").AsSingle() : Reach(model, centre, like) * 1.02f;
        // WHY: about a pixel for a pixel where the pictures take over, on a 1080 line screen with a 50 degree view
        float across = 2f * radius * largest / material.GetShaderParameter("impostor_from").AsSingle() * 1158f;
        int pixels = Math.Clamp((int)MathF.Ceiling(across / 32f) * 32, 64, 320);
        if (pixels <= baked) return;
        material.SetShaderParameter("frame_pixels", (float)pixels);
        material.SetShaderParameter("centre", centre);
        material.SetShaderParameter("radius", radius);
        ((ArrayMesh)card).CustomAabb = new Aabb(centre - Vector3.One * radius, Vector3.One * radius * 2f);
        var views = new SubViewport[3];
        for (int output = 0; output < views.Length; output++)
            host.AddChild(views[output] = Studio(Painted(model, output, like, radius), centre, radius, pixels));
        // WHY: a draw in the middle of a frame doesn't send new nodes' places to the renderer first
        foreach (var node in views.SelectMany(v => v.GetChildren()).OfType<Node3D>()) node.ForceUpdateTransform();
        RenderingServer.ForceDraw(false);
        var pictures = Array.ConvertAll(views, v => v.GetTexture().GetImage());
        foreach (var view in views) view.Free();

        foreach (var picture in pictures) picture.Convert(Image.Format.Rgba8);
        byte[] shape = pictures[1].GetData(), leaf = pictures[2].GetData();
        // WHY: the normal and depth need three channels, and the coverage they share is already with the colour
        for (int i = 3; i < shape.Length; i += 4) shape[i] = leaf[i - 1];
        int side = Frames * pixels;
        var shapes = Image.CreateFromData(side, side, false, Image.Format.Rgba8, shape);
        pictures[0].GenerateMipmaps();
        shapes.GenerateMipmaps();
        // WHY: not the normals, which would show the blocks. Without the compressor in a build they stay as they are
        pictures[0].Compress(Image.CompressMode.S3Tc);
        material.SetShaderParameter("colours", ImageTexture.CreateFromImage(pictures[0]));
        material.SetShaderParameter("shapes", ImageTexture.CreateFromImage(shapes));
    }

    /// <summary>How far from its centre foliage.gdshaderinc draws the model at a distance, where the cards left have grown.</summary>
    static float Reach(Mesh model, Vector3 centre, float like)
    {
        float reach = 0f;
        for (int s = 0; s < model.GetSurfaceCount(); s++)
        {
            var arrays = model.SurfaceGetArrays(s);
            var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            float thin = ((ShaderMaterial)model.SurfaceGetMaterial(s)).GetShaderParameter("card_thin").AsSingle();
            var cards = thin > 0f ? arrays[(int)Mesh.ArrayType.Custom0].AsFloat32Array() : null;
            float left = MathF.Min(thin / like, 1f);
            foreach (int v in arrays[(int)Mesh.ArrayType.Index].AsInt32Array())
            {
                var at = verts[v];
                if (cards != null)
                {
                    var middle = new Vector3(cards[v * 4], cards[v * 4 + 1], cards[v * 4 + 2]);
                    float size = MathF.Pow(left, -0.4f) * Math.Clamp((1.2f * left - cards[v * 4 + 3]) / (0.2f * left), 0f, 1f);
                    at = middle + (at - middle) * size;
                }
                reach = MathF.Max(reach, at.DistanceTo(centre));
            }
        }
        return reach;
    }

    // WHY: every direction in one frame: a grid of copies, each turned to show its side to one straight-on camera
    static SubViewport Studio(Mesh model, Vector3 centre, float radius, int pixels)
    {
        float width = Frames * 2f * radius;
        var view = new SubViewport
        {
            Size = new Vector2I(Frames, Frames) * pixels,
            OwnWorld3D = true,
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
        };
        view.AddChild(new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal,
            Size = width,
            Near = radius * 0.5f,
            Far = radius * 4f,
            Position = new Vector3(0, 0, radius * 2f),
            Current = true,
        });
        for (int row = 0; row < Frames; row++)
            for (int column = 0; column < Frames; column++)
            {
                var turn = Facing(Direction(column, row)).Transposed();
                var at = new Vector3((column + 0.5f) * 2f * radius - width / 2f, width / 2f - (row + 0.5f) * 2f * radius, 0);
                view.AddChild(new MeshInstance3D { Mesh = model, Transform = new Transform3D(turn, at - turn * centre) });
            }
        return view;
    }

    static Mesh Painted(Mesh model, int output, float like, float radius)
    {
        _bake ??= GD.Load<Shader>("res://src/features/Terrain/surface/foliage_bake.gdshader");
        var mesh = (Mesh)model.Duplicate();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var material = (ShaderMaterial)model.SurfaceGetMaterial(s).Duplicate();
            material.Shader = _bake;
            material.SetShaderParameter("impostor_from", 1e8f);
            material.SetShaderParameter("bake_output", output);
            material.SetShaderParameter("bake_distance", like);
            material.SetShaderParameter("bake_radius", radius);
            mesh.SurfaceSetMaterial(s, material);
        }
        return mesh;
    }

    static Vector3 Direction(int column, int row)
    {
        float x = column * 2f / (Frames - 1) - 1f, y = row * 2f / (Frames - 1) - 1f;
        var p = new Vector2(x + y, x - y) * 0.5f;
        return new Vector3(p.X, 1f - MathF.Abs(p.X) - MathF.Abs(p.Y), p.Y).Normalized();
    }

    /// <summary>The picture's right, up and towards the camera, as columns, for a tree seen from a direction.</summary>
    static Basis Facing(Vector3 to)
    {
        var right = MathF.Abs(to.Y) > 0.9999f ? Vector3.Right : new Vector3(to.Z, 0, -to.X).Normalized();
        return new Basis(right, to.Cross(right), to);
    }
}
