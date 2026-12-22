using System.Text.Json;

namespace Skies;

/// <summary>
/// Reads the sky's JSON files (sky presets, cloud styles, cloud maps): camelCase, comments and trailing commas allowed,
/// unknown fields ignored, missing fields keep their defaults.
/// </summary>
public static class SkyJson
{
    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static T Deserialize<T>(string json) where T : new() =>
        JsonSerializer.Deserialize<T>(json, Options) ?? new T();
}
