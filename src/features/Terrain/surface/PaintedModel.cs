using Godot;

namespace Terrain;

/// <summary>
/// Placed models painted in Blender: surfaces whose material name asks for one of our shaders get it (tools/blender/game_level.py
/// names them); the rest keep their painted colours.
/// </summary>
internal static class PaintedModel
{
    const string Folder = "res://src/features/Terrain/surface";
    static readonly Dictionary<string, (string Shader, (string Name, Variant Value)[] Settings)> Looks = new()
    {
        ["Glow_Still"] = ("painted_glow", []),
        ["Glow_Flame"] = ("painted_glow", [("lick", 0.09f)]),
        ["Glow_Firefly"] = ("painted_glow", [("drift", 0.5f), ("blink", 0.9f)]),
        ["Petals_Meadow"] = ("painted_petals", []),
    };

    public static void Dress(Node3D model)
    {
        foreach (var part in model.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
        {
            int dressed = 0;
            for (int s = 0; s < part.Mesh.GetSurfaceCount(); s++)
            {
                string asked = part.Mesh.SurfaceGetMaterial(s)?.ResourceName ?? "";
                if (!Looks.TryGetValue(asked, out var look)) continue;
                var material = new ShaderMaterial { Shader = GD.Load<Shader>($"{Folder}/{look.Shader}.gdshader") };
                foreach (var (name, value) in look.Settings) material.SetShaderParameter(name, value);
                part.SetSurfaceOverrideMaterial(s, material);
                dressed++;
            }
            // WHY: a lamp stands inside what glows, which would keep its light in; petals have no shadow worth its cost
            if (dressed == part.Mesh.GetSurfaceCount()) part.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
    }
}
