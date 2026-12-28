namespace Ocean;

/// <summary>Tiling value noise for the painted style's brush strokes: a random value a cell, eased between cells.</summary>
public static class StrokeNoise
{
    /// <summary>painted.gdshaderinc STROKE_CELLS.</summary>
    public const int Cells = 64;
    public const int TexelsPerCell = 8;
    public const int Size = Cells * TexelsPerCell;

    public static byte[] Generate(int seed = 1)
    {
        var random = new Random(seed);
        var cells = new float[Cells * Cells];
        for (int i = 0; i < cells.Length; i++) cells[i] = random.NextSingle();
        var texels = new byte[Size * Size];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int cx = x / TexelsPerCell, cy = y / TexelsPerCell;
                float u = Ease(x % TexelsPerCell), v = Ease(y % TexelsPerCell);
                float top = float.Lerp(cells[cy * Cells + cx], cells[cy * Cells + (cx + 1) % Cells], u);
                int below = (cy + 1) % Cells * Cells;
                float bottom = float.Lerp(cells[below + cx], cells[below + (cx + 1) % Cells], u);
                texels[y * Size + x] = (byte)MathF.Round(float.Lerp(top, bottom, v) * 255f);
            }
        return texels;
    }

    static float Ease(int texel)
    {
        float t = (texel + 0.5f) / TexelsPerCell;
        return t * t * (3f - 2f * t);
    }
}
