namespace Skies.Tests;

public class SkyTests
{
    static string Read(string p) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "presets", p));

    [Test]
    public async Task PackFillsTheShadersSettingsBlock()
    {
        var packed = new SkySettings().Pack();
        await Assert.That(packed.Length).IsEqualTo(SkySettings.PackedFloats);
        // WHY: std140 vec4s: the block must be a whole number of them
        await Assert.That(packed.Length % 4).IsEqualTo(0);
    }

    [Test]
    public async Task PackPutsTheLayerAndPlanetWhereTheShaderReadsThem()
    {
        var s = new SkySettings { CloudBase = 1200f, CloudTop = 9000f, PlanetYaw = 90f, PlanetElevation = 0f };
        var packed = s.Pack();
        await Assert.That(packed[12]).IsEqualTo(1200f);
        await Assert.That(packed[13]).IsEqualTo(9000f);
        await Assert.That(packed[28]).IsEqualTo(1f).Within(1e-5f);
        await Assert.That(packed[29]).IsEqualTo(0f).Within(1e-5f);
    }

    [Test]
    public async Task DirectionFollowsTheSunsConvention()
    {
        var south = SkySettings.Direction(0f, 0f);
        var up = SkySettings.Direction(123f, 90f);
        await Assert.That(south.Z).IsEqualTo(1f).Within(1e-5f);
        await Assert.That(up.Y).IsEqualTo(1f).Within(1e-5f);
        await Assert.That(new SkySettings().PlanetAxis().Length()).IsEqualTo(1f).Within(1e-5f);
    }

    [Test]
    public async Task OverheadSunIsSlightlyBlueStripped()
    {
        // WHY: zenith optical depths of the reference atmosphere: Rayleigh 8 km scale height, Mie 1.2 km, ozone tent
        var t = Atmosphere.SunTransmittance(90f, 1f);
        await Assert.That(t.X).IsEqualTo(MathF.Exp(-(0.04642f + 0.00528f + 0.00975f))).Within(0.01f);
        await Assert.That(t.Z).IsEqualTo(MathF.Exp(-(0.2648f + 0.00528f + 0.00128f))).Within(0.01f);
    }

    [Test]
    public async Task LowSunIsRedAndSetSunIsGone()
    {
        var low = Atmosphere.SunTransmittance(2f, 1f);
        await Assert.That(low.X).IsGreaterThan(low.Z * 4f);
        await Assert.That(Atmosphere.SunTransmittance(-3f, 1f).X).IsEqualTo(0f);
        // WHY: from high up the sun is still above that height's lower horizon
        await Assert.That(Atmosphere.SunTransmittance(-1f, 1f, 9000f).X).IsGreaterThan(0f);
    }

    [Test]
    public async Task SkyPresetsLoad()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "presets", "skies");
        var files = Directory.GetFiles(dir, "*.json");
        await Assert.That(files.Length).IsGreaterThan(0);
        foreach (var f in files)
        {
            var s = SkyJson.Deserialize<SkySettings>(Read($"skies/{Path.GetFileName(f)}"));
            await Assert.That(s.Id).IsEqualTo(Path.GetFileNameWithoutExtension(f));
            await Assert.That(s.CloudTop).IsGreaterThan(s.CloudBase);
            await Assert.That(s.Steps).IsGreaterThan(0);
        }
    }

    [Test]
    public async Task CloudStylesLoad()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "presets", "clouds");
        var files = Directory.GetFiles(dir, "*.json");
        await Assert.That(files.Length).IsGreaterThan(0);
        foreach (var f in files)
        {
            var c = SkyJson.Deserialize<CloudStyle>(Read($"clouds/{Path.GetFileName(f)}"));
            await Assert.That(c.Id).IsEqualTo(Path.GetFileNameWithoutExtension(f));
            await Assert.That(new SkySettings { Clouds = c }.Pack().Length).IsEqualTo(SkySettings.PackedFloats);
        }
    }

    [Test]
    public async Task CloudMapPacksWhereTheShaderPlacesIt()
    {
        var packed = new CloudMap { Center = [100f, -50f], Size = 40000f, Strength = 0.5f }.Pack();
        await Assert.That(packed.Length).IsEqualTo(4);
        await Assert.That(packed[0]).IsEqualTo(100f);
        await Assert.That(packed[1]).IsEqualTo(-50f);
        await Assert.That(packed[2]).IsEqualTo(1f / 40000f).Within(1e-12f);
        await Assert.That(packed[3]).IsEqualTo(0.5f);
    }
}
