using System.Text;
using System.Text.RegularExpressions;
using Ricochet.Mp3Tag.Core.Model;

namespace Ricochet.Mp3Tag.Core.Scripting;

/// <summary>
/// A matching format string such as <c>%artist% - %title%</c> or
/// <c>%artist%\[%year%] %album%\%track% - %title%</c>, used to pull field
/// values out of file names, folder names, text lines and Guess Values.
/// </summary>
/// <remarks>
/// <para>Literal text must match exactly (ignoring case); each placeholder
/// takes as little as it can while still letting the rest match, and the
/// last one takes what remains. <c>%dummy%</c> matches and discards.</para>
/// <para>For file names, every <c>\</c> in the pattern reaches one folder
/// further up: the pattern is matched against that many trailing parts of
/// the path, without the extension.</para>
/// </remarks>
public sealed class MatchingPattern
{
    private readonly Regex _regex;
    private readonly List<string> _names = [];

    public MatchingPattern(string pattern)
    {
        Pattern = pattern;
        FolderLevels = pattern.Count(c => c == '\\');
        var sb = new StringBuilder("^");
        var i = 0;
        var groups = 0;
        var placeholders = 0;
        // Count placeholders first so the last can be greedy.
        foreach (Match m in Regex.Matches(pattern, "%[^%]+%")) placeholders++;
        while (i < pattern.Length)
        {
            if (pattern[i] == '%')
            {
                var end = pattern.IndexOf('%', i + 1);
                if (end > i + 1)
                {
                    var name = pattern.Substring(i + 1, end - i - 1);
                    groups++;
                    var group = "g" + _names.Count;
                    _names.Add(name);
                    sb.Append("(?<").Append(group).Append('>').Append(groups == placeholders ? ".*" : ".*?").Append(')');
                    i = end + 1;
                    continue;
                }
            }
            sb.Append(Regex.Escape(pattern[i].ToString()));
            i++;
        }
        sb.Append('$');
        _regex = new Regex(sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    }

    public string Pattern { get; }

    /// <summary>How many folders above the file the pattern reaches.</summary>
    public int FolderLevels { get; }

    public IReadOnlyList<string> Names => _names;

    /// <summary>Matches a piece of text. Returns null when it does not fit.</summary>
    public TagFields? Match(string text)
    {
        Match m;
        try
        {
            m = _regex.Match(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
        if (!m.Success) return null;
        var fields = new TagFields();
        for (var i = 0; i < _names.Count; i++)
        {
            var name = _names[i];
            if (name.Equals("dummy", StringComparison.OrdinalIgnoreCase)) continue;
            var value = m.Groups["g" + i].Value;
            var existing = fields.First(name);
            fields.SetJoined(name, existing.Length > 0 ? existing + " " + value : value);
        }
        return fields;
    }

    /// <summary>The part of a path this pattern is matched against: the file
    /// name without extension, plus one parent folder per <c>\</c>.</summary>
    public string SubjectFor(string path)
    {
        var withoutExt = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, Path.GetFileNameWithoutExtension(path));
        var parts = withoutExt.Split('\\');
        var take = Math.Min(parts.Length, FolderLevels + 1);
        return string.Join('\\', parts[^take..]);
    }

    public TagFields? MatchPath(string path) => Match(SubjectFor(path));
}
