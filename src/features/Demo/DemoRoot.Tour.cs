using Godot;

namespace Terrain;

/// <summary><c>--world id --tour dir</c>: plays the world map to its end through real input.</summary>
public partial class DemoRoot
{
    string _tourPath;

    async void Tour()
    {
        try { await PlayWorld(); }
        catch (InvalidOperationException e)
        {
            GD.PrintErr($"[Tour] FAILED: {e.Message}");
            GetTree().Quit(1);
            return;
        }
        GD.Print($"[Tour] ok: {_progress.Cleared.Count} levels cleared");
        GetTree().Quit();
    }

    async Task PlayWorld()
    {
        await Frames(30);
        Need(OnWorldMap, "the world map did not open");
        await Shot("map_start");
        string start = _worldMap.Selected;
        _terrain.Reroll(_terrain.Level.Seed);
        Need(_worldMap.Selected == start && _worldMap.Node(start) != null, "the map lost its places when its land was made anew");
        foreach (string way in new[] { "ui_left", "ui_right", "ui_up", "ui_down" }) await Press(way);
        Need(_worldMap.Selected != start, "the direction keys pick no other place");
        while (_world.Nodes.Find(n => _worldMap.State(n.Place) == WorldNodeState.Open) is { } next)
        {
            if (_world.Nodes.Find(n => _worldMap.State(n.Place) == WorldNodeState.Locked) is { } locked)
            {
                await Click(locked.Place);
                Need(!_worldMap.Travelling, $"set off for '{locked.Place}', which is locked");
            }
            await Travel(next);
            await PlayLevel(next);
        }
        Need(_progress.Cleared.Count == _world.Nodes.Count, "levels stayed locked to the end");
        await Shot("map_end");
    }

    async Task Travel(WorldNodeDefinition node)
    {
        if (_progress.At == node.Place) return;
        await Click(node.Place);
        Need(_worldMap.Travelling, $"clicking '{node.Place}' does not set off");
        await Frames(40);
        await Shot($"to_{node.Place}");
        await Until(() => !_worldMap.Travelling, $"never came to '{node.Place}'");
        Need(_progress.At == node.Place, $"came to '{_progress.At}' instead of '{node.Place}'");
        await Frames(30);
    }

    async Task PlayLevel(WorldNodeDefinition node)
    {
        if (_worldMap.Selected != node.Place) await Hover(node.Place);
        await Press("ui_accept");
        await Until(() => _terrain.Level.Id == node.Level && _fade.Modulate.A <= 0f, $"'{node.Level}' did not load");
        await Frames(30);
        await Shot($"level_{node.Place}");
        await Press("ui_accept");
        await Until(() => OnWorldMap && _fade.Modulate.A <= 0f, $"no way back from '{node.Level}'");
        Need(_worldMap.State(node.Place) == WorldNodeState.Cleared, $"'{node.Place}' did not count as cleared");
        await Frames(10);
    }

    static void Need(bool ok, string otherwise)
    {
        if (!ok) throw new InvalidOperationException(otherwise);
    }

    async Task Until(Func<bool> done, string otherwise)
    {
        for (ulong start = Time.GetTicksMsec(); !done() && Time.GetTicksMsec() - start < 20_000;) await Frames(1);
        Need(done(), otherwise);
    }

    async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async Task Press(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        await Frames(2);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
        await Frames(2);
    }

    async Task Hover(string place)
    {
        GetViewport().PushInput(new InputEventMouseMotion { Position = _worldMap.OnScreen(place) }, inLocalCoords: true);
        await Frames(2);
    }

    async Task Click(string place)
    {
        var at = _worldMap.OnScreen(place);
        foreach (bool pressed in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton { Position = at, ButtonIndex = MouseButton.Left, Pressed = pressed },
                inLocalCoords: true);
        await Frames(2);
    }

    async Task Shot(string name)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng($"{_tourPath}/{name}.png");
    }
}
