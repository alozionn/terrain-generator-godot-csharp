using System.Globalization;
using Godot;
using Ocean;

namespace Terrain;

/// <summary>
/// Rivers and lakes that come with a model: a mesh whose only material is named <c>Water_*</c> is drawn as inland water, in a
/// look of <c>data/water</c>. <c>--water look</c>, <c>--sea-style style</c>, <c>--reflections x</c> and the panel change them.
/// </summary>
public partial class DemoRoot
{
    const string WaterPrefix = "Water_";
    /// <summary>Null: by the light the model was made for, the rest of its material's name (<c>Water_Day</c>).</summary>
    string _waterLook;
    /// <summary>Null: as the preset sets it.</summary>
    WaterStyle? _seaStyle;
    /// <summary>Null: as each look, or the sea's preset, sets it.</summary>
    float? _reflections, _seaReflections;

    void ReadWaterFlags(Func<string, string> arg)
    {
        if (arg("--water") is { } look)
        {
            if (DataIds("water").Contains(look)) _waterLook = look;
            else GD.PushError($"--water: no look '{look}'; there are {string.Join(", ", DataIds("water"))}");
        }
        if (arg("--sea-style") is { } name)
        {
            if (Enum.TryParse(name, ignoreCase: true, out WaterStyle style) && Enum.IsDefined(style)) _seaStyle = style;
            else GD.PushError($"--sea-style: no style '{name}'; there are {string.Join(", ", Enum.GetNames<WaterStyle>())}");
        }
        if (arg("--reflections") is { } amount)
        {
            if (float.TryParse(amount, CultureInfo.InvariantCulture, out float r)) _reflections = _seaReflections = r;
            else GD.PushError($"--reflections: '{amount}' is not a number");
        }
    }

    /// <summary>The level's inland waters, looked up anew: a level load frees the old ones a frame late.</summary>
    List<InlandWater> Inland() => [.. PlacedMeshes().OfType<InlandWater>()];

    IEnumerable<MeshInstance3D> PlacedMeshes() => _terrain.Placements.Select(p => _terrain.PlacedNode(p.Id)).OfType<Node3D>()
        .SelectMany(model => model.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>());

    void FitInlandWater()
    {
        foreach (var part in PlacedMeshes().Where(p => p is not InlandWater).ToArray())
        {
            var names = Enumerable.Range(0, part.Mesh?.GetSurfaceCount() ?? 0).Select(s => MaterialName(part.Mesh, s)).ToArray();
            if (!names.Any(n => n.StartsWith(WaterPrefix, StringComparison.Ordinal))) continue;
            if (names.Length > 1)
            {
                GD.PushWarning($"{part.Name}: water shares a mesh with {names.Length - 1} other materials; give it one of its own");
                continue;
            }
            var water = new InlandWater { Name = part.Name, Mesh = part.Mesh, Transform = part.Transform };
            part.ReplaceBy(water);
            part.Free();
        }
        ShowInlandWater();
        if (_seaStyle != null || _seaReflections != null) ShowSea();
    }

    static string MaterialName(Mesh mesh, int surface) => mesh.SurfaceGetMaterial(surface)?.ResourceName ?? "";

    void ShowInlandWater()
    {
        foreach (var water in Inland())
        {
            var look = InlandWaterConfig.Parse(FileAccess.GetFileAsString($"res://data/water/{LookOf(water)}.json"));
            if (_reflections is { } amount) look.Surface["reflections"] = OceanConfigJson.Number(amount);
            water.Apply(look);
        }
    }

    string LookOf(InlandWater water) =>
        _waterLook ?? (MaterialName(water.Mesh, 0) == "Water_Day" ? "storybook_day" : "storybook");

    void ShowSea()
    {
        if (Sea() is not { Visible: true } ocean) return;
        var sea = ocean.Snapshot();
        if (_seaStyle is { } style) sea.Surface["style"] = OceanConfigJson.Number((int)style);
        if (_seaReflections is { } amount) sea.Surface["reflections"] = OceanConfigJson.Number(amount);
        ocean.Apply(sea);
    }

    global::Ocean.Ocean Sea() => GetNodeOrNull<global::Ocean.Ocean>("Ocean");

    List<Parameter> WaterOptions() =>
    [
        Parameter.Enum("water_look", "River and lake look", "", 0, DataIds("water"),
            () => Inland() is [var first, ..] ? LookOf(first) : "",
            v => { _waterLook = v; ShowInlandWater(); }),
        Parameter.Float("reflections", "Inland reflections", "", 1,
            () => _reflections ?? (Inland() is [var first, ..] ? Reflections(first.Config.Surface) : 0f),
            v => { _reflections = v; ShowInlandWater(); }, 0, 4, 0.05),
        Parameter.Enum("sea_style", "Sea style", "", 2, Enum.GetNames<WaterStyle>(),
            () => $"{(Sea()?.Config.Surface.TryGetValue("style", out var set) == true
                && InlandWaterConfig.TryStyle(set, out var style) ? style : default)}",
            v => { _seaStyle = Enum.Parse<WaterStyle>(v); ShowSea(); }),
        Parameter.Float("sea_reflections", "Sea reflections", "", 3,
            () => Sea() is { } sea ? Reflections(sea.Config.Surface) : 0f,
            v => { _seaReflections = v; ShowSea(); }, 0, 4, 0.05),
    ];

    static float Reflections(Dictionary<string, System.Text.Json.JsonElement> surface) =>
        surface.TryGetValue("reflections", out var set) && OceanConfigJson.TryNumber(set, out float amount) ? amount : 0f;
}
