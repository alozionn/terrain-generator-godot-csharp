namespace Skies;

/// <summary>
/// A painted cloud map (a json and an image): an image laid flat over the world, seen from above with +x to the
/// right and -z up, that says where the clouds are and which kind. Its pixels are the sky preset's cloud settings
/// painted in place: red the coverage, green the cloud type, blue a storm tower right there; alpha how far the paint
/// replaces the preset's, so a transparent pixel leaves the preset's random clouds. The map stays put while the wind
/// carries the cloud noise through it. Packed by <see cref="Pack"/> into the shaders' <c>cloud_map</c>.
/// </summary>
public sealed class CloudMap
{
    public string Id { get; set; } = "";
    /// <summary>The image's file name, beside the map's json.</summary>
    public string Image { get; set; } = "";
    /// <summary>The world point (x, z) under the image's centre, in metres.</summary>
    public float[] Center { get; set; } = [0f, 0f];
    /// <summary>Edge length of the square the image covers, in metres.</summary>
    public float Size { get; set; } = 40000f;
    /// <summary>Scales the paint's alpha: 0 turns the map off, 1 as painted.</summary>
    public float Strength { get; set; } = 1f;

    /// <summary>Centre x, z, one over the size, strength.</summary>
    public float[] Pack()
    {
        float[] c = Center is { Length: >= 2 } v ? v : [0f, 0f];
        return [c[0], c[1], 1f / MathF.Max(Size, 1f), MathF.Max(Strength, 0f)];
    }
}
