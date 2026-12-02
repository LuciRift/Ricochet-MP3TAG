using System.Text;
using System.Text.RegularExpressions;
using Ricochet.Mp3Tag.Core.Export;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Playlists;
using Ricochet.Mp3Tag.Core.Scripting;

namespace Ricochet.Mp3Tag.Core.Actions;

/// <summary>Image work the Core cannot do without Windows imaging; the app
/// supplies it.</summary>
public interface ICoverProcessor
{
    /// <summary>Resizes and/or re-encodes an image. Returns null to keep it.</summary>
    (byte[] Data, string MimeType)? Adjust(byte[] data, int maxSize, string format, int quality, bool onlyShrink);
}

/// <summary>What actions need from outside the tag: export templates,
/// playlist settings, image processing.</summary>
public sealed class ActionServices
{
    public ICoverProcessor? Covers { get; set; }

    /// <summary>Looks up an export template's text by its name.</summary>
    public Func<string, string?> ExportTemplate { get; set; } = _ => null;

    public PlaylistOptions Playlists { get; set; } = new();

    public bool ExportWriteBom { get; set; } = true;

    /// <summary>Files written by the run (exports, playlists, covers), for the report.</summary>
    public List<string> Written { get; } = [];
}

/// <summary>Runs actions over files as one undoable step.</summary>
public static class ActionRunner
{
    public static OperationResult Run(Session session, IReadOnlyList<AudioFile> files, IReadOnlyList<ActionItem> actions, ActionServices services, string description,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken cancel = default)
    {
        var enabled = actions.Where(a => a.Enabled).ToList();
        var pendingNames = new Dictionary<AudioFile, string>();
        var errors = new List<(AudioFile, string)>();
        var counter = 0;
        var index = files.Select((f, i) => (f, i)).ToDictionary(p => p.f, p => p.i + 1);

        var result = session.Commit(description, files, file =>
        {
            counter = index[file];
            var name = file.FileNameWithoutExtension;
            foreach (var action in enabled)
            {
                try
                {
                    name = ApplyToFile(file, action, name, counter, services, session);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or RegexMatchTimeoutException)
                {
                    errors.Add((file, $"{ActionCatalog.Spec(action.Kind).Name}: {error.Message}"));
                }
            }
            if (!string.Equals(name, file.FileNameWithoutExtension, StringComparison.Ordinal)) pendingNames[file] = name;
            return true;
        }, progress, cancel);
        result.Errors.AddRange(errors);

        if (pendingNames.Count > 0)
        {
            var moves = pendingNames.Select(p =>
            {
                var clean = session.NameRules.CleanPath(session.NameRules.CleanValue(p.Value));
                return (p.Key, Path.Combine(p.Key.Directory, clean + "." + p.Key.Extension));
            }).ToList();
            var renamed = session.Rename(description + " (file names)", moves);
            result.Errors.AddRange(renamed.Errors);
        }

        // Actions that work on the selection as a whole run once, after the tags.
        foreach (var action in enabled)
        {
            try
            {
                switch (action.Kind)
                {
                    case ActionKind.Export:
                        var template = services.ExportTemplate(action.Get("template"))
                            ?? throw new IOException($"Export configuration \"{action.Get("template")}\" was not found.");
                        services.Written.AddRange(ExportEngine.Export(template, files, new ExportRequest
                        {
                            FileName = action.Get("file"),
                            Append = action.Flag("append"),
                            WriteBom = services.ExportWriteBom,
                        }, session.WorkingDirectory.Length > 0 ? session.WorkingDirectory : files.FirstOrDefault()?.Directory ?? "."));
                        break;
                    case ActionKind.GeneratePlaylists:
                        var options = new PlaylistOptions
                        {
                            FileNameFormat = action.Get("file"),
                            Extended = services.Playlists.Extended,
                            RelativePaths = services.Playlists.RelativePaths,
                            EntryFormat = services.Playlists.EntryFormat,
                            WriteBom = services.Playlists.WriteBom,
                        };
                        if (files.Count == 0) break;
                        if (action.Flag("perFolder")) services.Written.AddRange(PlaylistWriter.WritePerFolder(options, files));
                        else services.Written.Add(PlaylistWriter.Write(options, files, PlaylistWriter.ResolveName(options, files[0])));
                        break;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                result.Errors.Add((files.FirstOrDefault()!, error.Message));
            }
        }
        return result;
    }

    /// <summary>Applies one action to one file in memory. Returns the
    /// (possibly changed) file name without extension.</summary>
    internal static string ApplyToFile(AudioFile file, ActionItem a, string fileName, int counter, ActionServices services, Session session)
    {
        var ctx = new ScriptContext(file) { Counter = counter, WorkingDirectory = session.WorkingDirectory };

        IEnumerable<string> Targets(string field) =>
            field.Equals("_ALL", StringComparison.OrdinalIgnoreCase) ? file.Fields.Names.ToList() : [field];

        // Applies a text transform to every value of the chosen field(s),
        // including the file name when the field is _FILENAME.
        void Transform(string field, Func<string, string> f)
        {
            if (field.Equals("_FILENAME", StringComparison.OrdinalIgnoreCase))
            {
                fileName = f(fileName);
                return;
            }
            foreach (var name in Targets(field))
            {
                var values = file.Fields.Get(name).Select(f).ToList();
                file.Fields.Set(name, values);
            }
        }

        switch (a.Kind)
        {
            case ActionKind.Replace:
                {
                    var find = a.Get("find");
                    if (find.Length == 0) break;
                    var pattern = Regex.Escape(find);
                    if (a.Flag("wholeWord")) pattern = $@"(?<![\p{{L}}\p{{N}}]){pattern}(?![\p{{L}}\p{{N}}])";
                    var regex = Regexes.Get(pattern, a.Flag("caseSensitive") ? RegexOptions.CultureInvariant : RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                    var with = a.Get("replace").Replace("$", "$$");
                    if (regex is not null) Transform(a.Get("field"), v => regex.Replace(v, with));
                    break;
                }
            case ActionKind.ReplaceRegex:
                {
                    var options = a.Flag("caseSensitive") ? RegexOptions.CultureInvariant : RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
                    Transform(a.Get("field"), v => Regexes.Replace(v, a.Get("regex"), a.Get("replace"), options));
                    break;
                }
            case ActionKind.CaseConversion:
                {
                    var mode = a.Get("mode");
                    var separators = a.Get("separators");
                    var exceptions = a.Get("except").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    Transform(a.Get("field"), v =>
                    {
                        var converted = mode switch
                        {
                            "Lower case" => v.ToLowerInvariant(),
                            "Upper case" => v.ToUpperInvariant(),
                            "First letter upper case" => Case.Sentence(v),
                            _ => Case.Mixed(v, separators, lowerRest: true),
                        };
                        foreach (var word in exceptions)
                        {
                            converted = Regex.Replace(converted, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(word)}(?![\p{{L}}\p{{N}}])", word.Replace("$", "$$"), RegexOptions.IgnoreCase);
                        }
                        return converted;
                    });
                    break;
                }
            case ActionKind.ConvertCodepage:
                {
                    var from = Encoding.GetEncoding(a.Number("from", 1252));
                    var to = Encoding.GetEncoding(a.Number("to", 1251));
                    Transform(a.Get("field"), v => to.GetString(from.GetBytes(v)));
                    break;
                }
            case ActionKind.FormatValue:
                {
                    var field = a.Get("field");
                    var value = Script.Run(a.Get("format"), ctx);
                    if (field.Equals("_FILENAME", StringComparison.OrdinalIgnoreCase)) fileName = value;
                    else file.Fields.SetJoined(field, value);
                    break;
                }
            case ActionKind.GuessValues:
                {
                    var text = Script.Run(a.Get("source"), ctx);
                    var matcher = new MatchingPattern(a.Get("pattern"));
                    var found = matcher.Match(text);
                    if (found is null) break;
                    foreach (var name in matcher.Names.Where(n => !n.Equals("dummy", StringComparison.OrdinalIgnoreCase)))
                    {
                        if (name.Equals("_FILENAME", StringComparison.OrdinalIgnoreCase)) fileName = found.First(name);
                        else file.Fields.Set(name, found.Get(name));
                    }
                    break;
                }
            case ActionKind.SplitField:
                {
                    var sep = a.Get("separator");
                    if (sep.Length == 0) break;
                    foreach (var name in Targets(a.Get("field")))
                    {
                        var values = file.Fields.Get(name).SelectMany(v => v.Split(sep)).Select(v => v.Trim()).Where(v => v.Length > 0).ToList();
                        file.Fields.Set(name, values);
                    }
                    break;
                }
            case ActionKind.MergeDuplicateFields:
                foreach (var name in Targets(a.Get("field")))
                {
                    var values = file.Fields.Get(name);
                    if (values.Count > 1) file.Fields.Set(name, string.Join(a.Get("separator"), values));
                }
                break;
            case ActionKind.RemoveDuplicateFields:
                foreach (var name in Targets(a.Get("field")))
                {
                    file.Fields.Set(name, file.Fields.Get(name).Distinct(StringComparer.Ordinal).ToList());
                }
                break;
            case ActionKind.RemoveFields:
                {
                    var patterns = SplitList(a.Get("fields"));
                    foreach (var name in file.Fields.Names.ToList())
                    {
                        if (patterns.Any(p => Glob(p, name))) file.Fields.Remove(name);
                    }
                    break;
                }
            case ActionKind.RemoveFieldsExcept:
                {
                    var keep = SplitList(a.Get("fields"));
                    foreach (var name in file.Fields.Names.ToList())
                    {
                        if (!keep.Any(p => Glob(p, name))) file.Fields.Remove(name);
                    }
                    if (!a.Flag("keepCovers")) file.Covers.Clear();
                    break;
                }
            case ActionKind.ImportTextFile:
                {
                    var path = Script.Run(a.Get("file"), ctx);
                    if (!File.Exists(path)) break;
                    var text = ReadText(path).TrimEnd('\r', '\n');
                    file.Fields.Set(a.Get("field"), text);
                    break;
                }
            case ActionKind.ImportCover:
                {
                    var path = ResolveWildcard(Script.Run(a.Get("file"), ctx));
                    if (path is null) break;
                    var type = Enum.TryParse<CoverType>(a.Get("type"), out var t) ? t : CoverType.FrontCover;
                    var mode = a.Get("mode");
                    if (mode == "Skip if present" && file.Covers.Count > 0) break;
                    if (mode == "Replace all") file.Covers.Clear();
                    else if (mode == "Replace same type") file.Covers.RemoveAll(c => c.Type == type);
                    var data = File.ReadAllBytes(path);
                    var cover = new CoverArt(data, CoverArt.Sniff(data), type, a.Get("description"));
                    if (type == CoverType.FrontCover) file.Covers.Insert(0, cover);
                    else file.Covers.Add(cover);
                    break;
                }
            case ActionKind.ExportCover:
                {
                    var covers = a.Flag("all") ? file.Covers : file.Covers.Take(1).ToList();
                    var basePath = session.NameRules.CleanPath(Script.Run(a.Get("file"), ctx));
                    if (basePath.Length == 0) break;
                    for (var i = 0; i < covers.Count; i++)
                    {
                        var path = (i == 0 ? basePath : $"{basePath} ({i + 1})") + "." + covers[i].Extension;
                        if (File.Exists(path) && !a.Flag("overwrite")) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        File.WriteAllBytes(path, covers[i].Data);
                        lock (services.Written) services.Written.Add(path);
                    }
                    break;
                }
            case ActionKind.SetCoverProperties:
                {
                    var type = Enum.TryParse<CoverType>(a.Get("type"), out var t) ? t : CoverType.FrontCover;
                    var description = Script.Run(a.Get("description"), ctx);
                    var targets = a.Get("which") == "All" ? file.Covers : file.Covers.Take(1);
                    foreach (var c in targets)
                    {
                        c.Type = type;
                        c.Description = description;
                    }
                    break;
                }
            case ActionKind.AdjustCover:
                {
                    if (services.Covers is null) break;
                    for (var i = 0; i < file.Covers.Count; i++)
                    {
                        var c = file.Covers[i];
                        var adjusted = services.Covers.Adjust(c.Data, a.Number("maxSize", 1000), a.Get("format"), a.Number("quality", 90), a.Flag("onlyLarger"));
                        if (adjusted is { } x) file.Covers[i] = new CoverArt(x.Data, x.MimeType, c.Type, c.Description);
                    }
                    break;
                }
        }
        return fileName;
    }

    private static List<string> SplitList(string s) =>
        s.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static bool Glob(string pattern, string name)
    {
        if (!pattern.Contains('*') && !pattern.Contains('?')) return pattern.Equals(name, StringComparison.OrdinalIgnoreCase);
        var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
        return Regex.IsMatch(name, regex, RegexOptions.IgnoreCase);
    }

    private static string? ResolveWildcard(string path)
    {
        if (!path.Contains('*') && !path.Contains('?')) return File.Exists(path) ? path : null;
        var dir = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
        return Directory.EnumerateFiles(dir, Path.GetFileName(path)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    internal static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try
        {
            var text = new UTF8Encoding(false, true).GetString(bytes);
            return text.TrimStart('﻿');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }
}
