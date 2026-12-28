namespace Ocean.Tests;

public class InlandTests
{
    [Test]
    public async Task A_config_names_its_kind_and_style_and_keeps_the_rest_at_its_defaults()
    {
        var c = InlandWaterConfig.Parse("""{ "kind": "lake", "style": "painted", "surface": { "reflections": 0.5 } }""");
        await Assert.That(c.Kind).IsEqualTo(WaterKind.Lake);
        await Assert.That(c.Style).IsEqualTo(WaterStyle.Painted);
        await Assert.That(OceanConfigJson.TryNumber(c.Surface["reflections"], out float r) && r == 0.5f).IsTrue();
        var empty = InlandWaterConfig.Parse("{}");
        await Assert.That(empty.Kind).IsEqualTo(WaterKind.River);
        await Assert.That(empty.Style).IsEqualTo(WaterStyle.Natural);
    }

    [Test]
    public async Task An_unknown_style_is_an_error_not_a_default()
    {
        await Assert.That(() => InlandWaterConfig.Parse("""{ "style": "oil" }""")).Throws<System.Text.Json.JsonException>();
        await Assert.That(() => InlandWaterConfig.Parse("""{ "kind": 2 }""")).Throws<System.Text.Json.JsonException>();
    }

    [Test]
    [Arguments("\"painted\"", true, WaterStyle.Painted)]
    [Arguments("1", true, WaterStyle.Painted)]
    [Arguments("0", true, WaterStyle.Natural)]
    [Arguments("7", false, null)]
    [Arguments("\"oil\"", false, null)]
    public async Task An_oceans_style_is_a_name_or_a_number(string json, bool known, WaterStyle? style)
    {
        bool read = InlandWaterConfig.TryStyle(System.Text.Json.JsonElement.Parse(json), out var got);
        await Assert.That(read).IsEqualTo(known);
        if (style is { } expected) await Assert.That(got).IsEqualTo(expected);
    }

    [Test]
    public async Task Stroke_noise_tiles_and_uses_most_of_its_range()
    {
        var n = StrokeNoise.Generate();
        int size = StrokeNoise.Size, worst = 0, inside = 0;
        for (int i = 0; i < size; i++)
        {
            worst = Math.Max(worst, Math.Abs(n[i * size] - n[i * size + size - 1]));
            worst = Math.Max(worst, Math.Abs(n[i] - n[(size - 1) * size + i]));
            for (int x = 1; x < size; x++) inside = Math.Max(inside, Math.Abs(n[i * size + x] - n[i * size + x - 1]));
        }
        await Assert.That(worst).IsLessThanOrEqualTo(inside);
        await Assert.That(n.Max() - n.Min()).IsGreaterThan(200);
        await Assert.That(n.SequenceEqual(StrokeNoise.Generate())).IsTrue();
    }
}
