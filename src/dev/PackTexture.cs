using System.Globalization;
using Godot;

namespace Terrain;

/// <summary>
/// Packs PBR texture sets (ambientCG, Poly Haven) into the two images the ground shader reads: RGB albedo + height in
/// alpha, and RGB normal (OpenGL) + roughness in alpha. Usage and the recipe file: README, "Ground textures".
/// </summary>
public partial class PackTexture : Node
{
    readonly string[] _args = OS.GetCmdlineUserArgs();

    /// <summary>One texture of a recipe file. Paint is the brush radius in source pixels (0 = as photographed).</summary>
    sealed record Recipe(string Source, string Out, int Paint = 0, string Mean = "", float Contrast = 1f,
        float Hues = 1f, int Size = 0);

    public override void _Ready()
    {
        if (Arg("--strokes") is { Length: > 0 } strokes)
        {
            PaintGrass(strokes);
            GetTree().Quit(0);
            return;
        }
        string recipes = Arg("--recipes");
        int paint = 0;
        if ((recipes != "" && !FileAccess.FileExists(recipes))
            || (Arg("--paint") != "" && !int.TryParse(Arg("--paint"), CultureInfo.InvariantCulture, out paint)))
        {
            GD.PushError($"[Pack] no recipe file '{recipes}', or --paint is not a whole number");
            GetTree().Quit(1);
            return;
        }
        bool packed = recipes == ""
            ? Pack(Arg("--color"), Arg("--height"), Arg("--normal"), Arg("--roughness"),
                new Recipe("", Arg("--out"), paint))
            : LevelJson.Deserialize<List<Recipe>>(FileAccess.GetFileAsString(recipes)).All(r =>
            {
                string from = $"{Arg("--sources")}/{r.Source}_";
                return Pack(from + "color.jpg", from + "height.jpg", from + "normal.jpg", from + "rough.jpg", r);
            });
        GetTree().Quit(packed ? 0 : 1);
    }

    string Arg(string name)
    {
        int i = Array.IndexOf(_args, name);
        return i >= 0 && i + 1 < _args.Length ? _args[i + 1] : "";
    }

    /// <summary>The painted lawn: drawn at eight times its size, so strokes come out with soft edges.</summary>
    static void PaintGrass(string to)
    {
        const int size = 512, drawn = size * 8;
        var (colour, height, normal) = new GrassStrokes(drawn, 5).Paint();
        PaintFilter.Recolour(colour, LevelJson.ParseColor("#88b54f"), 0.5f, 0f);
        PaintFilter.Stretch(height);
        var rough = Enumerable.Repeat(new System.Numerics.Vector3(0.9f), drawn * drawn).ToArray();
        string output = ProjectSettings.GlobalizePath(to);
        Save(colour, height, drawn, size, output + "_alb_ht.png");
        Save(normal, rough, drawn, size, output + "_nrm_rgh.png");
    }

    static bool Pack(string color, string height, string normal, string roughness, Recipe recipe)
    {
        var maps = new[] { color, height, normal, roughness }.Select(Image.LoadFromFile).ToArray();
        if (recipe.Out == "" || maps.Any(m => m == null))
        {
            GD.PushError($"[Pack] '{recipe.Out}': a source map or --out is missing");
            return false;
        }
        int size = maps[0].GetWidth();
        if (maps[0].GetHeight() != size)
        {
            GD.PushError($"[Pack] '{recipe.Out}': the texture is not square");
            return false;
        }
        var pixels = maps.Select(m => Pixels(m, size)).ToArray();
        if (recipe.Paint > 0)
            pixels = [.. pixels.Select(p => PaintFilter.Strokes(p, size, recipe.Paint))];
        if (recipe.Mean != "")
        {
            PaintFilter.Recolour(pixels[0], LevelJson.ParseColor(recipe.Mean), recipe.Contrast, recipe.Hues);
            PaintFilter.Stretch(pixels[1]);
        }
        string output = ProjectSettings.GlobalizePath(recipe.Out);
        Save(pixels[0], pixels[1], size, recipe.Size, output + "_alb_ht.png");
        Save(pixels[2], pixels[3], size, recipe.Size, output + "_nrm_rgh.png");
        GD.Print($"[Pack] {recipe.Out}: {size}² to {(recipe.Size > 0 ? recipe.Size : size)}²");
        return true;
    }

    static System.Numerics.Vector3[] Pixels(Image image, int size)
    {
        image.Convert(Image.Format.Rgb8);
        if (image.GetWidth() != size || image.GetHeight() != size)
            image.Resize(size, size, Image.Interpolation.Bilinear);
        var bytes = image.GetData();
        var pixels = new System.Numerics.Vector3[size * size];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = new System.Numerics.Vector3(bytes[i * 3], bytes[i * 3 + 1], bytes[i * 3 + 2]) / 255f;
        return pixels;
    }

    static void Save(System.Numerics.Vector3[] rgb, System.Numerics.Vector3[] alpha, int size, int outSize, string path)
    {
        var bytes = new byte[size * size * 4];
        for (int i = 0; i < rgb.Length; i++)
        {
            bytes[i * 4] = Maths.ToByte(rgb[i].X);
            bytes[i * 4 + 1] = Maths.ToByte(rgb[i].Y);
            bytes[i * 4 + 2] = Maths.ToByte(rgb[i].Z);
            bytes[i * 4 + 3] = Maths.ToByte(alpha[i].X);
        }
        var image = Image.CreateFromData(size, size, false, Image.Format.Rgba8, bytes);
        if (outSize > 0 && outSize != size) image.Resize(outSize, outSize, Image.Interpolation.Lanczos);
        image.SavePng(path);
    }
}
