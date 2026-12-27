using Godot;

namespace Terrain;

/// <summary>
/// The ground texture set loaded into memory: one packed albedo+height and normal+roughness image per texture id,
/// all the same size, plus the texture arrays the ground shader samples. Files load through the importer (so exports
/// work); entries with only "procedural" colours become noise stand-ins of the same size.
/// </summary>
internal sealed class GroundTextures
{
    /// <summary>The ground shader blends up to this many textures.</summary>
    public const int MaxTextures = GroundMaps.Slots;
    /// <summary>Roughness of the procedural stand-ins, whose normals are flat.</summary>
    public const float ProceduralRoughness = 0.85f;

    readonly List<(string id, Image albedoHeight, Image normalRoughness, float uvScale)> _entries = [];
    readonly Dictionary<string, int> _ids = [];

    public IReadOnlyDictionary<string, int> Ids => _ids;
    public int Count => _entries.Count;
    public Image AlbedoHeight(int i) => _entries[i].albedoHeight;
    public Image NormalRoughness(int i) => _entries[i].normalRoughness;
    public float UvScale(int i) => _entries[i].uvScale;
    public string Id(int i) => _entries[i].id;

    public Texture2DArray AlbedoArray { get; private set; }
    public Texture2DArray NormalArray { get; private set; }
    /// <summary>Repeats per metre, padded to <see cref="MaxTextures"/>.</summary>
    public float[] UvScales { get; private set; } = new float[MaxTextures];
    /// <summary>Rock layers per metre and their shade, padded to <see cref="MaxTextures"/>.</summary>
    public float[] Strata { get; private set; } = new float[MaxTextures];
    public float[] StrataShade { get; private set; } = new float[MaxTextures];
    public float MipBias { get; private set; }
    public float NormalStrength { get; private set; } = 1f;
    public float CliffSharpness { get; private set; } = 4f;
    public float FarScale { get; private set; }
    public Vector2 FarBlend { get; private set; }
    /// <summary>Height-blend softness per texture, padded to <see cref="MaxTextures"/>: the shader blends a pixel with
    /// the
    /// softness of the textures there, weighted by how much each shows.</summary>
    public float[] BlendDepths { get; private set; } = new float[MaxTextures];
    /// <summary>
    /// Hex tiling grid cells per repeat per texture (0 = plain), padded to <see cref="MaxTextures"/>.
    /// </summary>
    public float[] HexTiling { get; private set; } = new float[MaxTextures];
    /// <summary>Degrees each hex-tiled copy may turn per texture, padded to <see cref="MaxTextures"/>.</summary>
    public float[] HexTurn { get; private set; } = new float[MaxTextures];
    /// <summary>
    /// Every texture is a procedural stand-in: no normal detail anywhere, so the ground can use ground_flat.gdshader.
    /// </summary>
    public bool Flat { get; private set; }

    public static GroundTextures Load(TextureSetDefinition set)
    {
        var started = Time.GetTicksMsec();
        var t = new GroundTextures 
        {
            MipBias = set.MipBias, NormalStrength = set.NormalStrength,
            CliffSharpness = set.CliffSharpness, FarScale = set.FarScale,
            // WHY: smoothstep between equal edges is undefined
            FarBlend = set.FarBlend is [var from, var to] && to > from ? new Vector2(from, to) : new Vector2(30, 90),
        };
        Array.Fill(t.BlendDepths, set.BlendDepth);
        if (set.Textures.Count > MaxTextures)
            GD.PushWarning($"[Terrain] {set.Textures.Count} ground textures; only the first {MaxTextures} are used");

        int size = 0;
        var pending = new List<(GroundTextureDefinition def, Image alb, Image nrm)>();
        foreach (var def in set.Textures.Take(MaxTextures))
        {
            Image alb = null, nrm = null;
            if (!string.IsNullOrEmpty(def.AlbedoHeight))
            {
                alb = LoadImage(def.AlbedoHeight);
                nrm = LoadImage(def.NormalRoughness);
                if (alb == null || nrm == null) GD.PushError($"[Terrain] could not load texture '{def.Id}'");
                else size = Math.Max(size, alb.GetWidth());
            }
            pending.Add((def, alb, nrm));
        }
        if (size == 0) size = 512;
        t.Flat = pending.All(p => p.alb == null || p.nrm == null);

        foreach (var (def, a, n) in pending)
        {
            Image alb = a, nrm = n;
            if (alb == null || nrm == null) (alb, nrm) = Procedural(def, size);
            foreach (var img in new[] { alb, nrm })
            {
                img.Convert(Image.Format.Rgba8);
                if (img.GetWidth() != size) img.Resize(size, size, Image.Interpolation.Bilinear);
                img.GenerateMipmaps();
            }
            t._ids[def.Id] = t._entries.Count;
            t.UvScales[t._entries.Count] = def.UvScale;
            t.Strata[t._entries.Count] = def.Strata;
            t.StrataShade[t._entries.Count] = def.StrataShade;
            t.BlendDepths[t._entries.Count] = def.BlendDepth ?? set.BlendDepth;
            t.HexTiling[t._entries.Count] = def.HexTiling;
            t.HexTurn[t._entries.Count] = def.HexTurn;
            t._entries.Add((def.Id, alb, nrm, def.UvScale));
        }

        if (t._entries.Count > 0)
        {
            t.AlbedoArray = new Texture2DArray();
            t.AlbedoArray.CreateFromImages([.. t._entries.Select(e => e.albedoHeight)]);
            t.NormalArray = new Texture2DArray();
            t.NormalArray.CreateFromImages([.. t._entries.Select(e => e.normalRoughness)]);
        }
        int procedural = pending.Count(p => p.alb == null || p.nrm == null);
        GD.Print($"[Terrain] ground textures: {t.Count} at {size}² ({procedural} procedural), " +
                 $"{Time.GetTicksMsec() - started} ms");
        return t;
    }

    /// <summary>Each texture's average linear colour, by index: its smallest mip.</summary>
    public System.Numerics.Vector3[] AverageColours()
    {
        var colours = new System.Numerics.Vector3[Count];
        for (int i = 0; i < colours.Length; i++)
        {
            var small = (Image)AlbedoHeight(i).Duplicate();
            small.Resize(1, 1, Image.Interpolation.Trilinear);
            var c = small.GetPixel(0, 0).SrgbToLinear();
            colours[i] = new System.Numerics.Vector3(c.R, c.G, c.B);
        }
        return colours;
    }

    static Image LoadImage(string path)
    {
        var img = ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path)?.GetImage() : null;
        if (img != null && img.IsCompressed()) img.Decompress();
        return img;
    }

    /// <summary>
    /// The noise stand-in (<see cref="ProceduralTexture"/>, built in C# and handed over whole); flat normal, fairly
    /// rough.
    /// </summary>
    static (Image alb, Image nrm) Procedural(GroundTextureDefinition def, int size)
    {
        var a = LevelJson.ParseColor(def.Procedural.Length > 0 ? def.Procedural[0] : "#808080");
        var b = LevelJson.ParseColor(def.Procedural.Length > 1 ? def.Procedural[1] : def.Procedural.Length > 0
            ? def.Procedural[0] : "#606060");
        // WHY: seeded from the id: string.GetHashCode changes every run
        var alb = Image.CreateFromData(size, size, false, Image.Format.Rgba8,
            ProceduralTexture.AlbedoHeight(a, b, size, Seeds.Derive(0, def.Id)));
        var nrm = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        nrm.Fill(new Color(0.5f, 0.5f, 1f, ProceduralRoughness));
        return (alb, nrm);
    }
}
