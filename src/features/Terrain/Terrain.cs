using Godot;

namespace Terrain;

/// <summary>
/// The terrain node. Fully described by a <see cref="LevelDefinition"/>: <see cref="Apply"/> one, or
/// <see cref="LoadLevel"/> from JSON. Layouts, palettes and the ground texture set are looked up under
/// <see cref="DataRoot"/>. Generation runs in plain C#; this node draws the ground, foliage, the playable-cell grid and
/// placed buildings, bakes the decor shadows for the level's lighting preset, and points <see cref="Sun"/> and
/// <see cref="Environment"/> (Terrain.Lighting.cs).
/// </summary>
[GlobalClass]
public partial class Terrain : Node3D
{
    [Export(PropertyHint.File, "*.json")]
    public string LevelPath { get; set; } = "res://data/levels/harbour_village.json";
    [Export(PropertyHint.Dir)] public string DataRoot { get; set; } = "res://data";

    /// <summary>Optional: the sun the level's lighting preset points and colours.</summary>
    [Export] public DirectionalLight3D Sun { get; set; }
    /// <summary>Optional: the environment whose sky, ambient light and fog the preset sets.</summary>
    [Export] public WorldEnvironment Environment { get; set; }

    GroundTextures _textures;
    readonly Dictionary<string, GroundTextures> _textureSets = [];
    GroundRenderer _ground, _beyond;
    FoliageInstancer _foliage;
    ZoneGrid _grid;
    FoliageMeshSetDefinition _meshes;
    Placements _placements;
    bool _reloadMeshes, _making;
    ShaderMaterial _shapeMaterial;
    // WHY: a layout handed to Apply instead of the level's file (the layout editor's unsaved one); rerolls keep it
    LayoutDefinition _layoutOverride;

    /// <summary>
    /// Profiling: foliage meshes whose id starts with one of these are generated but not drawn (the demo's --skip).
    /// </summary>
    public string[] HiddenFoliage { get; set; } = [];

    /// <summary>Draws a palette's grass as blades; off, the foliage sets' grass clumps show instead. Applies on the next load.</summary>
    public bool BladeGrass { get; set; } = true;
    /// <summary>The level's blades; null without "grass" in its palette, without compute, or with <see cref="BladeGrass"/> off.</summary>
    public GrassField Grass { get; private set; }

    /// <summary>
    /// Scales every foliage mesh's version distances (lightBeyond); large values keep full detail. The
    /// meshes are rebuilt with it on the next level load. The demo sets it to compare switch distances in motion.
    /// </summary>
    public float VersionScale
    {
        get;
        set { _reloadMeshes |= field != value; field = value; }
    } = 1f;

    public LevelDefinition Level { get; private set; }
    public PaletteDefinition Palette { get; private set; }
    public LayoutDefinition Layout { get; private set; }
    public WorldData World { get; private set; }
    /// <summary>What is drawn and planted: <see cref="World"/>, with the first metres of the land beyond it if it has any.</summary>
    public WorldData Drawn => World?.Apron ?? World;
    /// <summary>The paint of <see cref="Drawn"/>.</summary>
    public GroundMaps Ground { get; private set; }
    /// <summary>What grows on <see cref="Drawn"/>, in the map's metres.</summary>
    public FoliageResult Foliage { get; private set; }
    public LightingDefinition Lighting { get; private set; }
    /// <summary>Baked decor shadow on the ground (1 lit, 0 shadowed).</summary>
    public ShadowMap Shadows { get; private set; }
    public IReadOnlyList<string> Issues { get; private set; } = [];
    /// <summary>
    /// The level's zones followed by the boards its layout graph laid out (indices match the world's cell zones).
    /// </summary>
    public IReadOnlyList<ZoneDefinition> Zones { get; private set; } = [];
    /// <summary>The level's placements followed by its layout graph's set pieces.</summary>
    public IReadOnlyList<PlacementDefinition> Placements { get; private set; } = [];

    public bool ShowGrid
    {
        get;
        set { field = value; _grid?.SetVisible(value && !ShapeOnly); }
    } = true;

    /// <summary>
    /// Shows the land's shape alone: plain clay under a 1 m and 10 m grid, with nothing growing or standing on it.
    /// </summary>
    public bool ShapeOnly
    {
        get;
        set { field = value; ShowShape(); }
    }

    /// <summary>Raised after every successful generate, and on <see cref="Resume"/>.</summary>
    public event Action Generated;
    /// <summary>Raised whenever a lighting preset was put on <see cref="Sun"/> and <see cref="Environment"/>.</summary>
    public event Action Lit;

    public override void _Ready()
    {
        // WHY: another terrain on the same environment may light it before this one does
        _scene = (Godot.Environment)Environment?.Environment?.Duplicate();
        if (!string.IsNullOrEmpty(LevelPath)) LoadLevel(LevelPath);
    }

    public void LoadLevel(string path) => Apply(Read<LevelDefinition>(path));

    /// <summary>Generates and redraws everything for this level, where the node stands now: place it first.</summary>
    /// <param name="layout">Use this layout instead of reading the level's layout file (and keep using it for rerolls
    /// and palette changes until the next level without one).</param>
    public void Apply(LevelDefinition level, LayoutDefinition layout = null) =>
        Make(level, layout, new Pace()).GetAwaiter().GetResult();

    /// <summary><see cref="Apply"/> while the game goes on drawing; cover the scene, which shows the land half made.</summary>
    public async Task ApplyAsync(LevelDefinition level, LayoutDefinition layout = null)
    {
        if (_making) throw new InvalidOperationException("this terrain is still making a land");
        _making = true;
        try { await Make(level, layout, new Pace(GetTree())); }
        finally { _making = false; }
    }

    async Task Make(LevelDefinition level, LayoutDefinition layout, Pace pace)
    {
        if (level == null) return;
        _layoutOverride = layout;
        layout ??= Read<LayoutDefinition>($"{DataRoot}/layouts/{level.Layout}.json");
        var palette = Read<PaletteDefinition>($"{DataRoot}/palettes/{level.Palette}.json");
        if (layout == null || palette == null) return;

        string textureSet = string.IsNullOrEmpty(palette.Textures) ? "textures" : palette.Textures;
        if (!_textureSets.TryGetValue(textureSet, out _textures))
            _textureSets[textureSet] = _textures = GroundTextures.Load(
                Read<TextureSetDefinition>($"{DataRoot}/ground/{textureSet}.json") ?? new TextureSetDefinition());
        if (_ground == null || _reloadMeshes)
        {
            _ground ??= new GroundRenderer(this);
            _foliage ??= new FoliageInstancer(this);
            _meshes = Read<FoliageMeshSetDefinition>($"{DataRoot}/foliage/meshes.json") ?? new FoliageMeshSetDefinition();
            await _foliage.LoadMeshes(_meshes, VersionScale, pace);
        }
        _reloadMeshes = false;
        var sets = ReadSets(level.Foliage);
        string lightingId = string.IsNullOrEmpty(level.Lighting) ? "default" : level.Lighting;
        var lighting = Read<LightingDefinition>($"{DataRoot}/lighting/{lightingId}.json") ?? new LightingDefinition();

        var started = Time.GetTicksMsec();
        var land = layout.Land == null ? null
            : PaintedLand.Parse(layout.Land, FileAccess.GetFileAsBytes($"{DataRoot}/layouts/{level.Layout}.land"));
        var result = await pace.Work(() => LevelGenerator.Generate(level, layout, palette, sets, land));
        var drawn = result.World.Apron ?? result.World;
        var painted = await pace.Work(() => GroundMaps.Build(drawn, palette, _textures.Ids, level.Seed, sets));
        var occupied = drawn.CellMask(result.Placements.Where(p => p.At.Length == 0)
            .Select(p => (p.Cell[0], p.Cell[1], p.Cells[0], p.Cells[1])));
        var grown = await pace.Work(() => FoliageStage.Run(drawn, sets, level.Seed, occupied, result.Instances));
        if (layout.Surround is { } beyond && drawn != result.World)
        {
            var wild = ReadSets(beyond.Foliage);
            var far = await pace.Work(() => FoliageStage.Run(drawn, wild, Seeds.Derive(level.Seed, "surround"), occupied));
            SurroundStage.Blend(result.World, grown, far);
        }
        Level = level;
        Layout = layout;
        Palette = palette;
        Lighting = lighting;
        World = result.World;
        Issues = result.Issues;
        Zones = result.Zones;
        Placements = result.Placements;
        Ground = painted;
        Foliage = grown;
        var generated = Time.GetTicksMsec();
        await BakeShadows(pace);
        var baked = Time.GetTicksMsec();

        // WHY: headless and the Compatibility renderer have no compute: the clumps stay
        var grass = BladeGrass && RenderingServer.GetRenderingDevice() != null ? palette.Grass : null;
        bool[] grows = [.. _textures.Ids.OrderBy(t => t.Value).Select(t => palette.Grass?.Textures.Contains(t.Key) == true)];
        var board = await pace.Work(() => new PlayableField(Drawn, level.Seed));
        var sun = new LawnLight(lighting.Sun.ToSun(), level.Seed, [.. Enumerable.Range(0, grows.Length).Where(i => grows[i])], board);
        float[] lift = palette.Grass == null ? []
            : await pace.Work(() => LawnPaint.Apply(Drawn, Ground, Foliage, palette.Grass, sun));
        // WHY: first, as it also eases the paint at the edge of the land drawn here
        var plants = await WithBeyond(level.Seed, pace);
        _ground.Solid = World;
        await _ground.Build(Drawn, Ground, _textures, pace, Foliage);
        await _foliage.Build(plants, pace, HiddenFoliage, grass == null ? null : GrassMaps.Replaced(grass, _meshes));
        FieldMaps.Apply(Drawn, new Vector2(GlobalPosition.X, GlobalPosition.Z), level.Seed);
        await pace.Breathe();
        var blades = grass == null ? null : new GrassPaint(grows, _textures.AverageColours(), lift, board, grass, level.Seed);
        await GrowGrass(grass, blades, pace);
        await pace.Breathe();
        _grid ??= new ZoneGrid(this);
        _grid.Build(World, Zones);
        _placements ??= new Placements(this);
        await _placements.Build(World, Placements, pace);
        ShowShape();
        (Visible, ProcessMode) = (true, ProcessModeEnum.Inherit);
        ApplyLighting();

        int regions = World.RegionBiome.Count(b => b >= 0);
        GD.Print($"[Terrain] '{level.Id}' seed {level.Seed}: {World.Cells}x{World.Cells} cells, " +
                 $"{World.Samples}² samples, {Foliage.Count} foliage, {regions} regions in {World.BiomeIds.Length} " +
                 $"biomes, generate {generated - started} ms, shadow bake {baked - generated} ms, " +
                 $"upload {Time.GetTicksMsec() - baked} ms");
        if (World.Plan is { } plan)
        {
            int pockets = plan.Places.Count(p => p.Role == PlaceRole.Pocket);
            GD.Print($"[Terrain] layout graph: {plan.Turns} quarter turns{(plan.Mirrored ? ", mirrored" : "")}, " +
                     $"attempt {plan.Attempt + 1}, {plan.Places.Count} places ({pockets} pockets), " +
                     $"main route {string.Join(" > ", plan.MainRoute)}");
            foreach (var note in plan.Notes) GD.Print($"[Terrain] {note}");
        }
        foreach (var issue in Issues) GD.PushWarning($"[Terrain] {issue}");
        Generated?.Invoke();
    }

    void ShowShape()
    {
        if (World == null) return;
        _shapeMaterial ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://src/features/Terrain/surface/ground_grid.gdshader") };
        _ground.Cover(ShapeOnly ? _shapeMaterial : null);
        _beyond?.Cover(ShapeOnly ? _shapeMaterial : null);
        _foliage.Visible = !ShapeOnly;
        _placements.Visible = !ShapeOnly;
        Grass?.Visible = !ShapeOnly;
        _grid.SetVisible(ShowGrid && !ShapeOnly);
    }

    /// <summary>
    /// Takes the level out of the scene but keeps it, so another Terrain can show its own until <see cref="Resume"/>.
    /// </summary>
    public void Suspend() => (Visible, ProcessMode) = (false, ProcessModeEnum.Disabled);

    /// <summary>Brings a suspended level back at once, with its light and what its shaders read.</summary>
    public void Resume()
    {
        if (World == null) return;
        (Visible, ProcessMode) = (true, ProcessModeEnum.Inherit);
        ShareShadows();
        FieldMaps.Apply(Drawn, new Vector2(GlobalPosition.X, GlobalPosition.Z), Level.Seed);
        ApplyLighting();
        Generated?.Invoke();
    }

    /// <summary>Same level, new seed.</summary>
    public void Reroll(uint seed)
    {
        if (Level == null) return;
        Level.Seed = seed;
        Apply(Level, _layoutOverride);
    }

    /// <summary>Same layout and seed, different palette.</summary>
    public void SetPalette(string id)
    {
        if (Level == null) return;
        Level.Palette = id;
        Apply(Level, _layoutOverride);
    }

    public void SaveLevel(string path)
    {
        using var f = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        f?.StoreString(LevelJson.Serialize(Level));
    }

    /// <summary>
    /// A foliage mesh (its id in meshes.json) for an object the game owns: it sways and shades like the island's own.
    /// </summary>
    public Mesh FoliageMesh(string id) => _foliage?.Mesh(id);

    /// <summary>The node placed for a level placement (by its id), or null.</summary>
    public Node3D PlacedNode(string id) => _placements?.Node(id);

    /// <summary>World-space position of a cell's centre, on the ground.</summary>
    public Vector3 CellCentre(int cx, int cz)
    {
        float x = (cx + 0.5f) * World.CellSize, z = (cz + 0.5f) * World.CellSize;
        return ToGlobal(new Vector3(x, World.HeightAt(x, z), z));
    }

    /// <summary>Cell under a world-space point, or (-1, -1) off the map.</summary>
    public Vector2I CellAt(Vector3 global)
    {
        var p = ToLocal(global);
        int cx = (int)Mathf.Floor(p.X / World.CellSize), cz = (int)Mathf.Floor(p.Z / World.CellSize);
        bool off = cx < 0 || cz < 0 || cx >= World.Cells || cz >= World.Cells;
        return off ? new Vector2I(-1, -1) : new Vector2I(cx, cz);
    }

    internal T Read<T>(string path) where T : class, new()
    {
        if (!FileAccess.FileExists(path))
        {
            GD.PushError($"[Terrain] missing file: {path}");
            return null;
        }
        try { return LevelJson.Deserialize<T>(FileAccess.GetFileAsString(path)); }
        catch (Exception e)
        {
            GD.PushError($"[Terrain] {path}: {e.Message}");
            return null;
        }
    }
}
