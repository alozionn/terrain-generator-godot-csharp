namespace Terrain.Tests;

public class LevelSkyTests
{
    [Test]
    public async Task EverySkyAndCloudStyleALightingPresetNamesIsThere()
    {
        string data = Path.Combine(AppContext.BaseDirectory, "data");
        var skies = Directory.GetFiles(Path.Combine(data, "lighting"), "*.json")
            .Select(f => LevelJson.Deserialize<LightingDefinition>(File.ReadAllText(f)).Sky).Where(s => s.Volumetric != "").ToList();
        await Assert.That(skies).IsNotEmpty();
        await Assert.That(skies.Where(s => !File.Exists(Path.Combine(data, "skies", $"{s.Volumetric}.json")))).IsEmpty();
        await Assert.That(skies.Where(s => s.CloudStyle != "" && !File.Exists(Path.Combine(data, "clouds", $"{s.CloudStyle}.json"))))
            .IsEmpty();
    }
}
