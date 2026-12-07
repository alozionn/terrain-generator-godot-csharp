using System.Globalization;
using Godot;

namespace Terrain;

/// <summary>
/// Headless review: generates a level and writes height, bands, zones, temperature, moisture and biome images (and the
/// layout graph's plan for a layout with one), then quits.
/// godot --headless --path . res://src/dev/stage_capture.tscn -- --level res://data/levels/x.json --out C:/somewhere
/// [--seed 5] [--palette id]
/// </summary>
public partial class StageCapture : Node
{
    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        string Arg(string name, string fallback)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        string levelPath = Arg("--level", "res://data/levels/harbour_village.json");
        string outDir = Arg("--out", "user://captures");
        string root = Arg("--data", "res://data");
        var level = Read<LevelDefinition>(levelPath);
        if (args.Contains("--seed")) level.Seed = uint.Parse(Arg("--seed", "1"), CultureInfo.InvariantCulture);
        if (args.Contains("--palette")) level.Palette = Arg("--palette", level.Palette);
        var layout = Read<LayoutDefinition>($"{root}/layouts/{level.Layout}.json");
        var palette = Read<PaletteDefinition>($"{root}/palettes/{level.Palette}.json");

        var sets = level.Foliage.Select(id => Read<FoliageSetDefinition>($"{root}/foliage/sets/{id}.json")).ToList();
        var result = LevelGenerator.Generate(level, layout, palette, sets);
        string name = $"{level.Id}_s{level.Seed}";
        SaveImages(result.World, palette, $"{outDir}/{name}", level.Palette);
        Report(result, name);
        GetTree().Quit();
    }

    static T Read<T>(string path) where T : class, new() => LevelJson.Deserialize<T>(FileAccess.GetFileAsString(path));

    static void SaveImages(WorldData w, PaletteDefinition palette, string prefix, string paletteId)
    {
        DirAccess.MakeDirRecursiveAbsolute(prefix.GetBaseDir());
        int scale = StageImages.DefaultScale(w);
        Save(StageImages.Height(w, scale), $"{prefix}_height.png");
        Save(StageImages.Bands(w, palette, scale), $"{prefix}_bands_{paletteId}.png");
        Save(StageImages.Zones(w, palette, scale), $"{prefix}_zones.png");
        Save(StageImages.Hillshade(w, scale), $"{prefix}_hillshade.png");
        Save(StageImages.Temperature(w, scale), $"{prefix}_temperature.png");
        Save(StageImages.Moisture(w, scale), $"{prefix}_moisture.png");
        Save(StageImages.Biomes(w, scale), $"{prefix}_biomes.png");
        if (w.Plan != null) Save(StageImages.Plan(w, palette, scale), $"{prefix}_plan.png");
        for (int b = 0; b < w.BiomeIds.Length; b++)
        {
            int regions = w.RegionBiome.Count(x => x == b);
            GD.Print($"  biome {w.BiomeIds[b]}: {regions} regions, colour {StageImages.BiomeColor(w.BiomeIds[b])}");
        }
    }

    static void Report(GenerationResult result, string name)
    {
        var w = result.World;
        GD.Print($"[StageCapture] {name}: {w.Cells}x{w.Cells} cells, " +
                 $"height {w.Height.Min():F2}..{w.Height.Max():F2} m");
        if (w.Plan is { } plan)
        {
            GD.Print($"  graph: {plan.Turns} quarter turns{(plan.Mirrored ? ", mirrored" : "")}, " +
                     $"attempt {plan.Attempt + 1}, main route {string.Join(" > ", plan.MainRoute)}");
            foreach (var p in plan.Places)
            {
                string content = string.IsNullOrEmpty(p.Content) ? "" : ", " + p.Content;
                GD.Print($"  place {p.Id} ({p.Role}{content}): ({p.Centre.X:F0}, {p.Centre.Y:F0}) r {p.Radius:F0} " +
                         $"floor {p.Height:F1}, ground {w.HeightAt(p.Centre.X, p.Centre.Y):F2}");
            }
            foreach (var note in plan.Notes) GD.Print("  " + note);
        }
        foreach (var z in result.Zones)
        {
            int cx = Math.Clamp(z.Origin[0] + z.Cells[0] / 2, 0, w.Cells - 1),
                cz = Math.Clamp(z.Origin[1] + z.Cells[1] / 2, 0, w.Cells - 1);
            GD.Print($"  zone {z.Id}: centre cell ({cx},{cz}) h {w.CellHeight(cx, cz):F2} " +
                     $"band {w.BandNames[w.CellBand(cx, cz)]}");
        }
        GD.Print(result.Issues.Count == 0 ? "  no issues" : "  ISSUES:\n    " + string.Join("\n    ", result.Issues));
    }

    static void Save(StageImages.Rgb img, string path)
    {
        var image = Image.CreateFromData(img.Width, img.Height, false, Image.Format.Rgb8, img.Pixels);
        var err = image.SavePng(path);
        if (err != Error.Ok) GD.PushError($"[StageCapture] {path}: {err}");
    }
}
