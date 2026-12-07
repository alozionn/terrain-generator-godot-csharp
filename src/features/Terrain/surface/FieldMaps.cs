using Godot;

namespace Terrain;

/// <summary>
/// The two small textures field.gdshaderinc reads, so a grass vertex costs two texture reads instead of several noise
/// evaluations: a map over the level (R = dry patches 0..1, G = tall patches, 0.5 = average) and a tiling noise the
/// gusts drift over. Set as global shader parameters, so grass, foliage and the ground all read the same field.
/// </summary>
internal static class FieldMaps
{
    /// <summary>Metres per texel of the patch map: the patches are tens of metres across.</summary>
    const float Texel = 2f;
    const int GustSize = 256;
    static ImageTexture _gust;

    public static void Apply(float worldSize, Vector2 origin, uint seed)
    {
        int n = Mathf.Clamp(Mathf.CeilToInt(worldSize / Texel), 16, 1024);
        var dry = new FastNoiseLite { Seed = (int)seed, NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin,
            Frequency = 0.05f * Texel,
            FractalType = FastNoiseLite.FractalTypeEnum.Fbm, FractalOctaves = 2, FractalGain = 0.35f };
        var tall = new FastNoiseLite { Seed = (int)seed + 1, NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin,
            Frequency = 0.065f * Texel,
            FractalType = FastNoiseLite.FractalTypeEnum.Fbm, FractalOctaves = 2, FractalGain = 0.35f };
        var bytes = new byte[n * n * 2];
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                // WHY: Perlin fbm sits in about -0.6..0.6: dry patches are its upper part, eased in; tall patches all
                // of it
                float d = Mathf.SmoothStep(0.0f, 0.4f, dry.GetNoise2D(x, z));
                float t = Mathf.Clamp(tall.GetNoise2D(x, z) / 0.6f, -1f, 1f) * 0.5f + 0.5f;
                bytes[(z * n + x) * 2] = (byte)Mathf.RoundToInt(d * 255f);
                bytes[(z * n + x) * 2 + 1] = (byte)Mathf.RoundToInt(t * 255f);
            }
        var map = ImageTexture.CreateFromImage(Image.CreateFromData(n, n, false, Image.Format.Rg8, bytes));
        RenderingServer.GlobalShaderParameterSet("field_map", map);
        float extent = n * Texel;
        RenderingServer.GlobalShaderParameterSet("field_map_rect",
            new Vector4(origin.X, origin.Y, 1f / extent, 1f / extent));

        if (_gust == null)
        {
            // WHY: four gust cells across a tile: the shader stretches it across the wind and scrolls it downwind
            var gust = new FastNoiseLite { Seed = 7, NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin,
                Frequency = 4f / GustSize,
                FractalType = FastNoiseLite.FractalTypeEnum.Fbm, FractalOctaves = 2, FractalGain = 0.4f };
            var img = gust.GetSeamlessImage(GustSize, GustSize);
            img.GenerateMipmaps();
            _gust = ImageTexture.CreateFromImage(img);
        }
        RenderingServer.GlobalShaderParameterSet("field_gust_map", _gust);
    }
}
