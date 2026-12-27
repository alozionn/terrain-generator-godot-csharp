#nullable enable
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Terrain;

/// <summary>
/// JSON (de)serialisation of level, layout and palette files: camelCase, comments allowed, unknown fields ignored,
/// missing fields keep defaults.
/// </summary>
public static class LevelJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static T Deserialize<T>(string json) where T : new() =>
        JsonSerializer.Deserialize<T>(json, Options) ?? new T();

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    static readonly JsonSerializerOptions CompactOptions =
        new(Options) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Like <see cref="Serialize{T}"/>, but leaves out every field that holds its default (a fresh object's value, list
    /// items against a fresh item) and keeps number arrays on one line, so a file a tool writes reads like one written
    /// by hand. Reads back the same, since missing fields keep their defaults.
    /// </summary>
    public static string SerializeCompact<T>(T value)
    {
        var node = JsonSerializer.SerializeToNode(value, CompactOptions);
        if (node != null) Prune(node, typeof(T));
        string json = node?.ToJsonString(CompactOptions) ?? "null";
        return System.Text.RegularExpressions.Regex.Replace(json, @"\[\s*(-?[\d.eE+-]+(?:\s*,\s*-?[\d.eE+-]+)*)\s*\]",
            m => "[" + string.Join(", ", m.Groups[1].Value.Split(',').Select(s => s.Trim())) + "]");
    }

    static void Prune(System.Text.Json.Nodes.JsonNode node, Type type)
    {
        if (node is System.Text.Json.Nodes.JsonArray array)
        {
            var item = type.IsArray ? type.GetElementType() : type.IsGenericType ? type.GetGenericArguments()[0] : null;
            if (item != null)
                foreach (var child in array)
                    if (child != null) Prune(child, item);
            return;
        }
        if (node is not System.Text.Json.Nodes.JsonObject obj || type.GetConstructor(Type.EmptyTypes) == null) return;
        var defaults = JsonSerializer.SerializeToNode(Activator.CreateInstance(type), type,
            CompactOptions) as System.Text.Json.Nodes.JsonObject;
        foreach (var prop in type.GetProperties())
        {
            string name = Options.PropertyNamingPolicy?.ConvertName(prop.Name) ?? prop.Name;
            if (!obj.TryGetPropertyValue(name, out var child)) continue;
            if (System.Text.Json.Nodes.JsonNode.DeepEquals(child, defaults?[name])) obj.Remove(name);
            else if (child != null) Prune(child, prop.PropertyType);
        }
    }

    /// <summary>Reads "#rrggbb" into 0..1 RGB; anything else is mid grey.</summary>
    public static Vector3 ParseColor(string? hex)
    {
        if (hex is { Length: 7 } && hex[0] == '#'
            && int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
            return new Vector3((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f);
        return new Vector3(0.5f);
    }

    /// <summary>Problems that make a definition unusable; empty when it is fine.</summary>
    public static string[] Check(LevelDefinition level)
    {
        var issues = new System.Collections.Generic.List<string>();
        if (level.Size <= 0 || level.SampleSpacing <= 0
            || level.CellSize <= 0) issues.Add("size, sampleSpacing and cellSize must be positive");
        else if (MathF.Abs(level.CellSize / level.SampleSpacing
            - MathF.Round(level.CellSize / level.SampleSpacing)) > 1e-4f)
            issues.Add("cellSize must be a whole number of samples");
        if (string.IsNullOrEmpty(level.Layout)) issues.Add("no layout");
        if (string.IsNullOrEmpty(level.Palette)) issues.Add("no palette");
        foreach (var z in level.Zones)
        {
            if (z.Origin is not { Length: 2 } || z.Cells is not { Length: 2 } || z.Height is not { Length: 2 })
                issues.Add($"zone '{z.Id}': origin, cells and height need two values each");
            else if (z.Cells.Any(c => c <= 0) || z.Height[1] < z.Height[0])
                issues.Add($"zone '{z.Id}': cells must be positive and height must be [min, max]");
        }
        return issues.ToArray();
    }

    public static string[] Check(LayoutDefinition layout)
    {
        var issues = new List<string>();
        if (layout.Relief is not { Height: > 0 } relief) return [];
        if (relief.Uplands is not [var low, var high] || high <= low) issues.Add("relief: uplands must be [low, high]");
        if (relief.Shore is not [var from, var to] || to <= from) issues.Add("relief: shore must be [low, high]");
        return [.. issues];
    }
}
