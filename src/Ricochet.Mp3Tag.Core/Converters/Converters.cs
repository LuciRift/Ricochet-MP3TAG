using System.Globalization;
using Ricochet.Mp3Tag.Core.Files;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Scripting;

namespace Ricochet.Mp3Tag.Core.Converters;

/// <summary>One row of a converter's preview: what a file has now, and what
/// it would have.</summary>
public sealed record PreviewRow(AudioFile File, string Before, string After, bool Ok = true);

/// <summary>
/// The five converters and the auto-numbering wizard. Each has a Preview,
/// which changes nothing, and an Apply, which goes through the session so
/// it can be undone.
/// </summary>
public static class Converter
{
    // ---------------------------------------------------------------- Tag - Filename

    /// <summary>The new full path for a file, from a format string such as
    /// <c>%artist% - %title%</c> or <c>D:\Music\%artist%\%album%\$num(%track%,2) %title%</c>.</summary>
    public static string TagToFilenameTarget(AudioFile file, string format, FileNameRules rules, int counter = 1, string workingDirectory = "")
    {
        var context = new ScriptContext(file) { Counter = counter, ValueFilter = rules.CleanValue, WorkingDirectory = workingDirectory };
        var generated = Script.Run(format, context).Trim();
        if (generated.Length == 0) return file.Path;
        generated = rules.CleanPath(generated);
        string full;
        if (Path.IsPathRooted(generated) && !(generated.StartsWith('\\') && !generated.StartsWith(@"\\", StringComparison.Ordinal)))
        {
            full = generated;
        }
        else
        {
            full = Path.GetFullPath(Path.Combine(file.Directory, generated.TrimStart('\\')));
        }
        return full + "." + file.Extension;
    }

    public static List<PreviewRow> PreviewTagToFilename(IReadOnlyList<AudioFile> files, string format, FileNameRules rules, string workingDirectory = "") =>
        files.Select((f, i) =>
        {
            var target = TagToFilenameTarget(f, format, rules, i + 1, workingDirectory);
            var shown = string.Equals(Path.GetDirectoryName(target), f.Directory, StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileName(target)
                : target;
            return new PreviewRow(f, f.FileName, shown, target != f.Path);
        }).ToList();

    public static OperationResult ApplyTagToFilename(Session session, IReadOnlyList<AudioFile> files, string format) =>
        session.Rename("Tag - Filename", files.Select((f, i) => (f, TagToFilenameTarget(f, format, session.NameRules, i + 1, session.WorkingDirectory))).ToList());

    // ---------------------------------------------------------------- Filename - Tag

    public static List<PreviewRow> PreviewFilenameToTag(IReadOnlyList<AudioFile> files, string pattern)
    {
        var matcher = new MatchingPattern(pattern);
        return files.Select(f =>
        {
            var subject = matcher.SubjectFor(f.Path);
            var fields = matcher.Match(subject);
            return fields is null
                ? new PreviewRow(f, subject, "(does not match)", false)
                : new PreviewRow(f, subject, Describe(fields));
        }).ToList();
    }

    public static OperationResult ApplyFilenameToTag(Session session, IReadOnlyList<AudioFile> files, string pattern)
    {
        var matcher = new MatchingPattern(pattern);
        return session.Commit("Filename - Tag", files, f =>
        {
            var fields = matcher.MatchPath(f.Path);
            if (fields is null) return false;
            foreach (var name in matcher.Names.Where(n => !n.Equals("dummy", StringComparison.OrdinalIgnoreCase)))
            {
                f.Fields.Set(name, fields.Get(name));
            }
            return true;
        });
    }

    // ---------------------------------------------------------------- Filename - Filename

    public static string FilenameToFilenameTarget(AudioFile file, string sourcePattern, string targetFormat, FileNameRules rules, int counter = 1)
    {
        var matcher = new MatchingPattern(sourcePattern);
        var matched = matcher.MatchPath(file.Path);
        if (matched is null) return file.Path;
        var context = new ScriptContext(file) { Overrides = matched, Counter = counter, ValueFilter = rules.CleanValue };
        var generated = rules.CleanPath(Script.Run(targetFormat, context).Trim());
        if (generated.Length == 0) return file.Path;
        var full = Path.IsPathRooted(generated) ? generated : Path.GetFullPath(Path.Combine(file.Directory, generated));
        return full + "." + file.Extension;
    }

    public static List<PreviewRow> PreviewFilenameToFilename(IReadOnlyList<AudioFile> files, string source, string target, FileNameRules rules) =>
        files.Select((f, i) =>
        {
            var matched = new MatchingPattern(source).MatchPath(f.Path) is not null;
            var newPath = FilenameToFilenameTarget(f, source, target, rules, i + 1);
            return new PreviewRow(f, f.FileName, matched ? Path.GetFileName(newPath) : "(does not match)", matched);
        }).ToList();

    public static OperationResult ApplyFilenameToFilename(Session session, IReadOnlyList<AudioFile> files, string source, string target) =>
        session.Rename("Filename - Filename", files.Select((f, i) => (f, FilenameToFilenameTarget(f, source, target, session.NameRules, i + 1))).ToList());

    // ---------------------------------------------------------------- Text file - Tag

    /// <summary>Lines of a text file (or pasted text), one per file, without
    /// blank lines.</summary>
    public static List<string> SplitLines(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).ToList();

    public static List<PreviewRow> PreviewTextToTag(IReadOnlyList<AudioFile> files, IReadOnlyList<string> lines, string pattern)
    {
        var matcher = new MatchingPattern(pattern);
        return files.Select((f, i) =>
        {
            if (i >= lines.Count) return new PreviewRow(f, f.FileName, "(no line)", false);
            var fields = matcher.Match(lines[i]);
            return fields is null ? new PreviewRow(f, lines[i], "(does not match)", false) : new PreviewRow(f, lines[i], Describe(fields));
        }).ToList();
    }

    public static OperationResult ApplyTextToTag(Session session, IReadOnlyList<AudioFile> files, IReadOnlyList<string> lines, string pattern)
    {
        var matcher = new MatchingPattern(pattern);
        var index = new Dictionary<AudioFile, int>();
        for (var i = 0; i < files.Count; i++) index[files[i]] = i;
        return session.Commit("Text file - Tag", files, f =>
        {
            var i = index[f];
            if (i >= lines.Count) return false;
            var fields = matcher.Match(lines[i]);
            if (fields is null) return false;
            foreach (var name in matcher.Names.Where(n => !n.Equals("dummy", StringComparison.OrdinalIgnoreCase)))
            {
                f.Fields.Set(name, fields.Get(name));
            }
            return true;
        });
    }

    // ---------------------------------------------------------------- Tag - Tag

    public static List<PreviewRow> PreviewTagToTag(IReadOnlyList<AudioFile> files, string field, string format) =>
        files.Select((f, i) => new PreviewRow(f, f.Fields.Joined(field), Script.Run(format, new ScriptContext(f) { Counter = i + 1 }))).ToList();

    public static OperationResult ApplyTagToTag(Session session, IReadOnlyList<AudioFile> files, string field, string format)
    {
        var counters = files.Select((f, i) => (f, i)).ToDictionary(p => p.f, p => p.i + 1);
        return session.Commit("Tag - Tag", files, f =>
        {
            var value = Script.Run(format, new ScriptContext(f) { Counter = counters[f] });
            SetField(f, field, value);
            return true;
        });
    }

    /// <summary>Sets a field, where <c>_FILENAME</c> is not a field and
    /// several values are separated with <c>\\</c>.</summary>
    internal static void SetField(AudioFile file, string field, string value) => file.Fields.SetJoined(field, value);

    // ---------------------------------------------------------------- Auto-numbering

    public static List<PreviewRow> PreviewAutoNumber(IReadOnlyList<AudioFile> files, AutoNumberOptions options)
    {
        var plan = AutoNumber(files, options);
        return plan.Select(p => new PreviewRow(p.File, $"{p.File.Fields.First("TRACK")} / {p.File.Fields.First("DISCNUMBER")}", $"{p.Track} / {p.Disc}")).ToList();
    }

    public static OperationResult ApplyAutoNumber(Session session, IReadOnlyList<AudioFile> files, AutoNumberOptions options)
    {
        var plan = AutoNumber(files, options).ToDictionary(p => p.File);
        return session.Commit("Auto-numbering", files, f =>
        {
            var p = plan[f];
            f.Fields.Set("TRACK", p.Track);
            if (options.WriteDiscNumber) f.Fields.Set("DISCNUMBER", p.Disc);
            return true;
        });
    }

    public static List<(AudioFile File, string Track, string Disc)> AutoNumber(IReadOnlyList<AudioFile> files, AutoNumberOptions o)
    {
        var raw = new List<(AudioFile File, int Track, int Disc)>();
        var track = o.BeginTrack;
        var disc = o.BeginDisc;
        string? lastDir = null;
        string? lastField = null;
        string? lastResetField = null;
        foreach (var f in files)
        {
            if (raw.Count > 0)
            {
                var newDisc = (o.NextDiscOnDirectoryChange && !string.Equals(lastDir, f.Directory, StringComparison.OrdinalIgnoreCase))
                    || (o.NextDiscOnFieldChange && !string.Equals(lastField, Script.Run(o.DiscField, new ScriptContext(f)), StringComparison.OrdinalIgnoreCase));
                var resetDisc = o.ResetDiscOnFieldChange && !string.Equals(lastResetField, Script.Run(o.ResetDiscField, new ScriptContext(f)), StringComparison.OrdinalIgnoreCase);
                if (resetDisc)
                {
                    disc = o.BeginDisc;
                    track = o.BeginTrack;
                }
                else if (newDisc)
                {
                    disc++;
                    if (o.ResetTrackOnNextDisc) track = o.BeginTrack;
                }
            }
            raw.Add((f, track, disc));
            track++;
            lastDir = f.Directory;
            lastField = o.NextDiscOnFieldChange ? Script.Run(o.DiscField, new ScriptContext(f)) : null;
            lastResetField = o.ResetDiscOnFieldChange ? Script.Run(o.ResetDiscField, new ScriptContext(f)) : null;
        }

        var maxDisc = raw.Count == 0 ? 0 : raw.Max(r => r.Disc);
        return raw.Select(r =>
        {
            var tracksOnDisc = o.ResetTrackOnNextDisc ? raw.Count(x => x.Disc == r.Disc) : raw.Count;
            var totalTracks = o.TotalTracksOverride > 0 ? o.TotalTracksOverride : tracksOnDisc;
            var t = r.Track.ToString(new string('0', Math.Max(1, o.TrackDigits)), CultureInfo.InvariantCulture);
            if (o.SaveTotalTracks) t += "/" + totalTracks.ToString(new string('0', Math.Max(1, o.TrackDigits)), CultureInfo.InvariantCulture);
            var d = r.Disc.ToString(new string('0', Math.Max(1, o.DiscDigits)), CultureInfo.InvariantCulture);
            if (o.SaveTotalDiscs) d += "/" + maxDisc.ToString(new string('0', Math.Max(1, o.DiscDigits)), CultureInfo.InvariantCulture);
            return (r.File, t, d);
        }).ToList();
    }

    public static string Describe(TagFields fields) =>
        string.Join("  |  ", fields.Names.Select(n => $"{n}: {fields.Joined(n)}"));
}

/// <summary>The auto-numbering wizard's choices.</summary>
public sealed class AutoNumberOptions
{
    public int BeginTrack { get; set; } = 1;
    public bool SaveTotalTracks { get; set; }
    public int TotalTracksOverride { get; set; }
    public int TrackDigits { get; set; } = 2;
    public bool WriteDiscNumber { get; set; }
    public int BeginDisc { get; set; } = 1;
    public bool SaveTotalDiscs { get; set; }
    public int DiscDigits { get; set; } = 1;
    public bool NextDiscOnDirectoryChange { get; set; }
    public bool NextDiscOnFieldChange { get; set; }
    public string DiscField { get; set; } = "%album%";
    public bool ResetTrackOnNextDisc { get; set; } = true;
    public bool ResetDiscOnFieldChange { get; set; }
    public string ResetDiscField { get; set; } = "%album%";

    /// <summary>Ctrl+Shift+K: start again at 1 in every folder.</summary>
    public static AutoNumberOptions PerFolder() => new() { NextDiscOnDirectoryChange = true, ResetTrackOnNextDisc = true };
}
