using Ricochet.Mp3Tag.Core.Model;

namespace Ricochet.Mp3Tag.Core.Undo;

/// <summary>One file's part in an undoable operation.</summary>
public sealed class UndoItem
{
    public required AudioFile File { get; init; }

    public string PathBefore { get; init; } = string.Empty;

    public string PathAfter { get; set; } = string.Empty;

    public TagState? Before { get; init; }

    public TagState? After { get; set; }
}

/// <summary>An operation as the user saw it: "Save tag", "Tag - Filename"...</summary>
public sealed class UndoStep(string description, List<UndoItem> items)
{
    public string Description { get; } = description;

    public List<UndoItem> Items { get; } = items;
}

/// <summary>
/// Undo and redo for everything that touches files on disk: saving tags,
/// renames and moves, actions and converters.
/// </summary>
/// <remarks>Each step remembers every file's tag and path before and after,
/// so undoing writes the old tag back and renames the file back.</remarks>
public sealed class UndoStack
{
    private readonly List<UndoStep> _undo = [];
    private readonly List<UndoStep> _redo = [];

    public int Limit { get; set; } = 50;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public string? NextUndo => _undo.Count > 0 ? _undo[^1].Description : null;

    public string? NextRedo => _redo.Count > 0 ? _redo[^1].Description : null;

    public event EventHandler? Changed;

    public void Push(UndoStep step)
    {
        if (step.Items.Count == 0) return;
        _undo.Add(step);
        if (_undo.Count > Limit) _undo.RemoveAt(0);
        _redo.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public UndoStep? PopUndo()
    {
        if (_undo.Count == 0) return null;
        var step = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(step);
        Changed?.Invoke(this, EventArgs.Empty);
        return step;
    }

    public UndoStep? PopRedo()
    {
        if (_redo.Count == 0) return null;
        var step = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(step);
        Changed?.Invoke(this, EventArgs.Empty);
        return step;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
