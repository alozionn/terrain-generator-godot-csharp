using Godot;

namespace Terrain;

/// <summary>
/// The demo's world map (<c>--world id</c>, data/worlds): walk to a place, go into its level behind a short fade, come back
/// with it cleared or not.
/// </summary>
public partial class DemoRoot
{
    const string WorldHint = "WASD, arrows, stick or click: walk anywhere · wheel zoom · RMB orbit";

    WorldMap _worldMap;
    // WHY: the terrain the levels load into; _terrain is whichever of it and the map's is on
    Terrain _levels;
    WorldMapDefinition _world;
    // WHY: a game keeps this in its save; the demo starts a new journey every run
    readonly WorldProgress _progress = new();
    WorldNodeDefinition _visiting, _shownNear;
    Label _worldText;
    Button _clear, _back;
    ColorRect _fade;

    bool OnWorldMap => _worldMap != null && _visiting == null;

    void StartWorld(string id)
    {
        _world = _terrain.Read<WorldMapDefinition>($"{_terrain.DataRoot}/worlds/{id}.json");
        if (_world == null) return;
        _levels = _terrain;
        var land = new Terrain
        {
            Name = "WorldTerrain", LevelPath = "", Sun = _levels.Sun, Environment = _levels.Environment, ShowGrid = false,
            HiddenFoliage = _levels.HiddenFoliage, BladeGrass = _levels.BladeGrass, VersionScale = _levels.VersionScale,
            ShapeOnly = _levels.ShapeOnly,
        };
        AddChild(land);
        land.Generated += OnGenerated;
        // WHY: new land can open or close the map, so what the text said is written anew
        land.Generated += () => _worldText.Text = "";
        AddChild(_worldMap = new WorldMap { Name = "WorldMap", Terrain = land });
        _worldMap.Entered += Visit;
        foreach (var (action, key) in new[] { ("ui_left", Key.A), ("ui_right", Key.D), ("ui_up", Key.W), ("ui_down", Key.S) })
            InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = key });
        BuildWorldUi();
        // WHY: F1 brings the options back; they would lie over the map
        _panel.Hide();
        _info.Hide();
        ShowWorld();
    }

    void BuildWorldUi()
    {
        var ui = new CanvasLayer { Name = "WorldUi", Layer = 5 };
        AddChild(ui);
        ui.AddChild(_fade = new ColorRect { Color = new Color("1d1712"), MouseFilter = Control.MouseFilterEnum.Ignore });
        _fade.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _fade.Modulate = Colors.Transparent;
        var bar = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        ui.AddChild(bar);
        bar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide, margin: 24);
        bar.GrowVertical = Control.GrowDirection.Begin;
        bar.MouseFilter = Control.MouseFilterEnum.Ignore;
        bar.AddChild(_worldText = new Label { HorizontalAlignment = HorizontalAlignment.Center });
        _worldText.AddThemeFontSizeOverride("font_size", 26);
        _worldText.AddThemeConstantOverride("outline_size", 8);
        _worldText.AddThemeColorOverride("font_outline_color", new Color("2a1c12"));
        // WHY: the land goes on under the row of buttons, and a click on it is a walk
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        bar.AddChild(buttons);
        buttons.AddChild(_clear = new Button { Text = "Clear the level" });
        buttons.AddChild(_back = new Button { Text = "Leave it for now" });
        _clear.Pressed += () => Leave(cleared: true);
        _back.Pressed += () => Leave(cleared: false);
    }

    void Visit(WorldNodeDefinition node)
    {
        if (_visiting != null || _fade.Modulate.A > 0f) return;
        _visiting = node;
        Fade(node.Name, EnterLevel);
    }

    void EnterLevel()
    {
        _worldMap.Close();
        _levels.ShapeOnly = _terrain.ShapeOnly;
        _terrain = _levels;
        _levelSky?.Terrain = _terrain;
        _terrain.ShowGrid = false;
        LoadLevelById(_visiting.Level);
        (_clear.Visible, _back.Visible) = (true, true);
        _clear.GrabFocus();
    }

    void Leave(bool cleared)
    {
        if (_visiting == null || _fade.Modulate.A > 0f) return;
        if (cleared) _progress.Cleared.Add(_visiting.Place);
        Fade("", ShowWorld);
    }

    void ShowWorld()
    {
        _visiting = null;
        (_clear.Visible, _back.Visible) = (false, false);
        _levelPath = $"{_terrain.DataRoot}/levels/{_world.Level}.json";
        ReadViews(_levelPath);
        _levels.Suspend();
        _worldMap.Terrain.ShapeOnly = _terrain.ShapeOnly;
        _terrain = _worldMap.Terrain;
        _levelSky?.Terrain = _terrain;
        _worldText.Text = "";
        if (!_worldMap.Open(_world, _progress)) return;
        GoToView(0);
        (_focus, _distance) = (_worldMap.Traveller, 120f);
        UpdateCamera();
        // WHY: the camera list is the map level's
        if (_panel != null) CallDeferred(nameof(BuildPanel));
    }

    /// <summary>Dark, then the slow part under a title, then light again.</summary>
    async void Fade(string title, Action load)
    {
        _worldText.Text = title;
        var tween = CreateTween();
        tween.TweenProperty(_fade, "modulate:a", 1f, 0.25);
        await ToSignal(tween, Tween.SignalName.Finished);
        // WHY: one more frame, so the dark one is on the screen while the load holds the thread
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        load();
        CreateTween().TweenProperty(_fade, "modulate:a", 0f, 0.5);
    }

    void StepWorld(double delta)
    {
        if (_worldMap == null || _fade.Modulate.A >= 1f) return;
        if (!OnWorldMap)
        {
            _worldText.Text = _visiting.Name;
            return;
        }
        if (!_worldMap.IsOpen)
        {
            _worldText.Text = "This world map can't be shown: the reasons are in the log";
            return;
        }
        if (_shownNear != _worldMap.Near || _worldText.Text.Length == 0)
        {
            _shownNear = _worldMap.Near;
            _worldText.Text = Doorstep(_shownNear) + WorldHint;
        }
        if (!_worldMap.Walking) return;
        _focus = _focus.Lerp(_worldMap.Traveller, 1f - Mathf.Exp(-6f * (float)delta));
        UpdateCamera();
    }

    string Doorstep(WorldNodeDefinition near)
    {
        if (near == null) return "";
        if (_worldMap.State(near.Place) != WorldNodeState.Locked) return $"{near.Name}: Enter or click to go in\n";
        var missing = near.Needs.Where(n => !_progress.Cleared.Contains(n)).Select(n => _world.Nodes.Find(o => o.Place == n).Name);
        return $"{near.Name} is locked: clear {string.Join(" and ", missing)} first\n";
    }
}
