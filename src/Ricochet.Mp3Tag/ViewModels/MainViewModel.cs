using System.Collections.ObjectModel;
using Ricochet.Mp3Tag.Core;
using Ricochet.Mp3Tag.Core.Export;
using Ricochet.Mp3Tag.Core.Files;
using Ricochet.Mp3Tag.Core.Filtering;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Scripting;
using Ricochet.Mp3Tag.Core.Sources;
using Ricochet.Mp3Tag.Core.Tags;
using Ricochet.Mp3Tag.Services;

namespace Ricochet.Mp3Tag.ViewModels;

/// <summary>
/// The working state of the window: the loaded files, the list as filtered
/// and sorted, the selection, and every operation on them.
/// </summary>
/// <remarks>
/// Every operation that touches the disk runs on a worker thread through
/// <see cref="RunAsync"/>, one at a time, with progress in the status bar
/// and a Cancel button. The list is refreshed on the UI thread afterwards.
/// </remarks>
public sealed class MainViewModel : Observable
{
    private readonly Action<Action> _onUi;
    private readonly List<AudioFile> _all = [];
    private List<FileRow> _selected = [];
    private string _filter = string.Empty;
    private string? _filterError;
    private string _directory = string.Empty;
    private bool _busy;
    private string _busyText = string.Empty;
    private double _progress;
    private string _selectionStatus = string.Empty;
    private string _totalStatus = string.Empty;
    private string _message = string.Empty;
    private CancellationTokenSource? _cancel;
    private FilterExpression? _filterExpression;

    public MainViewModel(Action<Action> onUi, IDialogs dialogs)
    {
        _onUi = onUi;
        Dialogs = dialogs;
        Settings = SettingsStore.Load();
        Session = new Session(Settings.Tags) { NameRules = NameRules() };
        Session.Undo.Changed += (_, _) => _onUi(() => Raise(nameof(UndoText)));
        Web.Proxy = Settings.Proxy;
        Web.Version = Version;
        ScriptContext.AppName = "Ricochet MP3TAG " + Version;
        UpdateColumns();
    }

    public static string Version => typeof(MainViewModel).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    public IDialogs Dialogs { get; }

    public AppSettings Settings { get; }

    public Session Session { get; }

    /// <summary>The rows shown: every loaded file that passes the filter,
    /// in sort order.</summary>
    public ObservableCollection<FileRow> Rows { get; } = [];

    /// <summary>The visible columns, in order.</summary>
    public List<ColumnDef> Columns { get; private set; } = [];

    public IReadOnlyList<AudioFile> AllFiles => _all;

    public event EventHandler? ColumnsChanged;

    /// <summary>Raised after an operation changed files, so the Tag Panel
    /// reloads its values.</summary>
    public event EventHandler? FilesChanged;

    public event EventHandler? SelectionChanged;

    public string Directory
    {
        get => _directory;
        private set
        {
            if (Set(ref _directory, value)) Raise(nameof(Subtitle));
        }
    }

    public string Subtitle => string.IsNullOrEmpty(Directory) ? "No folder open" : Directory;

    public string Filter
    {
        get => _filter;
        set
        {
            if (Set(ref _filter, value)) ApplyFilter();
        }
    }

    public string? FilterError
    {
        get => _filterError;
        private set => Set(ref _filterError, value);
    }

    public bool Busy
    {
        get => _busy;
        private set => Set(ref _busy, value);
    }

    public string BusyText
    {
        get => _busyText;
        private set => Set(ref _busyText, value);
    }

    public double Progress
    {
        get => _progress;
        private set => Set(ref _progress, value);
    }

    public string SelectionStatus
    {
        get => _selectionStatus;
        private set => Set(ref _selectionStatus, value);
    }

    public string TotalStatus
    {
        get => _totalStatus;
        private set => Set(ref _totalStatus, value);
    }

    /// <summary>The last operation's result, in the status bar.</summary>
    public string Message
    {
        get => _message;
        set => Set(ref _message, value);
    }

    public string UndoText => Session.Undo.NextUndo is { } u ? "Undo " + u.ToLowerInvariant() : "Nothing to undo";

    public IReadOnlyList<FileRow> SelectedRows => _selected;

    public IReadOnlyList<AudioFile> Selected => _selected.Select(r => r.File).ToList();

    /// <summary>The selection, or every file in the list when nothing is
    /// selected (what Mp3tag's converters work on).</summary>
    public IReadOnlyList<AudioFile> SelectedOrAll => _selected.Count > 0 ? Selected : Rows.Select(r => r.File).ToList();

    public FileNameRules NameRules() => new()
    {
        Replacements = new Dictionary<string, string>(Settings.FileNameReplacements),
        MaxComponentLength = Settings.MaxFileNameLength,
    };

    public void SaveSettings()
    {
        try
        {
            SettingsStore.Save(Settings);
        }
        catch (IOException error)
        {
            AppLog.Write("Settings could not be saved: " + error.Message);
        }
    }

    /// <summary>Applies changed options: tag writing, file names, proxy.</summary>
    public void SettingsChanged()
    {
        Session.Engine.Options = Settings.Tags;
        Session.NameRules = NameRules();
        if (Web.Proxy != Settings.Proxy)
        {
            Web.Proxy = Settings.Proxy;
            Web.Reset();
        }
        UpdateColumns();
        SaveSettings();
    }

    public void UpdateColumns()
    {
        Columns = Settings.Columns.Where(c => c.Visible).ToList();
        ColumnsChanged?.Invoke(this, EventArgs.Empty);
        for (var i = 0; i < Rows.Count; i++) Rows[i].Refresh(Columns, i);
    }

    public void SetSelection(IEnumerable<FileRow> rows)
    {
        _selected = rows.ToList();
        UpdateStatus();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateStatus()
    {
        static string Describe(IReadOnlyCollection<AudioFile> files)
        {
            var time = TimeSpan.FromSeconds(files.Sum(f => f.Info.Duration.TotalSeconds));
            return $"{files.Count} {(files.Count == 1 ? "file" : "files")} · {Format.LongDuration(time, false)} · {Format.Size(files.Sum(f => f.Size))}";
        }
        SelectionStatus = _selected.Count > 0 ? "Selected: " + Describe(_selected.Select(r => r.File).ToList()) : "Nothing selected";
        TotalStatus = Rows.Count == _all.Count ? "Total: " + Describe(_all) : $"Shown: {Rows.Count} of {_all.Count} · " + Describe(Rows.Select(r => r.File).ToList());
    }

    // ------------------------------------------------------------ loading

    private bool Include(string path)
    {
        if (string.IsNullOrWhiteSpace(Settings.Extensions)) return Formats.IsSupported(path);
        var ext = Path.GetExtension(path).TrimStart('.');
        return Settings.Extensions.Split(';', ',', ' ').Any(e => e.Trim().TrimStart('*', '.').Equals(ext, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Opens a folder (replacing the list) or adds folders and files to it.</summary>
    public async Task LoadAsync(IReadOnlyList<string> items, bool add)
    {
        if (!add && !await ConfirmLeaveAsync()) return;
        var folder = items.FirstOrDefault(System.IO.Directory.Exists);
        var loaded = await RunAsync("Reading files", (progress, cancel) =>
        {
            var paths = FileOps.Expand(items, Settings.Subfolders).Where(Include)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (add)
            {
                var have = new HashSet<string>(_all.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
                paths = paths.Where(p => !have.Contains(p)).ToList();
            }
            return Session.Load(paths, progress, cancel);
        });
        if (loaded is null) return;

        if (!add)
        {
            _all.Clear();
            PendingMoves.Clear();
            Session.Undo.Clear();
            if (folder is not null)
            {
                Directory = folder;
                Session.WorkingDirectory = folder;
                Remember(folder);
            }
            else
            {
                Directory = items.Count == 1 ? Path.GetDirectoryName(items[0]) ?? string.Empty : "Files";
                Session.WorkingDirectory = Directory;
            }
        }
        var order = _all.Count;
        foreach (var file in loaded) file.Order = order++;
        _all.AddRange(loaded);
        Rebuild();
        Message = add ? $"Added {loaded.Count} files" : $"Read {loaded.Count} files";
    }

    private void Remember(string folder)
    {
        Settings.LastDirectory = folder;
        Settings.History.RemoveAll(h => h.Equals(folder, StringComparison.OrdinalIgnoreCase));
        Settings.History.Insert(0, folder);
        if (Settings.History.Count > 15) Settings.History.RemoveRange(15, Settings.History.Count - 15);
        SaveSettings();
    }

    /// <summary>Reads every file again from disk (F5), keeping the folder.</summary>
    public async Task ReloadAsync()
    {
        if (!await ConfirmLeaveAsync()) return;
        if (System.IO.Directory.Exists(Directory) && _all.All(f => f.Path.StartsWith(Directory, StringComparison.OrdinalIgnoreCase)))
        {
            await LoadAsync([Directory], add: false);
            return;
        }
        var paths = _all.Select(f => f.Path).Where(File.Exists).ToList();
        _all.Clear();
        await LoadAsync(paths, add: true);
    }

    /// <summary>Asks before throwing away unsaved Tag Panel edits.</summary>
    public async Task<bool> ConfirmLeaveAsync()
    {
        var dirty = UnsavedCount;
        if (dirty == 0 || !Settings.AskSaveOnLeave) return true;
        var answer = await Dialogs.AskYesNoCancelAsync("Save changes?", $"{dirty} files have changes that are not saved yet.", "Save", "Discard");
        if (answer < 0) return false;
        if (answer == 1) await SaveDirtyAsync();
        return true;
    }

    // ------------------------------------------------------------ list

    /// <summary>Re-filters and re-sorts the whole list.</summary>
    public void Rebuild()
    {
        var keep = _selected.Select(r => r.File).ToHashSet();
        var shown = _filterExpression is null ? _all : _all.Where(f => _filterExpression.Matches(f)).ToList();
        var sorted = Sort(shown);
        Rows.Clear();
        var i = 0;
        foreach (var file in sorted)
        {
            var row = new FileRow(file);
            row.Refresh(Columns, i++);
            Rows.Add(row);
        }
        _selected = Rows.Where(r => keep.Contains(r.File)).ToList();
        UpdateStatus();
        RowsRebuilt?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised when every row was replaced, so the view restores the
    /// selection.</summary>
    public event EventHandler? RowsRebuilt;

    private List<AudioFile> Sort(List<AudioFile> files)
    {
        var column = Settings.Columns.FirstOrDefault(c => c.Name == Settings.SortColumn);
        if (column is null) return files.OrderBy(f => f.Order).ToList();
        var format = string.IsNullOrEmpty(column.SortBy) ? column.Value : column.SortBy;
        var keys = files.ToDictionary(f => f, f => Script.Run(format, new ScriptContext(f)));
        var ordered = Settings.SortDescending
            ? files.OrderByDescending(f => keys[f], NaturalComparer.Instance)
            : files.OrderBy(f => keys[f], NaturalComparer.Instance);
        return ordered.ThenBy(f => f.Order).ToList();
    }

    /// <summary>Sorts by a column; the same column again reverses it.</summary>
    public void SortBy(ColumnDef column)
    {
        if (Settings.SortColumn == column.Name) Settings.SortDescending = !Settings.SortDescending;
        else
        {
            Settings.SortColumn = column.Name;
            Settings.SortDescending = false;
        }
        Rebuild();
        SaveSettings();
    }

    /// <summary>Back to the order the files were read in.</summary>
    public void ClearSort()
    {
        Settings.SortColumn = string.Empty;
        Rebuild();
    }

    /// <summary>Puts the list in a random order (and keeps it as the new
    /// reading order, so a playlist written next follows it).</summary>
    public void Shuffle()
    {
        var random = new Random();
        var order = 0;
        foreach (var file in _all.OrderBy(_ => random.Next())) file.Order = order++;
        Settings.SortColumn = string.Empty;
        Rebuild();
    }

    /// <summary>Moves the selected files one place up or down (Alt+Up/Down).</summary>
    public void MoveSelection(int delta)
    {
        if (_selected.Count == 0) return;
        Settings.SortColumn = string.Empty;
        var list = Rows.Select(r => r.File).ToList();
        var chosen = _selected.Select(r => r.File).ToHashSet();
        var indexes = list.Select((f, i) => (f, i)).Where(x => chosen.Contains(x.f)).Select(x => x.i).ToList();
        if (delta < 0 && indexes[0] == 0) return;
        if (delta > 0 && indexes[^1] == list.Count - 1) return;
        foreach (var i in delta < 0 ? indexes : Enumerable.Reverse(indexes))
        {
            (list[i], list[i + delta]) = (list[i + delta], list[i]);
        }
        var order = 0;
        foreach (var f in list) f.Order = order++;
        foreach (var f in _all.Except(list)) f.Order = order++;
        Rebuild();
    }

    private void ApplyFilter()
    {
        if (string.IsNullOrWhiteSpace(_filter))
        {
            _filterExpression = null;
            FilterError = null;
        }
        else
        {
            _filterExpression = FilterExpression.Parse(_filter);
            FilterError = _filterExpression.Error;
        }
        Rebuild();
    }


    /// <summary>Redraws the rows of files that changed.</summary>
    public void RefreshFiles(IEnumerable<AudioFile> files)
    {
        var set = files.ToHashSet();
        for (var i = 0; i < Rows.Count; i++)
        {
            if (set.Contains(Rows[i].File)) Rows[i].Refresh(Columns, i);
        }
        UpdateStatus();
        FilesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RefreshAll()
    {
        for (var i = 0; i < Rows.Count; i++) Rows[i].Refresh(Columns, i);
        UpdateStatus();
        FilesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Takes files out of the list (not off the disk).</summary>
    public void RemoveFromList(IReadOnlyCollection<AudioFile> files)
    {
        var set = files.ToHashSet();
        _all.RemoveAll(set.Contains);
        _selected.RemoveAll(r => set.Contains(r.File));
        for (var i = Rows.Count - 1; i >= 0; i--)
        {
            if (set.Contains(Rows[i].File)) Rows.RemoveAt(i);
        }
        UpdateStatus();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------ operations

    /// <summary>
    /// Runs work on a worker thread with progress and Cancel in the status
    /// bar. Returns null if another operation is running or it threw.
    /// </summary>
    public async Task<T?> RunAsync<T>(string what, Func<IProgress<(int Done, int Total)>, CancellationToken, T> work) where T : class
    {
        if (Busy) return null;
        Busy = true;
        BusyText = what + "…";
        Progress = 0;
        _cancel = new CancellationTokenSource();
        var cancel = _cancel.Token;
        var progress = new Progress<(int Done, int Total)>(p =>
        {
            Progress = p.Total == 0 ? 0 : 100.0 * p.Done / p.Total;
            BusyText = $"{what}… {p.Done} of {p.Total}";
        });
        try
        {
            return await Task.Run(() => work(progress, cancel), cancel);
        }
        catch (OperationCanceledException)
        {
            Message = what + ": cancelled";
            return null;
        }
        catch (Exception error)
        {
            AppLog.Write($"{what} failed: {error}");
            await Dialogs.MessageAsync("ERROR", what + " failed", error.Message);
            return null;
        }
        finally
        {
            Busy = false;
            _cancel.Dispose();
            _cancel = null;
        }
    }

    public void Cancel() => _cancel?.Cancel();

    /// <summary>Runs a tag operation and reports its result in the status
    /// bar, with a sheet listing any files that failed.</summary>
    public async Task<OperationResult?> OperateAsync(string what, string verb, IReadOnlyList<AudioFile> files,
        Func<IProgress<(int Done, int Total)>, CancellationToken, OperationResult> work)
    {
        var result = await RunAsync(what, work);
        if (result is null) return null;
        RefreshFiles(files);
        Message = result.Summary(verb);
        if (result.Errors.Count > 0)
        {
            await ShowErrorsAsync(what, result);
        }
        return result;
    }

    public Func<string, IReadOnlyList<string>, Task>? ErrorSheet { get; set; }

    private async Task ShowErrorsAsync(string what, OperationResult result)
    {
        var lines = result.Errors.Select(e => $"{e.File.FileName}: {e.Error}").ToList();
        if (ErrorSheet is not null) await ErrorSheet(what, lines);
    }

    /// <summary>Writes every file that has unsaved edits.</summary>
    public async Task SaveDirtyAsync()
    {
        var files = _all.Where(f => f.IsDirty || PendingMoves.ContainsKey(f)).ToList();
        if (files.Count == 0)
        {
            Message = "Nothing to save";
            return;
        }
        var moves = new Dictionary<AudioFile, (string? Name, string? Dir)>(PendingMoves);
        PendingMoves.Clear();
        await EditAsync("Save tag", files, file =>
        {
            if (moves.TryGetValue(file, out var move))
            {
                if (move.Name is not null) file.Fields.Set("_FILENAME", move.Name);
                if (move.Dir is not null) file.Fields.Set("_DIRECTORY", move.Dir);
            }
            return true;
        });
        Raise(nameof(UnsavedCount));
    }

    /// <summary>File name and folder edits from the Tag Panel, applied on Save.</summary>
    public Dictionary<AudioFile, (string? Name, string? Dir)> PendingMoves { get; } = [];

    public int UnsavedCount => _all.Count(f => f.IsDirty || PendingMoves.ContainsKey(f));

    public void UnsavedChanged() => Raise(nameof(UnsavedCount));

    /// <summary>
    /// Applies edits to files and writes them as one undoable step. A change
    /// to _FILENAME or _DIRECTORY renames or moves the file afterwards.
    /// </summary>
    public async Task<OperationResult?> EditAsync(string description, IReadOnlyList<AudioFile> files, Func<AudioFile, bool> change)
    {
        var result = await OperateAsync(description, "saved", files, (p, c) =>
        {
            var renames = new List<(AudioFile, string)>();
            var r = Session.Commit(description, files, file =>
            {
                change(file);
                var name = file.Fields.First("_FILENAME");
                var dir = file.Fields.First("_DIRECTORY");
                file.Fields.Remove("_FILENAME");
                file.Fields.Remove("_DIRECTORY");
                if (name.Length > 0 || dir.Length > 0)
                {
                    var target = Path.Combine(
                        dir.Length > 0 ? dir : file.Directory,
                        (name.Length > 0 ? Session.NameRules.CleanValue(name) : file.FileNameWithoutExtension) + Path.GetExtension(file.Path));
                    if (!target.Equals(file.Path, StringComparison.Ordinal)) renames.Add((file, target));
                }
                return true;
            }, p, c);
            if (renames.Count > 0)
            {
                var moved = Session.Rename(description + " (rename)", renames, p, c);
                r.Changed += moved.Changed;
                r.Errors.AddRange(moved.Errors);
            }
            return r;
        });
        return result;
    }

    public async Task RenameAsync(string description, IReadOnlyList<(AudioFile File, string NewPath)> moves) =>
        await OperateAsync(description, "renamed", moves.Select(m => m.File).ToList(), (p, c) => Session.Rename(description, moves, p, c));

    public async Task UndoAsync()
    {
        if (!Session.Undo.CanUndo)
        {
            Message = "Nothing to undo";
            return;
        }
        var outcome = await RunAsync("Undoing", (_, _) => Tuple.Create(Session.UndoLast()));
        if (outcome is null) return;
        var (description, result) = outcome.Item1;
        RefreshAll();
        Message = $"Undone: {description} ({result.Changed} files)";
        if (result.Errors.Count > 0) await ShowErrorsAsync("Undo", result);
    }

    public async Task RedoAsync()
    {
        if (!Session.Undo.CanRedo)
        {
            Message = "Nothing to redo";
            return;
        }
        var outcome = await RunAsync("Redoing", (_, _) => Tuple.Create(Session.RedoLast()));
        if (outcome is null) return;
        var (description, result) = outcome.Item1;
        RefreshAll();
        Message = $"Redone: {description} ({result.Changed} files)";
        if (result.Errors.Count > 0) await ShowErrorsAsync("Redo", result);
    }

    public async Task RemoveTagsAsync()
    {
        var files = Selected;
        if (files.Count == 0) return;
        if (Settings.ConfirmRemoveTag && !await Dialogs.ConfirmAsync(
            "Remove tags?", $"Remove the tags from {Plural(files.Count, "file")}? Undo (Ctrl+Z) can put them back.", "Remove tags", danger: true))
        {
            return;
        }
        await OperateAsync("Removing tags", "changed", files, (p, c) => Session.RemoveTags(files, p, c));
    }

    public async Task DeleteFilesAsync()
    {
        var files = Selected;
        if (files.Count == 0) return;
        var bin = Settings.UseRecycleBin;
        if (Settings.ConfirmDeleteFile && !await Dialogs.ConfirmAsync(
            "Delete files?",
            bin ? $"Move {Plural(files.Count, "file")} to the Recycle Bin?" : $"Delete {Plural(files.Count, "file")} for good? This cannot be undone.",
            "Delete", danger: true))
        {
            return;
        }
        var done = await RunAsync("Deleting", (_, _) =>
        {
            var paths = files.Select(f => f.Path).ToList();
            if (bin) FileOps.Recycle(paths);
            else FileOps.Delete(paths);
            return files.Where(f => !File.Exists(f.Path)).ToList();
        });
        if (done is null) return;
        RemoveFromList(done);
        Message = $"Deleted {Plural(done.Count, "file")}";
    }

    /// <summary>Copies or moves the selected files into a folder. A move is
    /// undoable; a copy adds nothing to the list.</summary>
    public async Task CopyOrMoveAsync(string folder, bool move)
    {
        var files = Selected;
        if (files.Count == 0) return;
        if (move)
        {
            await RenameAsync("Move files", files.Select(f => (f, Path.Combine(folder, f.FileName))).ToList());
            return;
        }
        var copied = await RunAsync("Copying", (p, c) =>
        {
            var errors = new List<string>();
            for (var i = 0; i < files.Count; i++)
            {
                c.ThrowIfCancellationRequested();
                try
                {
                    FileOps.Copy(files[i].Path, Path.Combine(folder, files[i].FileName));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    errors.Add($"{files[i].FileName}: {error.Message}");
                }
                p.Report((i + 1, files.Count));
            }
            return errors;
        });
        if (copied is null) return;
        Message = $"Copied {Plural(files.Count - copied.Count, "file")} to {folder}";
        if (copied.Count > 0 && ErrorSheet is not null) await ErrorSheet("Copy", copied);
    }

    public static string Plural(int n, string word) => n == 1 ? "1 " + word : $"{n} {word}s";
}
