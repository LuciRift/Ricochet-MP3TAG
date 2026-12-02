using System.Text;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Scripting;

namespace Ricochet.Mp3Tag.Core.Export;

/// <summary>Choices made in the Export dialog.</summary>
public sealed class ExportRequest
{
    /// <summary>The output file; may contain placeholders. Empty uses the
    /// template's <c>$filename()</c>.</summary>
    public string FileName { get; set; } = string.Empty;

    public bool Append { get; set; }

    /// <summary>A format string; one output file per distinct value
    /// (for example <c>%_folderpath%</c>). Empty for a single file.</summary>
    public string OneFilePer { get; set; } = string.Empty;

    public bool WriteBom { get; set; } = true;

    public bool CreateDirectories { get; set; } = true;
}

/// <summary>
/// Export templates: text with format strings, where <c>$loop(key)</c> ...
/// <c>$loopend()</c> repeats its body for the files sorted by key.
/// </summary>
/// <remarks>
/// <para>A loop whose body holds another loop runs once per distinct key,
/// and the inner loop sees only that group's files; so
/// <c>$loop(%album%)%album%$loop(%track%)...$loopend()$loopend()</c> lists
/// each album with its tracks. A loop with no inner loop runs once per
/// file; <c>$loop(%album%,1)</c> keeps only the first file per album.</para>
/// <para>Outside any loop, placeholders see the first file. <c>%_counter%</c>
/// counts iterations of the innermost loop; <c>%_max_counter%</c> holds the
/// count of the last loop that finished.</para>
/// </remarks>
public static class ExportEngine
{
    private abstract record Part;

    private sealed record TextPart(string Script) : Part;

    private sealed record LoopPart(string Key, int Limit, List<Part> Body) : Part;

    /// <summary>The default file name a template asks for, if any.</summary>
    public static (string Name, string Encoding)? RequestedFileName(string template, AudioFile? first)
    {
        var context = new ScriptContext(first);
        var idx = template.IndexOf("$filename(", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var end = FindClose(template, idx + "$filename(".Length);
        if (end < 0) return null;
        Script.Run(template[idx..(end + 1)], context);
        return context.RequestedFileName;
    }

    /// <summary>Renders a template over files to text. The encoding the
    /// template asks for is returned alongside.</summary>
    public static (string Text, string Encoding) Render(string template, IReadOnlyList<AudioFile> files, string outputPath, IReadOnlyList<(string Name, string Value)>? columns = null)
    {
        var parts = Parse(template, 0, template.Length, out _);
        var totals = new ExportTotals(files.Count, files.Sum(f => f.Size), TimeSpan.FromSeconds(files.Sum(f => f.Info.Duration.TotalSeconds)));
        var context = new ScriptContext(files.FirstOrDefault())
        {
            OutputPath = outputPath,
            Totals = totals,
            Columns = columns ?? [],
        };
        var sb = new StringBuilder();
        Run(parts, files, context, sb);
        var encoding = context.RequestedFileName?.Encoding ?? "utf-8";
        return (sb.ToString(), encoding);
    }

    /// <summary>Renders and writes, honouring <see cref="ExportRequest"/>.
    /// Returns the files written.</summary>
    public static List<string> Export(string template, IReadOnlyList<AudioFile> files, ExportRequest request, string fallbackFolder)
    {
        var written = new List<string>();
        IEnumerable<IGrouping<string, AudioFile>> groups = string.IsNullOrWhiteSpace(request.OneFilePer)
            ? files.GroupBy(_ => string.Empty)
            : files.GroupBy(f => Script.Run(request.OneFilePer, new ScriptContext(f)), StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var list = group.ToList();
            if (list.Count == 0) continue;
            var first = list[0];
            var nameFormat = request.FileName;
            var requested = RequestedFileName(template, first);
            if (string.IsNullOrWhiteSpace(nameFormat)) nameFormat = DefaultName(requested?.Name);
            var name = Script.Run(nameFormat, new ScriptContext(first) { ValueFilter = new Files.FileNameRules().CleanValue });
            var path = Path.IsPathRooted(name) ? name : Path.Combine(fallbackFolder, name);
            path = Path.GetFullPath(path);

            var (text, encodingName) = Render(template, list, path);
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                if (request.CreateDirectories) Directory.CreateDirectory(dir);
                else if (!Directory.Exists(dir)) throw new DirectoryNotFoundException(dir);
            }
            var encoding = EncodingFor(encodingName, request.WriteBom);
            if (request.Append && File.Exists(path)) File.AppendAllText(path, text, encoding);
            else File.WriteAllText(path, text, encoding);
            written.Add(path);
        }
        return written;
    }

    /// <summary><c>$filename(csv,...)</c> names only an extension; a full
    /// name or path is used as it is.</summary>
    public static string DefaultName(string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested)) return "export.txt";
        return requested.Contains('.') || requested.Contains('\\') ? requested : "export." + requested;
    }

    private static Encoding EncodingFor(string name, bool bom) => name.ToLowerInvariant() switch
    {
        "ansi" => Encoding.GetEncoding(1252),
        "utf-16" or "utf16" or "unicode" => new UnicodeEncoding(false, bom),
        _ => new UTF8Encoding(bom),
    };

    private static void Run(List<Part> parts, IReadOnlyList<AudioFile> scope, ScriptContext context, StringBuilder sb)
    {
        foreach (var part in parts)
        {
            switch (part)
            {
                case TextPart text:
                    sb.Append(Script.Run(text.Script, context));
                    break;
                case LoopPart loop:
                    RunLoop(loop, scope, context, sb);
                    break;
            }
        }
    }

    private static void RunLoop(LoopPart loop, IReadOnlyList<AudioFile> scope, ScriptContext context, StringBuilder sb)
    {
        var keyed = scope.Select((f, i) => (File: f, Key: Script.Run(loop.Key, new ScriptContext(f)), Index: i))
            .OrderBy(x => x.Key, NaturalComparer.Instance)
            .ThenBy(x => x.Index)
            .ToList();
        var savedFile = context.File;
        var savedCounter = context.Counter;
        var nested = loop.Body.Any(p => p is LoopPart);
        var counter = 0;

        if (nested)
        {
            foreach (var group in keyed.GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                counter++;
                var files = group.Select(g => g.File).ToList();
                context.File = files[0];
                context.Counter = counter;
                Run(loop.Body, files, context, sb);
            }
        }
        else
        {
            var perKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in keyed)
            {
                if (loop.Limit > 0)
                {
                    perKey.TryGetValue(item.Key, out var seen);
                    if (seen >= loop.Limit) continue;
                    perKey[item.Key] = seen + 1;
                }
                counter++;
                context.File = item.File;
                context.Counter = counter;
                Run(loop.Body, [item.File], context, sb);
            }
        }
        context.File = savedFile;
        context.Counter = savedCounter;
        context.MaxCounter = counter;
    }

    /// <summary>Splits a template into text and loops between start and end.</summary>
    private static List<Part> Parse(string t, int start, int end, out int stoppedAt)
    {
        var parts = new List<Part>();
        var textStart = start;
        var i = start;
        while (i < end)
        {
            if (t[i] == '$' && Matches(t, i, "$loopend()"))
            {
                if (i > textStart) parts.Add(new TextPart(t[textStart..i]));
                stoppedAt = i + "$loopend()".Length;
                return parts;
            }
            if (t[i] == '$' && Matches(t, i, "$loop("))
            {
                if (i > textStart) parts.Add(new TextPart(t[textStart..i]));
                var argsStart = i + "$loop(".Length;
                var close = FindClose(t, argsStart);
                if (close < 0) break;
                var (key, limit) = SplitLoopArgs(t[argsStart..close]);
                var body = Parse(t, close + 1, end, out var after);
                parts.Add(new LoopPart(key, limit, body));
                i = after;
                textStart = i;
                continue;
            }
            if (t[i] == '\'')
            {
                // Skip raw text so a literal "$loop(" inside quotes is text.
                var q = t.IndexOf('\'', i + 1);
                i = q < 0 ? end : q + 1;
                continue;
            }
            i++;
        }
        if (end > textStart) parts.Add(new TextPart(t[textStart..end]));
        stoppedAt = end;
        return parts;
    }

    private static bool Matches(string t, int at, string word) =>
        string.Compare(t, at, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0;

    /// <summary>The index of the ')' closing a parenthesis opened just
    /// before <paramref name="from"/>.</summary>
    private static int FindClose(string t, int from)
    {
        var depth = 1;
        for (var i = from; i < t.Length; i++)
        {
            if (t[i] == '\'')
            {
                var q = t.IndexOf('\'', i + 1);
                if (q < 0) return -1;
                i = q;
                continue;
            }
            if (t[i] == '(') depth++;
            else if (t[i] == ')' && --depth == 0) return i;
        }
        return -1;
    }

    private static (string Key, int Limit) SplitLoopArgs(string args)
    {
        var depth = 0;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == '(') depth++;
            else if (args[i] == ')') depth--;
            else if (args[i] == ',' && depth == 0)
            {
                return (args[..i], int.TryParse(args[(i + 1)..].Trim(), out var n) ? n : 0);
            }
        }
        return (args, 0);
    }
}

/// <summary>Sorts "2" before "10", ignoring case.</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        x ??= string.Empty;
        y ??= string.Empty;
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
            {
                var si = i;
                var sj = j;
                while (i < x.Length && char.IsDigit(x[i])) i++;
                while (j < y.Length && char.IsDigit(y[j])) j++;
                var a = x[si..i].TrimStart('0');
                var b = y[sj..j].TrimStart('0');
                if (a.Length != b.Length) return a.Length.CompareTo(b.Length);
                var c = string.CompareOrdinal(a, b);
                if (c != 0) return c;
                continue;
            }
            var cmp = string.Compare(x[i].ToString(), y[j].ToString(), StringComparison.CurrentCultureIgnoreCase);
            if (cmp != 0) return cmp;
            i++;
            j++;
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }
}
