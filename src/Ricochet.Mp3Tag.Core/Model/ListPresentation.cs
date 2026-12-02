using Ricochet.Mp3Tag.Core.Scripting;

namespace Ricochet.Mp3Tag.Core.Model;

/// <summary>What the file list shows in place of rows, or that it shows rows.</summary>
public enum ListState
{
    /// <summary>At least one row is shown.</summary>
    Files,

    /// <summary>No files are open.</summary>
    Empty,

    /// <summary>Files are being read and none are shown yet.</summary>
    Loading,

    /// <summary>Files are open but the filter hides all of them.</summary>
    NoMatches,
}

/// <summary>One step of the folder path above the list. A null
/// <see cref="Path"/> is a step that cannot be opened.</summary>
public sealed record Crumb(string Name, string? Path);

/// <summary>
/// The decisions behind the file list's presentation, kept here, away from
/// the UI, so they can be tested: which state to show, how the folder path
/// breaks into steps, and the one-line summary of a set of files.
/// </summary>
public static class ListPresentation
{
    public const string Ellipsis = "…";

    public static ListState State(int total, int shown, bool loading, string? filter)
    {
        if (shown > 0) return ListState.Files;
        if (loading) return ListState.Loading;
        if (total > 0) return string.IsNullOrWhiteSpace(filter) ? ListState.Files : ListState.NoMatches;
        return ListState.Empty;
    }

    /// <summary>
    /// The steps of a folder path, root first. A long path keeps its root and
    /// its last <paramref name="keep"/> − 1 folders, with one ellipsis step
    /// in between that opens the deepest folder it stands for.
    /// </summary>
    public static IReadOnlyList<Crumb> Crumbs(string? folder, int keep = 4)
    {
        var crumbs = new List<Crumb>();
        if (string.IsNullOrWhiteSpace(folder)) return crumbs;
        folder = folder.Trim();
        if (!System.IO.Path.IsPathFullyQualified(folder))
        {
            crumbs.Add(new Crumb(folder, null));
            return crumbs;
        }

        var root = System.IO.Path.GetPathRoot(folder) ?? string.Empty;
        crumbs.Add(new Crumb(root.TrimEnd('\\', '/'), root));
        var path = root;
        foreach (var part in folder[root.Length..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            path = System.IO.Path.Combine(path, part);
            crumbs.Add(new Crumb(part, path));
        }

        keep = Math.Max(keep, 2);
        if (crumbs.Count <= keep) return crumbs;
        var tail = crumbs.Skip(crumbs.Count - (keep - 1)).ToList();
        var hidden = crumbs[crumbs.Count - keep];
        var result = new List<Crumb> { crumbs[0], new(Ellipsis, hidden.Path) };
        result.AddRange(tail);
        return result;
    }

    /// <summary>"7 files · 0:07 · 423 KB".</summary>
    public static string Summary(IReadOnlyCollection<AudioFile> files)
    {
        var time = TimeSpan.FromSeconds(files.Sum(f => f.Info.Duration.TotalSeconds));
        return $"{files.Count} {(files.Count == 1 ? "file" : "files")} · {Format.LongDuration(time, false)} · {Format.Size(files.Sum(f => f.Size))}";
    }
}
