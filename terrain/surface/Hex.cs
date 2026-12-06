using Godot;
using Terrain.Core.Level;

namespace Terrain.Surface;

/// <summary>The data's "#rrggbb" colours as Godot colours (sRGB, as written).</summary>
internal static class Hex
{
    public static Color ToColor(string hex)
    {
        var c = LevelJson.ParseColor(hex);
        return new Color(c.X, c.Y, c.Z);
    }
}
