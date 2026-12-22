using System.Numerics;

namespace Skies;

/// <summary>
/// The sky's atmosphere on the CPU, for what the scene's lights need: how much sunlight reaches the ground, and in
/// what colour. Same medium as shaders/sky_params.glslinc (Hillaire 2020's reference Earth), in km.
/// </summary>
public static class Atmosphere
{
    const float Ground = 6360f, Top = 6460f, RayleighH = 8f, MieH = 1.2f, MieExt = 4.40e-3f;
    static readonly Vector3 Rayleigh = new Vector3(5.802f, 13.558f, 33.1f) * 1e-3f;
    static readonly Vector3 Ozone = new Vector3(0.650f, 1.881f, 0.085f) * 1e-3f;

    /// <summary>
    /// Transmittance of sunlight from the top of the atmosphere down to <paramref name="height"/> metres, for a sun at
    /// <paramref name="elevation"/> degrees; zero once the planet hides the sun.
    /// </summary>
    public static Vector3 SunTransmittance(float elevation, float turbidity, float height = 0f)
    {
        float r = Ground + MathF.Max(height, 1f) * 0.001f;
        float mu = MathF.Sin(elevation * MathF.PI / 180f);
        // WHY: below the geometric horizon of this height the ground blocks the sun
        if (mu < -MathF.Sqrt(MathF.Max(0f, 1f - Ground * Ground / (r * r)))) return Vector3.Zero;
        float b = r * mu, disc = b * b - (r * r - Top * Top);
        float length = -b + MathF.Sqrt(disc);
        const int steps = 400;
        var depth = Vector3.Zero;
        float prev = 0f;
        for (int i = 1; i <= steps; i++)
        {
            // WHY: squared spacing puts the samples where the air is dense, near the start
            float s = (float)i / steps, t = length * s * s, dt = t - prev;
            prev = t;
            float tm = t - dt * 0.5f;
            float h = MathF.Sqrt(r * r + tm * tm + 2f * r * mu * tm) - Ground;
            float mie = MathF.Exp(-h / MieH) * turbidity;
            depth += (Rayleigh * MathF.Exp(-h / RayleighH) + new Vector3(MieExt * mie)
                + Ozone * MathF.Max(0f, 1f - MathF.Abs(h - 25f) / 15f)) * dt;
        }
        return new Vector3(MathF.Exp(-depth.X), MathF.Exp(-depth.Y), MathF.Exp(-depth.Z));
    }
}
