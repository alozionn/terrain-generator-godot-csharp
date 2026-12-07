using Godot;

namespace Terrain;

/// <summary>
/// Edits and undo: every change goes through Edit or Commit, which snapshot the layout for undo, and the selection is
/// kept valid across them.
/// </summary>
public partial class LayoutEditor
{
    /// <summary>
    /// Makes a change to the layout as one undo step (changes with the same key within a second merge into one, so
    /// a spin box's clicks are one step; a null key never merges), then lays it out again.
    /// </summary>
    public void Edit(string key, Action change, bool rebuildInspector = false)
    {
        change();
        Commit(key, rebuildInspector);
    }

    /// <summary>Records the layout as it is now (after the map changed it directly while dragging).</summary>
    public void Commit(string key, bool rebuildInspector = true)
    {
        string json = LevelJson.Serialize(Layout);
        if (json == _history[_historyAt])
        {
            if (rebuildInspector) _inspector.Inspect(Selected);
            return;
        }
        ulong now = Time.GetTicksMsec();
        bool merge = key != null && key == _lastKey && now - _lastEditMs < 1000 && _historyAt > 0;
        _history.RemoveRange(_historyAt + 1, _history.Count - _historyAt - 1);
        if (merge) _history[_historyAt] = json;
        else
        {
            _history.Add(json);
            _historyAt++;
        }
        _lastKey = key;
        _lastEditMs = now;
        Changed(rebuildInspector);
    }

    public void Undo()
    {
        if (_historyAt == 0) return;
        _historyAt--;
        Restore();
    }

    public void Redo()
    {
        if (_historyAt >= _history.Count - 1) return;
        _historyAt++;
        Restore();
    }

    void Restore()
    {
        Layout = LevelJson.Deserialize<LayoutDefinition>(_history[_historyAt]);
        _lastKey = null;
        Changed(true);
    }

    void Changed(bool rebuildInspector)
    {
        Version++;
        _3dStale = true;
        ValidateSelection();
        if (rebuildInspector) _inspector.Inspect(Selected);
        UpdateTitle();
        Map.QueueRedraw();
        // WHY: lay out again once the edits pause
        _regenAt = Time.GetTicksMsec() / 1000.0 + 0.15;
    }

    public void Select(Selection s)
    {
        Selected = s ?? Selection.Graph;
        ValidateSelection();
        _inspector.Inspect(Selected);
        Map.QueueRedraw();
    }

    void ValidateSelection()
    {
        var s = Selected;
        bool ok = s.Kind switch
        {
            Pick.Place => Graph?.Place(s.Id) != null,
            Pick.Path => Graph != null && s.Index >= 0 && s.Index < Graph.Paths.Count,
            Pick.Pocket => Plan?.Place(s.Id) is { Role: PlaceRole.Pocket },
            Pick.Content => Graph?.Pockets.Contents.Any(c => c.Id == s.Id) == true,
            Pick.Piece => PiecesOf(s.Owner, s.Id).pieces is { } list && s.Index >= 0 && s.Index < list.Count,
            _ => true,
        };
        if (!ok) Selected = s.Kind == Pick.Piece && PiecesOf(s.Owner, s.Id).pieces != null
            ? new Selection(s.Owner, s.Id) : Selection.Graph;
    }
}
