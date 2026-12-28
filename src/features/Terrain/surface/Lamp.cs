using Godot;

namespace Terrain;

/// <summary>The light a placed model carries (<see cref="LampDefinition"/>).</summary>
public partial class Lamp : OmniLight3D
{
    readonly float _energy, _flicker;

    public Lamp() { }

    public Lamp(LampDefinition def)
    {
        (_energy, _flicker) = (def.Energy, def.Flicker);
        Name = "Lamp";
        Position = new Vector3(def.At[0], def.At[1], def.At[2]);
        LightColor = Hex.ToColor(def.Color);
        LightEnergy = def.Energy;
        LightSpecular = 0.2f;
        OmniRange = def.Range;
        // WHY: light falls off with the square of the distance; Godot's default is softer
        OmniAttenuation = 2f;
        ShadowEnabled = def.Shadow;
        LightSize = def.Size;
        ShadowOpacity = 0.75f;
        SetProcess(def.Flicker > 0f);
    }

    public override void _Process(double delta)
    {
        float t = Time.GetTicksMsec() * 0.001f;
        float waver = 0.5f * MathF.Sin(t * 8.3f) + 0.3f * MathF.Sin(t * 13.7f + 1f) + 0.2f * MathF.Sin(t * 23.1f + 2f);
        LightEnergy = _energy * (1f + _flicker * waver);
    }
}
