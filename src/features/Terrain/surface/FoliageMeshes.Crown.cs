using Godot;

namespace Terrain;

/// <summary>Solid lumps inside a leaf-card tree's crown (<see cref="FoliageMeshDefinition.Crown"/>).</summary>
internal static partial class FoliageMeshes
{
    const string CrownMaterial = "Leaves_Crown";

    static Mesh WithCrown(FoliageMeshDefinition def, Mesh source)
    {
        var mesh = new ArrayMesh();
        for (int s = 0; s < source.GetSurfaceCount(); s++)
        {
            var arrays = source.SurfaceGetArrays(s);
            var material = source.SurfaceGetMaterial(s) as BaseMaterial3D;
            if (!IsLeaf(material))
            {
                // WHY: rebuilding a surface drops its import LODs, and FarVersion reads the wood's
                var lods = ImportLods(source, s);
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, lods);
                mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
                continue;
            }
            var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var lumps = CanopyFit.Lobes(Array.ConvertAll(verts, v => new System.Numerics.Vector3(v.X, v.Y, v.Z)),
                def.Lobes, 1f, 0f);
            arrays[(int)Mesh.ArrayType.Normal] = Array.ConvertAll(verts, v => CrownNormal(v, lumps));
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);

            var solid = new SurfaceTool();
            solid.Begin(Mesh.PrimitiveType.Triangles);
            int fine = 0;
            foreach (var ball in new[] { Ball(14, 8), Ball(8, 4) })
            {
                foreach (var lump in lumps)
                    solid.AppendFrom(ball, 0, new Transform3D(
                        Basis.FromScale(new Vector3(lump.Radii.X, lump.Radii.Y, lump.Radii.Z) * def.Crown),
                        new Vector3(lump.Centre.X, lump.Centre.Y, lump.Centre.Z)));
                if (fine == 0) fine = solid.CommitToArrays()[(int)Mesh.ArrayType.Index].AsInt32Array().Length;
            }
            var core = solid.CommitToArrays();
            // WHY: the coarse balls are the lumps' LOD, as the wood has its own from the import (Version picks them)
            var both = core[(int)Mesh.ArrayType.Index].AsInt32Array();
            core[(int)Mesh.ArrayType.Index] = both[..fine];
            var coarse = new Godot.Collections.Dictionary { [0.15f] = both[fine..] };
            core[(int)Mesh.ArrayType.Normal] = Array.ConvertAll(
                core[(int)Mesh.ArrayType.Vertex].AsVector3Array(), v => CrownNormal(v, lumps));
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, core, null, coarse);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, Solid(material));
        }
        return mesh;
    }

    static SphereMesh Ball(int segments, int rings) =>
        new() { Radius = 1f, Height = 2f, RadialSegments = segments, Rings = rings };

    /// <summary>Outward from the lumps round a point, the nearest counting most, so lumps meet in a soft crease.</summary>
    static Vector3 CrownNormal(Vector3 at, ShadowProxy[] lumps)
    {
        var normal = Vector3.Zero;
        foreach (var lump in lumps)
        {
            var radii = new Vector3(lump.Radii.X, lump.Radii.Y, lump.Radii.Z);
            var off = (at - new Vector3(lump.Centre.X, lump.Centre.Y, lump.Centre.Z)) / radii;
            float near = MathF.Max(off.LengthSquared(), 0.05f);
            normal += (off / radii).Normalized() / (near * near * near);
        }
        return normal.LengthSquared() > 1e-8f ? normal.Normalized() : Vector3.Up;
    }

    /// <summary>The leaves' material without its cut-out: one colour, the average of the leaves, a little darker.</summary>
    static BaseMaterial3D Solid(BaseMaterial3D leaves)
    {
        var solid = (BaseMaterial3D)leaves.Duplicate();
        solid.ResourceName = CrownMaterial;
        solid.Transparency = BaseMaterial3D.TransparencyEnum.Disabled;
        solid.NormalEnabled = false;
        if (leaves.AlbedoTexture?.GetImage() is not { } image) return solid;
        if (image.IsCompressed()) image.Decompress();
        image.Convert(Image.Format.Rgba8);
        var bytes = image.GetData();
        double r = 0, g = 0, b = 0, n = 0;
        for (int i = 0; i < image.GetWidth() * image.GetHeight() * 4; i += 4)
            if (bytes[i + 3] > 127) { r += bytes[i]; g += bytes[i + 1]; b += bytes[i + 2]; n++; }
        var pixel = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        pixel.Fill(new Color((float)(r / n / 255), (float)(g / n / 255), (float)(b / n / 255)).Darkened(0.15f));
        solid.AlbedoTexture = ImageTexture.CreateFromImage(pixel);
        return solid;
    }
}
