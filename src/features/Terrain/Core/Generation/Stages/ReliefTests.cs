namespace Terrain.Tests;

public class ReliefTests
{
    static readonly ReliefDefinition Hills = new() { Height = 10f, Uplands = [2f, 8f] };

    /// <summary>A 120 m map, all land, rising east from sea level to 12 m.</summary>
    static WorldData Ramp()
    {
        var w = new WorldData(121, 1f, 2);
        Array.Fill(w.LandMask, 1f);
        for (int z = 0; z < w.Samples; z++)
            for (int x = 0; x < w.Samples; x++)
                w.Height[w.Index(x, z)] = x * 0.1f;
        return w;
    }

    [Test]
    public async Task NoiseSlopeIsTheSlopeOfTheNoise()
    {
        var noise = new Noise(5);
        const float e = 1e-2f;
        for (int k = 0; k < 200; k++)
        {
            float x = k * 0.37f - 20f, y = k * 0.23f - 11f;
            var (value, dx, dy) = noise.WithSlope(x, y);
            await Assert.That(value).IsEqualTo(noise.Sample(x, y)).Within(1e-4f);
            await Assert.That(dx).IsEqualTo((noise.Sample(x + e, y) - noise.Sample(x - e, y)) / (2 * e)).Within(0.02f);
            await Assert.That(dy).IsEqualTo((noise.Sample(x, y + e) - noise.Sample(x, y - e)) / (2 * e)).Within(0.02f);
        }
    }

    [Test]
    public async Task LiftsHighGroundMostAndLeavesTheShoreAlone()
    {
        var w = Ramp();
        var before = (float[])w.Height.Clone();
        ReliefStage.Run(w, Hills, 7);
        double low = 0, high = 0;
        for (int i = 0; i < before.Length; i++)
        {
            float lift = w.Height[i] - before[i];
            await Assert.That(lift).IsBetween(0f, Hills.Height + 1e-3f);
            if (before[i] <= Hills.Shore[0]) await Assert.That(lift).IsEqualTo(0f);
            if (before[i] is > 1.2f and < 2f) low = Math.Max(low, lift);
            if (before[i] > 8f) high = Math.Max(high, lift);
        }
        await Assert.That(low).IsLessThanOrEqualTo(Hills.Height * Hills.Lowland + 0.01);
        await Assert.That(high).IsGreaterThan(low * 1.5);
    }

    [Test]
    public async Task DampingSmoothsTheFineBumps()
    {
        double Roughness(float damping)
        {
            var w = new WorldData(121, 1f, 2);
            Array.Fill(w.LandMask, 1f);
            Array.Fill(w.Height, 10f);
            ReliefStage.Run(w, new ReliefDefinition { Height = 10f, Ridges = 0f, Damping = damping }, 7);
            double bend = 0;
            for (int z = 1; z < 120; z++)
                for (int x = 1; x < 120; x++)
                    bend += MathF.Abs(w.H(x - 1, z) + w.H(x + 1, z) + w.H(x, z - 1) + w.H(x, z + 1) - 4f * w.H(x, z));
            return bend / (w.Height.Max() - w.Height.Min());
        }

        await Assert.That(Roughness(4f)).IsLessThan(Roughness(0f));
    }

    [Test]
    public async Task GraphFloorsStayAsAuthored()
    {
        var w = Ramp();
        w.Plan = new GraphPlan();
        for (int i = 0; i < w.Wall.Length; i++) w.Wall[i] = i / w.Samples < 60 ? 0f : 1f;
        var before = (float[])w.Height.Clone();
        ReliefStage.Run(w, Hills, 7);
        int floor = w.Samples * 60;
        await Assert.That(w.Height.Take(floor).SequenceEqual(before.Take(floor))).IsTrue();
        await Assert.That(w.Height.Skip(floor).SequenceEqual(before.Skip(floor))).IsFalse();
    }

    [Test]
    public async Task RangesThatCannotBeReadAreReported()
    {
        LayoutDefinition With(string relief) => LevelJson.Deserialize<LayoutDefinition>($$"""{ "relief": {{relief}} }""");
        await Assert.That(LevelJson.Check(With("""{ "height": 5 }""")).Length).IsEqualTo(0);
        await Assert.That(LevelJson.Check(With("null")).Length).IsEqualTo(0);
        await Assert.That(LevelJson.Check(With("""{ "height": 5, "uplands": [3] }""")).Length).IsEqualTo(1);
        await Assert.That(LevelJson.Check(With("""{ "height": 5, "uplands": [5, 5], "shore": [2, 1] }""")).Length).IsEqualTo(2);
    }

    [Test]
    public async Task OffByDefaultAndStablePerSeed()
    {
        var off = Ramp();
        var before = (float[])off.Height.Clone();
        ReliefStage.Run(off, new ReliefDefinition(), 1);
        await Assert.That(off.Height.SequenceEqual(before)).IsTrue();
        var (a, b) = (Ramp(), Ramp());
        ReliefStage.Run(a, Hills, 11);
        ReliefStage.Run(b, Hills, 11);
        await Assert.That(a.Height.SequenceEqual(b.Height)).IsTrue();
    }
}
