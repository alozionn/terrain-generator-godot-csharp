using System.Numerics;

namespace Skies;

/// <summary>
/// A volumetric sky's look (presets/skies/*.json): atmosphere, the cumulus layer, high cirrus, a ringed planet and the
/// night. Lengths in metres, angles in degrees. <see cref="Pack"/> lays out the settings part of the shaders'
/// parameter block (shaders/sky_params.glslinc, from <c>atmo</c> to <c>planet1</c>).
/// </summary>
public sealed class SkySettings
{
    public const int PackedFloats = 68;

    public string Id { get; set; } = "";

    /// <summary>Sun direction for this sky; unset leaves the sun light as the scene turned it.</summary>
    public float? SunYaw { get; set; }
    public float? SunElevation { get; set; }
    /// <summary>Sky and cloud light per unit of sun light (HDR, before exposure).</summary>
    public float SunIntensity { get; set; } = 14f;
    /// <summary>Apparent diameter of the sun's disc.</summary>
    public float SunDisk { get; set; } = 1.2f;
    /// <summary>
    /// The light is the moon: drawn as the moon, with a halo and the stars out. A moonlit night is the day sky dimmed,
    /// so the sun's settings place it and set its strength (a low <see cref="SunIntensity"/>).
    /// </summary>
    public bool Moon { get; set; }
    /// <summary>Tints the directional light on the scene, linear rgb (cool for moonlight).</summary>
    public float[] LightTint { get; set; } = [1f, 1f, 1f];
    /// <summary>The directional light's energy, sun overhead; it reddens and fades toward the horizon.</summary>
    public float SunLightEnergy { get; set; } = 1.3f;
    public float MieG { get; set; } = 0.8f;
    /// <summary>Haze: multiplies the aerosols (Mie) of the reference Earth atmosphere.</summary>
    public float Turbidity { get; set; } = 1f;
    public float GroundAlbedo { get; set; } = 0.3f;
    /// <summary>Distance at which far clouds have faded about two thirds of the way into the sky behind them.</summary>
    public float Haze { get; set; } = 70000f;
    /// <summary>Linear rgb of the sky with the sun gone, added everywhere.</summary>
    public float[] NightColor { get; set; } = [0.004f, 0.008f, 0.02f];
    public float Stars { get; set; } = 1f;
    /// <summary>Strength of the sky's light on the clouds' shaded parts.</summary>
    public float Ambient { get; set; } = 1f;

    /// <summary>0..1: share of the sky the cumulus fills.</summary>
    public float Coverage { get; set; } = 0.45f;
    /// <summary>0 stratus, 0.5 cumulus, 1 towering cumulonimbus; the weather map varies it around this.</summary>
    public float CloudType { get; set; } = 0.45f;
    /// <summary>0..1: how many storm cells grow into towers with anvils.</summary>
    public float Storms { get; set; } = 0.3f;
    /// <summary>Extinction of the densest cloud, per metre.</summary>
    public float Extinction { get; set; } = 0.06f;
    public float CloudBase { get; set; } = 1500f;
    public float CloudTop { get; set; } = 11000f;
    /// <summary>Size of one tile of the weather map (where clouds are, which kind).</summary>
    public float WeatherTile { get; set; } = 40000f;
    /// <summary>Raymarch steps through the layer overhead; twice as many toward the horizon.</summary>
    public int Steps { get; set; } = 64;
    public float WindSpeed { get; set; } = 12f;
    /// <summary>Compass direction the wind blows toward: 0 = +z, 90 = +x.</summary>
    public float WindAngle { get; set; } = 60f;
    public float ShapeTile { get; set; } = 4000f;
    public float DetailTile { get; set; } = 450f;
    /// <summary>How deep the detail noise eats into the cloud edges.</summary>
    public float Erosion { get; set; } = 0.6f;
    /// <summary>0..1: darkening of thin edges and bases from the in-scatter probability (Nubis Evolved).</summary>
    public float InScatter { get; set; } = 0.7f;
    public float ForwardG { get; set; } = 0.8f;
    public float BackG { get; set; } = -0.2f;

    public float Cirrus { get; set; } = 0.6f;
    public float Cirrocumulus { get; set; } = 0.4f;
    public float CirrusHeight { get; set; } = 9000f;
    /// <summary>How far the cirrus streaks stretch along the wind.</summary>
    public float CirrusStretch { get; set; } = 6f;

    /// <summary>Brightness of the ringed planet; 0 hides it.</summary>
    public float Planet { get; set; }
    public float PlanetYaw { get; set; } = 200f;
    public float PlanetElevation { get; set; } = 28f;
    /// <summary>Apparent diameter of the planet's disc.</summary>
    public float PlanetSize { get; set; } = 22f;
    /// <summary>Tilt of the planet's axis (and its rings) away from straight up.</summary>
    public float PlanetTilt { get; set; } = 25f;
    public float RingInner { get; set; } = 1.35f;
    public float RingOuter { get; set; } = 2.4f;
    public float RingOpacity { get; set; } = 0.7f;

    /// <summary>Strength of the light shafts: haze lit and shadowed by the clouds; 0 turns them off.</summary>
    public float Shafts { get; set; } = 1f;
    /// <summary>How much of the scene's light the cloud shadows take away (sea, terrain); 0 turns them off.</summary>
    public float CloudShadows { get; set; } = 0.6f;
    /// <summary>Cumulus drawn out along the wind: 1 is round, 2 twice as long as wide.</summary>
    public float CloudStretch { get; set; } = 1f;
    /// <summary>Multiplies the sky's colour as seen and reflected (not its light on the clouds), linear rgb.</summary>
    public float[] SkyTint { get; set; } = [1f, 1f, 1f];
    /// <summary>How the clouds are drawn; a sky preset leaves it as it was (presets/clouds/*.json).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public CloudStyle Clouds { get; set; } = new();
    /// <summary>Sky time per real second: 1 is real time, higher is a time-lapse of the clouds changing.</summary>
    public float TimeScale { get; set; } = 1f;

    /// <summary>A unit vector from yaw (compass, 0 = +z) and elevation, both in degrees.</summary>
    public static Vector3 Direction(float yaw, float elevation)
    {
        float y = yaw * MathF.PI / 180f, e = elevation * MathF.PI / 180f;
        return new Vector3(MathF.Cos(e) * MathF.Sin(y), MathF.Sin(e), MathF.Cos(e) * MathF.Cos(y));
    }

    /// <summary>The planet's axis: up, tilted toward the planet's own yaw plus a quarter turn.</summary>
    public Vector3 PlanetAxis() => Direction(PlanetYaw + 90f, 90f - PlanetTilt);

    /// <summary>The settings block of the shaders' parameters, <see cref="PackedFloats"/> floats.</summary>
    public float[] Pack()
    {
        var wind = Direction(WindAngle, 0f) * WindSpeed;
        var planet = Direction(PlanetYaw, PlanetElevation);
        float[] night = NightColor is { Length: >= 3 } n ? n : [0f, 0f, 0f];
        float[] tint = SkyTint is { Length: >= 3 } k ? k : [1f, 1f, 1f];
        var clouds = Clouds ?? new CloudStyle();
        float[] sky =
        [
            MieG, Turbidity, GroundAlbedo, Haze,
            night[0], night[1], night[2], Ambient,
            Coverage, CloudType, Storms, Extinction,
            CloudBase, CloudTop, WeatherTile, Steps,
            wind.X, wind.Z, ShapeTile, DetailTile,
            Erosion * clouds.Erosion, InScatter, ForwardG, BackG,
            Cirrus, Cirrocumulus, CirrusHeight, CirrusStretch,
            planet.X, planet.Y, planet.Z, PlanetSize * 0.5f * MathF.PI / 180f,
            RingInner, RingOuter, RingOpacity, Planet,
            Shafts, CloudShadows, CloudStretch, 0f,
        ];
        return [.. sky, .. clouds.Pack(tint)];
    }

    public SkySettings Copy() => (SkySettings)MemberwiseClone();
}
