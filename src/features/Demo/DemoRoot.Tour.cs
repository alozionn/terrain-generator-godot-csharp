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
        Need(DirAccess.MakeDirRecursiveAbsolute(_tourPath) == Error.Ok, $"can't make the folder {_tourPath}");
        await Frames(30);
        Need(OnWorldMap, "the world map did not open");
        await Shot("map_start");
        string start = _worldMap.Near?.Place;
        KeepCamera(() => _terrain.Reroll(_terrain.Level.Seed));
        // WHY: the frame that made the land lasts seconds, and a timer started in it would be over at once
        await Frames(5);
        Need(start != null && _worldMap.Near?.Place == start, "the map lost its places when its land was made anew");
        await Hold("ui_down", 1.5f);
        Need(_worldMap.Near == null, "holding a direction does not walk off");
        await Shot("on_the_land");
        await Hold("ui_down", 6f);
        Need(_worldMap.Traveller.Y > 0f, "walked into the sea");
        await Shot("at_the_shore");
        while (_world.Nodes.Find(n => _worldMap.State(n.Place) == WorldNodeState.Open) is { } next)
        {
            if (_world.Nodes.Find(n => _worldMap.State(n.Place) == WorldNodeState.Locked) is { } locked)
            {
                await WalkUp(locked);
                await Press("ui_accept");
                Need(OnWorldMap, $"went into '{locked.Place}', which is locked");
                await Shot($"locked_{locked.Place}");
            }
            await WalkUp(next);
            await PlayLevel(next);
        }
        Need(_progress.Cleared.Count == _world.Nodes.Count, "levels stayed locked to the end");
        await Shot("map_end");
    }

    /// <summary>Zooms out until the place is in the picture and clicks it, again if the traveller stops short.</summary>
    async Task WalkUp(WorldNodeDefinition node)
    {
        var picture = GetViewport().GetVisibleRect().Grow(-60f);
        for (int legs = 0; _worldMap.Near != node && legs < 4; legs++)
        {
            for (int i = 0; i < 20 && !picture.HasPoint(_camera.UnprojectPosition(_worldMap.Spot(node.Place))); i++)
                Click(picture.GetCenter(), MouseButton.WheelDown);
            Click(_camera.UnprojectPosition(_worldMap.Spot(node.Place)), MouseButton.Left);
            await Frames(20);
            if (legs == 0) await Shot($"to_{node.Place}");
            await Until(() => !_worldMap.Walking, $"never stopped on the way to '{node.Place}'");
        }
        Need(_worldMap.Near == node, $"never came to '{node.Place}'");
    }

    async Task PlayLevel(WorldNodeDefinition node)
    {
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

    async Task Hold(string action, float seconds)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
        await Frames(30);
    }

    void Click(Vector2 at, MouseButton button)
    {
        foreach (bool pressed in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton { Position = at, ButtonIndex = button, Pressed = pressed },
                inLocalCoords: true);
    }

    async Task Shot(string name)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
        var saved = GetViewport().GetTexture().GetImage().SavePng($"{_tourPath}/{name}.png");
        Need(saved == Error.Ok, $"could not save {name}.png: {saved}");
    }
}
