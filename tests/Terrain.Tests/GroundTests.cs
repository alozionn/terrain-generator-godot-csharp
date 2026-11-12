using Terrain.Core.Generation;
using Terrain.Core.Ground;
using Terrain.Core.Level;

namespace Terrain.Tests;

public class GroundTests
{
    static GroundMaps Build(out Terrain.Core.World.WorldData world)
    {
        string Read(string p) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", p));
        var level = LevelJson.Deserialize<LevelDefinition>(Read("levels/harbour_village.json"));
        var layout = LevelJson.Deserialize<LayoutDefinition>(Read($"layouts/{level.Layout}.json"));
        var palette = LevelJson.Deserialize<PaletteDefinition>(Read($"palettes/{level.Palette}.json"));
        var set = LevelJson.Deserialize<TextureSetDefinition>(Read("ground/textures.json"));
        world = LevelGenerator.Generate(level, layout, palette).World;
        var ids = set.Textures.Select((t, i) => (t.Id, i)).ToDictionary(p => p.Id, p => p.i);
        return GroundMaps.Build(world, palette, ids, level.Seed);
    }

    [Test]
    public async Task EverySamplesPaintAddsUpToOne()
    {
        var g = Build(out var w);
        await Assert.That(g.Weights.Length).IsEqualTo(w.Samples * w.Samples * GroundMaps.Slots);
        int bad = 0;
        for (int i = 0; i < g.Tint.Length; i++)
        {
            var paint = g.Weights.AsSpan(i * GroundMaps.Slots, GroundMaps.Slots).ToArray();
            if (MathF.Abs(paint.Sum() - 1f) > 1e-4f || paint.Any(p => p is < 0 or > 1)) bad++;
        }
        await Assert.That(bad).IsEqualTo(0);
    }

    [Test]
    public async Task TheTopTwoNeverPairATextureWithItself()
    {
        // Terrain3D rendered a texture blended with itself black
        var g = Build(out _);
        await Assert.That(Enumerable.Range(0, g.Tint.Length).Select(g.TopTwo).Any(p => p.first == p.second && p.blend > 0)).IsFalse();
        await Assert.That(Enumerable.Range(0, g.Tint.Length).Select(g.TopTwo).All(p => p.blend <= 0.5f)).IsTrue();
    }

    [Test]
    public async Task SteepGroundGetsTheCliffTexture()
    {
        var g = Build(out var w);
        // the mountain stamps make plenty of steep samples; at least some must be all rock
        await Assert.That(Enumerable.Range(0, w.Samples * w.Samples).Any(i => g.Weight(i, 1) > 0.99f)).IsTrue();
    }

    [Test]
    public async Task ControlEncodingMatchesTerrain3DLayout()
    {
        uint px = GroundMaps.EncodeTerrain3D(3, 5, 1f);
        await Assert.That(px >> 27).IsEqualTo(3u);
        await Assert.That((px >> 22) & 0x1F).IsEqualTo(5u);
        await Assert.That((px >> 14) & 0xFF).IsEqualTo(255u);
        await Assert.That(px & 0x3FFF).IsEqualTo(0u); // no hole, nav or autoshader bits
    }

    [Test]
    public async Task ProceduralTexturesTileAndRepeatEveryRun()
    {
        // one period over in x and two back in y lands on the same noise, so the texture's edges meet
        var noise = new Noise(7);
        float worst = 0;
        for (int i = 0; i < 200; i++)
        {
            float x = i * 0.37f, y = i * 0.61f;
            worst = MathF.Max(worst, MathF.Abs(noise.FbmTiled(x, y, 8, 5) - noise.FbmTiled(x + 8, y - 16, 8, 5)));
        }
        await Assert.That(worst).IsLessThan(1e-3f);
        var dark = new System.Numerics.Vector3(0.2f);
        var light = new System.Numerics.Vector3(0.8f);
        var a = ProceduralTexture.AlbedoHeight(dark, light, 64, Seeds.Derive(0, "sand"));
        var b = ProceduralTexture.AlbedoHeight(dark, light, 64, Seeds.Derive(0, "sand"));
        await Assert.That(a.AsSpan().SequenceEqual(b)).IsTrue();
    }
}
