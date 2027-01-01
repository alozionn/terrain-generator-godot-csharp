using Godot;
using Skies;

namespace Terrain;

/// <summary>
/// Gives the <see cref="Skyscape"/> what the level's lighting preset asks for (`sky.volumetric`) and the level's cloud map,
/// again whenever the terrain lights the scene. In the tree after both. Neither the terrain nor the sky knows the other.
/// </summary>
public partial class LevelSky : Node
{
    /// <summary>The terrain on show; a scene with several hands over the next one here.</summary>
    [Export]
    public Terrain Terrain
    {
        get;
        set
        {
            if (value == field) return;
            field?.Lit -= Follow;
            field = value;
            field?.Lit += Follow;
            Follow();
        }
    }
    [Export] public Skyscape Sky { get; set; }

    /// <summary>The cloud map laid over the level, "" for none.</summary>
    public string CloudMapShown { get; private set; } = "";

    DirectionalLight3D _skySun;
    (string Sky, string Clouds) _shown = ("", "");
    // WHY: what the scene had before a level's own sky, given back by the next level without one
    (SkySettings Look, bool DriveSunLight, DirectionalLight3D Sun)? _scene;
    bool _off;

    public override void _Ready()
    {
        _skySun = new DirectionalLight3D { Visible = false };
        AddChild(_skySun);
        Follow();
    }

    public override void _ExitTree() => Terrain?.Lit -= Follow;

    void Follow()
    {
        if (_skySun == null || Terrain?.Lighting is not { } lighting) return;
        Show(lighting.Sky);
        ShowCloudMap();
    }

    /// <summary>Takes the level's cloud map again, for a game that changed it.</summary>
    public void ShowCloudMap()
    {
        string map = Terrain?.Level?.CloudMap ?? "";
        if (map == CloudMapShown) return;
        CloudMapShown = map;
        Sky.SetCloudMap(map == "" ? null : $"{Terrain.DataRoot}/cloudmaps/{map}.json");
    }

    /// <summary>To call after changing the sky's settings: a sky with a sun direction must not turn the light of the level.</summary>
    public void PickSun()
    {
        if (_scene is { } scene) Sky.Sun = Sky.Settings.SunYaw != null ? _skySun : scene.Sun;
    }

    void Show(SkyDefinition wanted)
    {
        string sky = Existing($"{Terrain.DataRoot}/skies/", wanted.Volumetric);
        string clouds = sky == "" ? "" : Existing(Skyscape.CloudFolder, wanted.CloudStyle);
        // WHY: the terrain lights the scene again for every new seed or palette, and a sky changed by hand stays through that
        if (_shown != (sky, clouds))
        {
            _shown = (sky, clouds);
            var scene = _scene ?? (Sky.Settings, Sky.DriveSunLight, Sky.Sun);
            Sky.Apply(scene.Look);
            (Sky.DriveSunLight, Sky.Sun) = (scene.DriveSunLight, scene.Sun);
            _scene = sky == "" ? null : scene;
            if (sky != "")
            {
                Sky.LoadSky(sky);
                if (clouds != "") Sky.LoadClouds(clouds);
                // WHY: the preset lights the level; a sky with a sun of its own (a sunset behind moonlit houses) only shows it
                Sky.DriveSunLight = false;
                PickSun();
            }
        }
        // WHY: a sky the preset doesn't ask for would light a level that is lit all round by one colour
        bool off = sky == "" && !string.IsNullOrEmpty(wanted.Ambient) && !wanted.Reflects;
        if (off != _off) Sky.SetActive(!(_off = off));
    }

    /// <summary>The path of a file a preset names, "" if it names none or the file is missing.</summary>
    static string Existing(string folder, string id)
    {
        if (string.IsNullOrEmpty(id)) return "";
        string path = $"{folder}{id}.json";
        if (FileAccess.FileExists(path)) return path;
        GD.PushError($"[LevelSky] missing file: {path}");
        return "";
    }
}
