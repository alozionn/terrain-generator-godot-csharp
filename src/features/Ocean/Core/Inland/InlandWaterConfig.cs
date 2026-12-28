using System.Text.Json;

namespace Ocean;

/// <summary>How inland water moves: a lake drifts, a river runs along its mesh's UV (metres across, metres along).</summary>
public enum WaterKind { Lake, River }

/// <summary>How water is drawn, whatever its kind. The values are the shader's (water.gdshaderinc, style).</summary>
public enum WaterStyle { Natural, Painted }

/// <summary>The look of a river or lake (<c>InlandWater</c>), as JSON next to the ocean's presets.</summary>
public sealed class InlandWaterConfig
{
    public WaterKind Kind { get; set; } = WaterKind.River;
    public WaterStyle Style { get; set; } = WaterStyle.Natural;
    /// <summary>Overrides of inland.gdshader uniform defaults by name: numbers, bools, "#rrggbb" or [r, g, b].</summary>
    public Dictionary<string, JsonElement> Surface { get; set; } = [];

    /// <summary>Missing fields keep their defaults; an unknown kind or style throws.</summary>
    public static InlandWaterConfig Parse(string json) =>
        JsonSerializer.Deserialize<InlandWaterConfig>(json, OceanConfigJson.Options)
        ?? throw new JsonException("the water config is empty");

    /// <summary>A style as a surface override holds it: its name, or its number as the panel writes it.</summary>
    public static bool TryStyle(JsonElement value, out WaterStyle style)
    {
        style = default;
        if (value.ValueKind == JsonValueKind.String)
            return Enum.TryParse(value.GetString(), ignoreCase: true, out style) && Enum.IsDefined(style);
        if (!OceanConfigJson.TryNumber(value, out float id)) return false;
        style = (WaterStyle)(int)id;
        return Enum.IsDefined(style);
    }
}
