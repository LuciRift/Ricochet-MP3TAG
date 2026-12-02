using Ricochet.Mp3Tag.Core.Files;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Tags;
using Ricochet.Mp3Tag.Core.Undo;

namespace Ricochet.Mp3Tag.Core;

/// <summary>What happened when an operation ran over several files.</summary>
public sealed class OperationResult
{
    public int Changed { get; set; }

    public int Unchanged { get; set; }

    public List<(AudioFile File, string Error)> Errors { get; } = [];

    public bool Cancelled { get; set; }

    public string Summary(string verb)
    {
        var text = $"{verb} {Changed} file{(Changed == 1 ? string.Empty : "s")}";
        if (Unchanged > 0) text += $", {Unchanged} unchanged";
        if (Errors.Count > 0) text += $", {Errors.Count} failed";
        if (Cancelled) text += " (cancelled)";
        return text;
    }
}

/// <summary>
/// The working set: the files loaded, the tag engine, file name rules and
/// undo. Every change that reaches the disk goes through here, so every
/// change can be undone.
/// </summary>
public sealed class Session
{
    public Session(TagOptions tagOptions)
    {
        Engine = new TagEngine(tagOptions);
    }

    public TagEngine Engine { get; }

    public UndoStack Undo { get; } = new();

    public FileNameRules NameRules { get; set; } = new();

    /// <summary>The folder last opened with Change Directory.</summary>
    public string WorkingDirectory { get; set; } = string.Empty;

    /// <summary>Reads every supported file under a folder, in parallel,
    /// sorted by path.</summary>
    public List<AudioFile> Load(IEnumerable<string> paths, IProgress<(int Done, int Total)>? progress, CancellationToken cancel)
    {
        var list = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var results = new AudioFile[list.Count];
        var done = 0;
        Parallel.For(0, list.Count, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount) }, i =>
        {
            results[i] = Engine.Read(list[i]);
            var n = Interlocked.Increment(ref done);
            if (n % 25 == 0 || n == list.Count) progress?.Report((n, list.Count));
        });
        return [.. results];
    }

    /// <summary>
    /// Changes files and writes them, as one undoable step. The change runs
    /// on each file; files whose tag did not change are not written.
    /// </summary>
    public OperationResult Commit(string description, IReadOnlyList<AudioFile> files, Func<AudioFile, bool> change,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken cancel = default)
    {
        var result = new OperationResult();
        var items = new List<UndoItem>();
        for (var i = 0; i < files.Count; i++)
        {
            if (cancel.IsCancellationRequested)
            {
                result.Cancelled = true;
                break;
            }
            var file = files[i];
            var before = file.Saved ?? file.Snapshot();
            var working = file.Snapshot();
            try
            {
                change(file);
                var after = file.Snapshot();
                var differs = !after.Fields.ContentEquals(before.Fields) || !SameCovers(after.Covers, before.Covers);
                if (!differs && !file.IsDirty)
                {
                    result.Unchanged++;
                }
                else
                {
                    Engine.Write(file);
                    items.Add(new UndoItem { File = file, PathBefore = file.Path, PathAfter = file.Path, Before = before, After = file.Snapshot() });
                    result.Changed++;
                }
            }
            catch (Exception error)
            {
                file.Restore(working);
                file.Error = error.Message;
                result.Errors.Add((file, error.Message));
            }
            progress?.Report((i + 1, files.Count));
        }
        Undo.Push(new UndoStep(description, items));
        return result;
    }

    /// <summary>Writes files with unsaved edits from the Tag Panel or the list.</summary>
    public OperationResult SaveDirty(IReadOnlyList<AudioFile> files, IProgress<(int Done, int Total)>? progress = null, CancellationToken cancel = default) =>
        Commit("Save tag", files.Where(f => f.IsDirty).ToList(), _ => true, progress, cancel);

    /// <summary>Renames or moves files as one undoable step.</summary>
    public OperationResult Rename(string description, IReadOnlyList<(AudioFile File, string NewPath)> moves,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken cancel = default)
    {
        var result = new OperationResult();
        var items = new List<UndoItem>();
        for (var i = 0; i < moves.Count; i++)
        {
            if (cancel.IsCancellationRequested)
            {
                result.Cancelled = true;
                break;
            }
            var (file, target) = moves[i];
            var from = file.Path;
            if (string.Equals(from, target, StringComparison.Ordinal))
            {
                result.Unchanged++;
                continue;
            }
            try
            {
                FileOps.Move(from, target);
                file.Path = target;
                items.Add(new UndoItem { File = file, PathBefore = from, PathAfter = target });
                result.Changed++;
            }
            catch (Exception error)
            {
                result.Errors.Add((file, error.Message));
            }
            progress?.Report((i + 1, moves.Count));
        }
        Undo.Push(new UndoStep(description, items));
        return result;
    }

    /// <summary>Removes tags (Ctrl+R) as an undoable step.</summary>
    public OperationResult RemoveTags(IReadOnlyList<AudioFile> files, IProgress<(int Done, int Total)>? progress = null, CancellationToken cancel = default)
    {
        var result = new OperationResult();
        var items = new List<UndoItem>();
        for (var i = 0; i < files.Count; i++)
        {
            if (cancel.IsCancellationRequested)
            {
                result.Cancelled = true;
                break;
            }
            var file = files[i];
            var before = file.Saved ?? file.Snapshot();
            try
            {
                Engine.RemoveTags(file);
                items.Add(new UndoItem { File = file, PathBefore = file.Path, PathAfter = file.Path, Before = before, After = file.Snapshot() });
                result.Changed++;
            }
            catch (Exception error)
            {
                result.Errors.Add((file, error.Message));
            }
            progress?.Report((i + 1, files.Count));
        }
        Undo.Push(new UndoStep("Remove tag", items));
        return result;
    }

    /// <summary>Undoes the last step. Returns its description, or null.</summary>
    public (string? Description, OperationResult Result) UndoLast() => Replay(Undo.PopUndo(), backwards: true);

    public (string? Description, OperationResult Result) RedoLast() => Replay(Undo.PopRedo(), backwards: false);

    private (string?, OperationResult) Replay(UndoStep? step, bool backwards)
    {
        var result = new OperationResult();
        if (step is null) return (null, result);
        IEnumerable<UndoItem> items = backwards ? Enumerable.Reverse(step.Items) : step.Items;
        foreach (var item in items)
        {
            try
            {
                var fromPath = backwards ? item.PathAfter : item.PathBefore;
                var toPath = backwards ? item.PathBefore : item.PathAfter;
                if (!string.Equals(fromPath, toPath, StringComparison.Ordinal))
                {
                    FileOps.Move(item.File.Path, toPath);
                    item.File.Path = toPath;
                }
                var state = backwards ? item.Before : item.After;
                if (state is not null)
                {
                    item.File.Restore(state);
                    Engine.Write(item.File);
                }
                result.Changed++;
            }
            catch (Exception error)
            {
                result.Errors.Add((item.File, error.Message));
            }
        }
        return (step.Description, result);
    }

    private static bool SameCovers(List<CoverArt> a, List<CoverArt> b) =>
        a.Count == b.Count && a.Zip(b).All(p =>
            p.First.Type == p.Second.Type && p.First.Description == p.Second.Description &&
            p.First.Data.AsSpan().SequenceEqual(p.Second.Data));
}
