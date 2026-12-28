using Godot;

namespace Terrain;

/// <summary>How a land is made: all at once (without a tree), or a bit each frame, so the game goes on drawing.</summary>
internal sealed class Pace(SceneTree tree = null)
{
    const ulong SliceMicroseconds = 14000;
    ulong _since = Time.GetTicksUsec();

    /// <summary>For plain C# only: with a tree it runs on another thread.</summary>
    public async Task<T> Work<T>(Func<T> work)
    {
        var made = tree == null ? work() : await Task.Run(work);
        _since = Time.GetTicksUsec();
        return made;
    }

    /// <summary>Between two pieces of work the engine needs on its own thread: lets a frame through when one is due.</summary>
    public async Task Breathe()
    {
        if (tree == null || Time.GetTicksUsec() - _since < SliceMicroseconds) return;
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        _since = Time.GetTicksUsec();
    }
}