using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Terrain.Tests;

public partial class WaterLookTests
{
    [GeneratedRegex(@"^uniform \w+ (\w+)", RegexOptions.Multiline)] private static partial Regex Uniform { get; }

    /// <summary>An unknown name would be ignored in silence.</summary>
    [Test]
    public async Task Looks_name_a_known_style_and_only_uniforms_the_water_shader_has()
    {
        var known = Directory.GetFiles(Shaders(), "*.gdshaderinc")
            .SelectMany(f => Uniform.Matches(File.ReadAllText(f))).Select(m => m.Groups[1].Value).ToHashSet();
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "data", "water"), "*.json");
        await Assert.That(files).IsNotEmpty();
        var lenient = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        foreach (var file in files)
        {
            var look = JsonElement.Parse(File.ReadAllText(file), lenient);
            await Assert.That(look.GetProperty("kind").GetString()).IsIn("river", "lake");
            await Assert.That(look.GetProperty("style").GetString()).IsIn("natural", "painted");
            if (!look.TryGetProperty("surface", out var surface)) continue;
            await Assert.That(surface.EnumerateObject().Select(p => p.Name).Where(n => !known.Contains(n))).IsEmpty();
        }
    }

    static string Shaders([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here) ?? "", "../Ocean/surface/include");
}
