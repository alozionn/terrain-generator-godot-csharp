using Godot;

namespace Terrain;

/// <summary>A place on the world map: a ring on the ground, a pennant in its state's colour and its name.</summary>
internal sealed partial class WorldMarker : Node3D
{
    static readonly Color _pole = new("5a3a22"), _locked = new("6f7480"), _open = new("ffb52e"), _cleared = new("4fae5a");

    readonly StandardMaterial3D _paint = new() { Roughness = 0.8f };
    Label3D _label;
    Node3D _pennant;

    public string Title { get; init; } = "";

    public override void _Ready()
    {
        // WHY: sizes for a map read from 150-250 m away
        Add(this, new TorusMesh { InnerRadius = 3.3f, OuterRadius = 4.2f, Rings = 40, RingSegments = 8 }, _paint, Vector3.Up * 0.3f);
        AddChild(_pennant = new Node3D { Position = new Vector3(-3f, 0, -3f) });
        Add(_pennant, new CylinderMesh { TopRadius = 0.22f, BottomRadius = 0.3f, Height = 12f },
            new StandardMaterial3D { AlbedoColor = _pole }, Vector3.Up * 6f);
        Add(_pennant, new SphereMesh { Radius = 0.55f, Height = 1.1f }, _paint, Vector3.Up * 12.2f);
        var cloth = Add(_pennant, new PrismMesh { Size = new Vector3(3.6f, 5.6f, 0.25f) }, _paint, new Vector3(2.9f, 9.8f, 0));
        cloth.RotationDegrees = new Vector3(0, 0, -90);
        AddChild(_label = new Label3D
        {
            // WHY: its lift is in pixels, so it stays clear of the pennant from any distance
            Text = Title, Position = Vector3.Up * 13f, Offset = new Vector2(0, 34),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true,
            NoDepthTest = true, PixelSize = 0.0007f, FontSize = 44, OutlineSize = 14, OutlineModulate = new Color("2a1c12"),
        });
    }

    public void Show(WorldNodeState state, bool selected)
    {
        var color = state switch { WorldNodeState.Locked => _locked, WorldNodeState.Open => _open, _ => _cleared };
        _paint.AlbedoColor = color;
        _paint.EmissionEnabled = selected;
        _paint.Emission = color;
        _paint.EmissionEnergyMultiplier = 0.6f;
        _pennant.Scale = Vector3.One * (selected ? 1.25f : 1f);
        _label.Modulate = state == WorldNodeState.Locked ? new Color("b9bcc4") : Colors.White;
        _label.Text = state == WorldNodeState.Locked ? $"{Title} (locked)" : Title;
    }

    static MeshInstance3D Add(Node3D parent, Mesh mesh, Material material, Vector3 at)
    {
        var part = new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = at };
        parent.AddChild(part);
        return part;
    }
}

/// <summary>Dots along the way to the picked place.</summary>
internal sealed partial class TrailDots : MultiMeshInstance3D
{
    /// <summary>Metres between dots.</summary>
    const int Gap = 5;

    public void Show(WorldTrail trail)
    {
        var steps = trail == null ? [] : trail.Steps.Where((_, i) => i % Gap == 0).ToArray();
        Multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = steps.Length,
            Mesh = new CylinderMesh { TopRadius = 0.75f, BottomRadius = 0.75f, Height = 0.3f, RadialSegments = 16, Rings = 1 },
        };
        for (int i = 0; i < steps.Length; i++)
            Multimesh.SetInstanceTransform(i, new Transform3D(Basis.Identity, steps[i].ToGodot() + Vector3.Up * 0.25f));
        MaterialOverride ??= new StandardMaterial3D
        {
            AlbedoColor = new Color("fff3c8"), EmissionEnabled = true, Emission = new Color("ffdf8a"), EmissionEnergyMultiplier = 0.5f,
        };
        CastShadow = ShadowCastingSetting.Off;
    }
}

/// <summary>The stand-in traveller: a turned wooden game piece.</summary>
internal static class GamePiece
{
    public static Node3D Build()
    {
        var piece = new Node3D { Name = "Traveller" };
        var paint = new StandardMaterial3D { AlbedoColor = new Color("d83a34"), Roughness = 0.45f };
        (Mesh Mesh, Vector3 At)[] parts =
        [
            (new CylinderMesh { TopRadius = 1.5f, BottomRadius = 1.8f, Height = 0.8f }, Vector3.Up * 0.4f),
            (new CylinderMesh { TopRadius = 0.55f, BottomRadius = 1.35f, Height = 3.6f }, Vector3.Up * 2.5f),
            (new SphereMesh { Radius = 1.15f, Height = 2.3f }, Vector3.Up * 4.9f),
            // WHY: a nose, so one can see which way it walks
            (new SphereMesh { Radius = 0.3f, Height = 0.6f }, new Vector3(0, 4.9f, -1.15f)),
        ];
        foreach (var (mesh, at) in parts) piece.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = paint, Position = at });
        return piece;
    }

    public static Vector3 ToGodot(this System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
}
