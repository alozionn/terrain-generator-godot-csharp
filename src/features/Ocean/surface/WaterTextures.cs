using Godot;

namespace Ocean;

/// <summary>Tiling textures made once and shared by every water material: ripples for rivers and lakes, brush strokes.</summary>
internal static class WaterTextures
{
    /// <summary>A normal map of soft, rounded ripples.</summary>
    public static ImageTexture Ripples => field ??= MakeRipples();
    public static ImageTexture Strokes => field ??= WithMipmaps(
        Image.CreateFromData(StrokeNoise.Size, StrokeNoise.Size, false, Image.Format.R8, StrokeNoise.Generate()));

    static ImageTexture MakeRipples()
    {
        var noise = new FastNoiseLite
        {
            Seed = 3,
            NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth,
            Frequency = 0.02f,
            FractalOctaves = 2,
            FractalGain = 0.45f,
        };
        var image = noise.GetSeamlessImage(512, 512, false, false, 0.25f);
        image.BumpMapToNormalMap(12f);
        return WithMipmaps(image);
    }

    static ImageTexture WithMipmaps(Image image)
    {
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }
}
