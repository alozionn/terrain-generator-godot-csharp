using System.Globalization;
using Godot;

namespace Terrain;

/// <summary><c>--pop dir</c>: measures pop-in. The picture holds still while every distance switch sees the camera a step
/// farther back, so what changes is the switches alone, without the parallax a moving camera adds.</summary>
public partial class DemoRoot
{
    const int PopTile = 16;
    string _popDir;
    float[] _popRange = [10f, 220f];
    float _popStep = 1f;
    int _popStation = -1, _popFrame, _popStations = 45;
    float[] _popView;
    byte[] _popBefore;
    List<ShaderMaterial> _popMaterials;
    List<(MultiMeshInstance3D Node, float Begin, float End)> _popRanges;
    readonly List<float> _popTiles = [], _popShares = [];

    void ReadPopFlags(string[] args)
    {
        string Arg(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        _popDir = Arg("--pop");
        if (Arg("--popstep") is { } step) _popStep = float.Parse(step, CultureInfo.InvariantCulture);
        if (Arg("--poprange") is { } range)
            _popRange = Array.ConvertAll(range.Split(','), s => float.Parse(s, CultureInfo.InvariantCulture));
        if (Arg("--popstations") is { } n) _popStations = int.Parse(n, CultureInfo.InvariantCulture);
    }

    /// <summary>At each station (the view pulled back from near to far): a frame, then the same with the switches a step on.</summary>
    void StepPop()
    {
        _popFrame++;
        if (_popStation < 0)
        {
            // WHY: stops the shaders' TIME, so wind and water change nothing between two frames
            Engine.TimeScale = 0;
            if (_popFrame < 60) return;
            StartPop();
            return;
        }
        // WHY: a frame drawn after a change is read two frames later, once the render thread has it
        if (_popFrame == 3)
        {
            _popBefore = PopImage(out _, out _);
            ShiftEye(_camera.GlobalBasis.Z * _popStep);
        }
        if (_popFrame < 6) return;
        ComparePop();
        ShiftEye(Vector3.Zero);
        _popFrame = 0;
        if (++_popStation < _popStations) PlacePop();
        else ReportPop();
    }

    void StartPop()
    {
        var foliage = _terrain.FindChildren("*", "MultiMeshInstance3D", true, false).OfType<MultiMeshInstance3D>().ToList();
        _popMaterials = [.. foliage.Select(f => f.Multimesh.Mesh).Distinct()
            .SelectMany(m => Enumerable.Range(0, m.GetSurfaceCount()).Select(m.SurfaceGetMaterial)).OfType<ShaderMaterial>().Distinct()];
        if (_terrain.Grass is { } grass) _popMaterials.Add(grass.Material);
        _popRanges = [.. foliage.Select(f => (f, f.VisibilityRangeBegin, f.VisibilityRangeEnd))];
        _popView = [_focus.X, _focus.Z, _yaw, _pitch, _distance];
        (_popStation, _popFrame) = (0, 0);
        PlacePop();
    }

    void PlacePop()
    {
        float t = _popStation / (float)Math.Max(1, _popStations - 1);
        _popView[4] = Mathf.Lerp(_popRange[0], _popRange[1], t);
        SetView(_popView);
    }

    void ShiftEye(Vector3 shift)
    {
        foreach (var m in _popMaterials) m.SetShaderParameter("eye_shift", shift);
        var eye = _camera.GlobalPosition;
        foreach (var (node, begin, end) in _popRanges)
        {
            var centre = node.GlobalTransform * node.GetAabb().GetCenter();
            float farther = centre.DistanceTo(eye + shift) - centre.DistanceTo(eye);
            node.VisibilityRangeBegin = begin > 0 ? Math.Max(0.01f, begin - farther) : 0;
            node.VisibilityRangeEnd = end - farther;
        }
    }

    byte[] PopImage(out int width, out int height)
    {
        var image = GetViewport().GetTexture().GetImage();
        image.Convert(Image.Format.Rgb8);
        (width, height) = (image.GetWidth(), image.GetHeight());
        return image.GetData();
    }

    void ComparePop()
    {
        var after = PopImage(out int width, out int height);
        int across = width / PopTile, down = height / PopTile;
        var tiles = new float[across * down];
        for (int y = 0; y < down * PopTile; y++)
            for (int x = 0; x < across * PopTile; x++)
            {
                int o = (y * width + x) * 3;
                int change = Math.Abs(after[o] - _popBefore[o]) + Math.Abs(after[o + 1] - _popBefore[o + 1])
                    + Math.Abs(after[o + 2] - _popBefore[o + 2]);
                tiles[y / PopTile * across + x / PopTile] += change / (3f * PopTile * PopTile);
            }
        float worst = tiles.Max(), share = tiles.Count(t => t > 6f) * 100f / tiles.Length;
        _popTiles.Add(worst);
        _popShares.Add(share);
        GD.Print($"[Pop] {_popView[4],6:F1} m: worst tile {worst,5:F1}, tiles over 6 levels {share:F2}%");
        if (worst < 15f) return;
        // WHY: a crop round the worst tile, before beside after, says at a glance which switch it was
        int tile = Array.IndexOf(tiles, worst), size = 256;
        var at = new Vector2I(Math.Clamp(tile % across * PopTile - size / 2, 0, width - size),
            Math.Clamp(tile / across * PopTile - size / 2, 0, height - size));
        var pair = Image.CreateEmpty(size * 2, size, false, Image.Format.Rgb8);
        var crop = new Rect2I(at, size, size);
        pair.BlitRect(Image.CreateFromData(width, height, false, Image.Format.Rgb8, _popBefore), crop, Vector2I.Zero);
        pair.BlitRect(Image.CreateFromData(width, height, false, Image.Format.Rgb8, after), crop, new Vector2I(size, 0));
        pair.SavePng($"{_popDir}/{_popView[4]:F0}m.png");
    }

    void ReportPop()
    {
        GD.Print($"[Pop] {_terrain.Level.Id}, step {_popStep} m: tiles over 6 levels mean {_popShares.Average():F3}%, " +
                 $"max {_popShares.Max():F2}%; worst tile mean {_popTiles.Average():F1}, max {_popTiles.Max():F1}");
        _popDir = null;
        GetTree().Quit();
    }
}
