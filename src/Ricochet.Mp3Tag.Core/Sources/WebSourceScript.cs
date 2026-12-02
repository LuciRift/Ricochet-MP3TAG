using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Scripting;

namespace Ricochet.Mp3Tag.Core.Sources;

/// <summary>
/// A Web Source description (.src file): where to search, and two parser
/// scripts that turn the result pages into a list and then into tags.
/// </summary>
public sealed class WebSourceDefinition
{
    public string Path { get; set; } = string.Empty;
    public Dictionary<string, string> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string IndexScript { get; set; } = string.Empty;
    public string AlbumScript { get; set; } = string.Empty;

    public string Name => Get("Name", System.IO.Path.GetFileNameWithoutExtension(Path));
    public string IndexUrl => Get("IndexUrl");
    public string AlbumUrl => Get("AlbumUrl");
    public string WordSeparator => Keys.TryGetValue("WordSeparator", out var w) ? w : Get("WordSeperator", "+");
    public string IndexFormat => Get("IndexFormat", "%_url%|%album%");
    public string Encoding => Get("Encoding", "url-utf-8");

    /// <summary>The search boxes: label, default format string, URL part.</summary>
    public List<(string Label, string Default, string UrlPart)> SearchBy
    {
        get
        {
            var raw = Get("SearchBy");
            if (raw.Length == 0) return [("Search", "$if2(%albumartist%,%artist%) %album%", string.Empty)];
            var parts = raw.Split("||");
            var list = new List<(string, string, string)>();
            for (var i = 0; i + 1 < parts.Length; i += 3)
            {
                list.Add((parts[i], parts[i + 1], i + 2 < parts.Length ? parts[i + 2] : string.Empty));
            }
            return list;
        }
    }

    public string Get(string key, string fallback = "") => Keys.TryGetValue(key, out var v) ? v : fallback;

    /// <summary>Reads a .src file, following [Include].</summary>
    public static WebSourceDefinition Load(string path)
    {
        var def = new WebSourceDefinition { Path = path };
        Merge(def, path, 0);
        return def;
    }

    private static void Merge(WebSourceDefinition def, string path, int depth)
    {
        var text = Actions.ActionRunner.ReadText(path);
        var lines = text.Replace("\r\n", "\n").Split('\n');
        string? section = null;
        var script = new StringBuilder();
        void Close()
        {
            if (section is null) return;
            if (section.Equals("ParserScriptIndex", StringComparison.OrdinalIgnoreCase)) def.IndexScript = script.ToString();
            else if (section.Equals("ParserScriptAlbum", StringComparison.OrdinalIgnoreCase)) def.AlbumScript = script.ToString();
            section = null;
            script.Clear();
        }
        foreach (var line in lines)
        {
            var m = Regex.Match(line, @"^\[([A-Za-z]+)\]=(.*)$");
            if (m.Success)
            {
                Close();
                var key = m.Groups[1].Value;
                var value = m.Groups[2].Value.TrimEnd('\r');
                if (key.StartsWith("ParserScript", StringComparison.OrdinalIgnoreCase))
                {
                    section = key;
                    if (value.Trim() is { Length: > 0 } inline && inline != "...") script.AppendLine(inline);
                    continue;
                }
                if (key.Equals("Include", StringComparison.OrdinalIgnoreCase) && depth < 5)
                {
                    var inc = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path) ?? string.Empty, value.Trim());
                    if (File.Exists(inc)) Merge(def, inc, depth + 1);
                    continue;
                }
                def.Keys[key] = value;
                continue;
            }
            if (section is not null) script.AppendLine(line);
        }
        Close();
    }
}

/// <summary>A <see cref="WebSourceDefinition"/> run as a tag source.</summary>
public sealed class WebSource(WebSourceDefinition definition, Func<string, string?> variable) : ITagSource
{
    public WebSourceDefinition Definition { get; } = definition;

    public string Name => Definition.Name;

    public IReadOnlyList<string> SearchFields => Definition.SearchBy.Select(s => s.Label).ToList();

    public async Task<List<SearchResult>> SearchAsync(SourceQuery query, CancellationToken cancel)
    {
        var boxes = new[] { query.Artist, query.Album, query.Free };
        var searchBy = Definition.SearchBy;
        var url = Definition.IndexUrl;
        for (var i = 0; i < searchBy.Count; i++)
        {
            var value = Encode(i < boxes.Length ? boxes[i] : string.Empty);
            if (searchBy[i].UrlPart.Length > 0) url += searchBy[i].UrlPart.Replace("%s", value);
            else if (url.Contains("%s")) url = ReplaceFirst(url, "%s", value);
        }
        if (url.Contains("%s")) url = url.Replace("%s", Encode(query.Combined));
        if (url.Length == 0) url = Definition.AlbumUrl;
        var page = await Fetch(url, cancel);
        var runner = new ParserScript(Definition.IndexScript, page, variable) { CurrentUrl = url };
        runner.Run();

        var format = Definition.IndexFormat.Split('|');
        var results = new List<SearchResult>();
        foreach (var line in runner.Output("").Replace("\r", string.Empty).Split('\n'))
        {
            if (line.Trim().Length == 0) continue;
            var cells = line.Split('|');
            string Cell(string placeholder)
            {
                var i = Array.FindIndex(format, f => f.Trim().Equals(placeholder, StringComparison.OrdinalIgnoreCase));
                return i >= 0 && i < cells.Length ? cells[i].Trim() : string.Empty;
            }
            var link = Cell("%_url%");
            if (link.Length == 0) continue;
            var others = format.Select((f, i) => (f, i)).Where(x => !x.f.Trim().StartsWith("%_", StringComparison.Ordinal) && x.i < cells.Length)
                .Select(x => cells[x.i].Trim()).Where(s => s.Length > 0).ToList();
            results.Add(new SearchResult(link, Cell("%album%").Length > 0 ? Cell("%album%") : string.Join(" · ", others),
                Cell("%artist%"), Cell("%year%"), string.Join(" · ", others.Skip(1)), Cell("%_coverurl%") is { Length: > 0 } c ? c : null));
        }
        return results;
    }

    public async Task<Release> GetReleaseAsync(SearchResult result, CancellationToken cancel)
    {
        var url = result.Id.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? result.Id : Definition.AlbumUrl + result.Id;
        var page = await Fetch(url, cancel);
        var runner = new ParserScript(Definition.AlbumScript, page, variable) { CurrentUrl = url };
        runner.Run();
        var release = new Release { Source = Name, Url = url };
        var trackCount = 0;
        var perTrack = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in runner.Outputs)
        {
            if (name.Length == 0 || name.Equals("CurrentUrl", StringComparison.OrdinalIgnoreCase)) continue;
            var v = value.Trim();
            if (name.Equals("COVERURL", StringComparison.OrdinalIgnoreCase))
            {
                release.CoverUrls.AddRange(v.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                continue;
            }
            if (v.Contains('|'))
            {
                var parts = v.Split('|').ToList();
                if (parts.Count > 0 && parts[^1].Trim().Length == 0) parts.RemoveAt(parts.Count - 1);
                perTrack[name] = parts.Select(p => p.Trim()).ToList();
                trackCount = Math.Max(trackCount, parts.Count);
            }
            else if (v.Length > 0)
            {
                release.Album.Set(name, v);
            }
        }
        for (var i = 0; i < trackCount; i++)
        {
            var fields = new TagFields();
            foreach (var (name, values) in perTrack)
            {
                if (i < values.Count && values[i].Length > 0) fields.SetJoined(name, values[i]);
            }
            release.Tracks.Add(fields);
        }
        return release;
    }

    private string Encode(string s)
    {
        s = s.Trim();
        var sep = Definition.WordSeparator;
        string Join(Func<string, string> enc) => string.Join(sep, s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(enc));
        return Definition.Encoding.ToLowerInvariant() switch
        {
            "iso-8859-1" or "ansi" => Join(w => System.Web.HttpUtility.UrlEncode(w, System.Text.Encoding.GetEncoding(1252))),
            "utf-8" => Join(w => w),
            "url" => Join(w => System.Web.HttpUtility.UrlEncode(w, System.Text.Encoding.GetEncoding(1252))),
            _ => Join(Uri.EscapeDataString),
        };
    }

    private static string ReplaceFirst(string s, string find, string with)
    {
        var i = s.IndexOf(find, StringComparison.Ordinal);
        return i < 0 ? s : s[..i] + with + s[(i + find.Length)..];
    }

    private async Task<string> Fetch(string url, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (Definition.Get("UserAgent") != "1") request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) RicochetMP3TAG/" + Web.Version);
        using var response = await Web.Client.SendAsync(request, cancel);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(cancel);
        var charset = response.Content.Headers.ContentType?.CharSet;
        try
        {
            if (!string.IsNullOrEmpty(charset)) return System.Text.Encoding.GetEncoding(charset.Trim('"')).GetString(bytes);
        }
        catch (ArgumentException)
        {
        }
        return System.Text.Encoding.UTF8.GetString(bytes);
    }
}

/// <summary>A parser script failed (a FindLine did not find, for example).</summary>
public sealed class ParserScriptException(string message) : Exception(message);

/// <summary>
/// The Web Source parser language: a cursor over the page's lines, and
/// commands that move it and copy text to named outputs.
/// </summary>
public sealed class ParserScript
{
    private readonly List<string[]> _commands = [];
    private readonly Func<string, string?> _variable;
    private List<string> _lines;
    private int _line;
    private int _pos;
    private string _current = string.Empty;
    private bool _trim = true;
    private readonly Dictionary<string, StringBuilder> _outputs = new(StringComparer.OrdinalIgnoreCase);

    // JSON mode
    private JsonElement? _jsonRoot;
    private readonly Stack<JsonElement> _jsonObjects = new();
    private readonly Stack<(JsonElement Array, int Index, int Start, bool Reverse)> _jsonLoops = new();

    public ParserScript(string script, string input, Func<string, string?> variable)
    {
        _variable = variable;
        _lines = Split(input);
        foreach (var raw in script.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//", StringComparison.Ordinal)) continue;
            _commands.Add(Tokenize(line));
        }
        _outputs[string.Empty] = new StringBuilder();
    }

    public string CurrentUrl { get; set; } = string.Empty;

    /// <summary>The safety net against a While that never ends.</summary>
    public int MaxSteps { get; set; } = 2_000_000;

    public IEnumerable<(string Name, string Value)> Outputs => _outputs.Select(o => (o.Key, o.Value.ToString()));

    public string Output(string name) => _outputs.TryGetValue(name, out var sb) ? sb.ToString() : string.Empty;

    private static List<string> Split(string input) => input.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();

    private string Line => _line < _lines.Count ? _lines[_line] : string.Empty;

    private string Rest => _pos < Line.Length ? Line[_pos..] : string.Empty;

    private static string[] Tokenize(string line)
    {
        var tokens = new List<string>();
        var i = 0;
        while (i < line.Length)
        {
            if (char.IsWhiteSpace(line[i]))
            {
                i++;
                continue;
            }
            if (line[i] == '"')
            {
                var sb = new StringBuilder();
                i++;
                while (i < line.Length)
                {
                    if (line[i] == '\\' && i + 1 < line.Length && line[i + 1] is '"' or '\\')
                    {
                        sb.Append(line[i + 1]);
                        i += 2;
                        continue;
                    }
                    if (line[i] == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            sb.Append('"');
                            i += 2;
                            continue;
                        }
                        break;
                    }
                    sb.Append(line[i]);
                    i++;
                }
                i++;
                tokens.Add(sb.ToString());
                continue;
            }
            var start = i;
            while (i < line.Length && !char.IsWhiteSpace(line[i])) i++;
            tokens.Add(line[start..i]);
        }
        return [.. tokens];
    }

    private void Emit(string text)
    {
        if (!_outputs.TryGetValue(_current, out var sb)) _outputs[_current] = sb = new StringBuilder();
        sb.Append(_trim ? text.Trim() : text);
    }

    private string Expand(string s)
    {
        if (!s.Contains('%')) return s;
        return Regex.Replace(s, "%([A-Za-z0-9_]+)%", m =>
        {
            var name = m.Groups[1].Value;
            if (name.Equals("output", StringComparison.OrdinalIgnoreCase)) return Output(_current);
            if (name.Equals("CurrentUrl", StringComparison.OrdinalIgnoreCase)) return CurrentUrl;
            return _outputs.ContainsKey(name) ? Output(name) : m.Value;
        });
    }

    public void Run()
    {
        var pc = 0;
        var steps = 0;
        var doStack = new Stack<int>();
        while (pc < _commands.Count)
        {
            if (++steps > MaxSteps) throw new ParserScriptException("The script ran too long (a loop that never ends?).");
            var cmd = _commands[pc];
            var name = cmd[0];
            string A(int i) => i < cmd.Length ? Expand(cmd[i]) : string.Empty;
            int N(int i, int fallback = 0) => i < cmd.Length && int.TryParse(cmd[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;
            var next = pc + 1;

            switch (name.ToLowerInvariant())
            {
                case "findline":
                case "findlinenocase":
                    {
                        var what = A(1);
                        var count = Math.Max(1, N(2, 1));
                        var comparison = name.Equals("findlinenocase", StringComparison.OrdinalIgnoreCase) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                        var found = -1;
                        for (int l = _line, seen = 0; l < _lines.Count; l++)
                        {
                            var hay = l == _line ? Rest : _lines[l];
                            if (hay.Contains(what, comparison) && ++seen == count)
                            {
                                found = l;
                                break;
                            }
                        }
                        if (found < 0)
                        {
                            if (N(3) == 1) break;
                            throw new ParserScriptException($"FindLine \"{what}\" was not found.");
                        }
                        _line = found;
                        _pos = 0;
                        break;
                    }
                case "findinline":
                    {
                        var what = A(1);
                        var count = Math.Max(1, N(2, 1));
                        var at = _pos;
                        var found = -1;
                        for (var k = 0; k < count; k++)
                        {
                            found = Line.IndexOf(what, at, StringComparison.Ordinal);
                            if (found < 0) break;
                            at = found + what.Length;
                        }
                        if (found < 0)
                        {
                            if (N(3) == 1) break;
                            throw new ParserScriptException($"FindInLine \"{what}\" was not found.");
                        }
                        _pos = found + what.Length;
                        break;
                    }
                case "gotochar": _pos = Math.Max(0, N(1) - 1); break;
                case "gotoline":
                    _line = Math.Clamp(N(1) - 1, 0, Math.Max(0, _lines.Count - 1));
                    _pos = 0;
                    break;
                case "movechar": _pos = Math.Max(0, _pos + N(1)); break;
                case "moveline":
                    {
                        var target = _line + N(1);
                        if ((target < 0 || target >= _lines.Count) && N(2) != 1) throw new ParserScriptException("MoveLine went past the page.");
                        _line = Math.Clamp(target, 0, Math.Max(0, _lines.Count - 1));
                        _pos = 0;
                        break;
                    }
                case "skipchars":
                    {
                        var set = A(1);
                        while (_pos < Line.Length && set.Contains(Line[_pos])) _pos++;
                        break;
                    }
                case "trim": _trim = !A(1).Equals("off", StringComparison.OrdinalIgnoreCase); break;
                case "unspace":
                    if (_line < _lines.Count) _lines[_line] = _lines[_line].Trim();
                    _pos = 0;
                    break;
                case "say": Emit(A(1)); break;
                case "sayuntil":
                    {
                        var what = A(1);
                        var end = Line.IndexOf(what, Math.Min(_pos, Line.Length), StringComparison.Ordinal);
                        if (end < 0) end = Line.Length;
                        Emit(Line[Math.Min(_pos, Line.Length)..end]);
                        _pos = end;
                        break;
                    }
                case "sayuntilml":
                    {
                        var what = A(1);
                        var sb = new StringBuilder();
                        while (_line < _lines.Count)
                        {
                            var end = Line.IndexOf(what, Math.Min(_pos, Line.Length), StringComparison.Ordinal);
                            if (end >= 0)
                            {
                                sb.Append(Line[Math.Min(_pos, Line.Length)..end]);
                                _pos = end;
                                break;
                            }
                            sb.Append(Rest).Append(' ');
                            _line++;
                            _pos = 0;
                        }
                        Emit(sb.ToString());
                        break;
                    }
                case "sayrest":
                    Emit(Rest);
                    _pos = Line.Length;
                    break;
                case "saynchars":
                    {
                        var n = Math.Clamp(N(1), 0, Math.Max(0, Line.Length - _pos));
                        Emit(Line.Substring(Math.Min(_pos, Line.Length), n));
                        _pos += n;
                        break;
                    }
                case "saynextnumber":
                    {
                        while (_pos < Line.Length && !char.IsDigit(Line[_pos])) _pos++;
                        var start = _pos;
                        while (_pos < Line.Length && (char.IsDigit(Line[_pos]) || (Line[_pos] == '.' && _pos + 1 < Line.Length && char.IsDigit(Line[_pos + 1])))) _pos++;
                        Emit(Line[start.._pos]);
                        break;
                    }
                case "saynextword":
                    {
                        while (_pos < Line.Length && char.IsWhiteSpace(Line[_pos])) _pos++;
                        var start = _pos;
                        while (_pos < Line.Length && !char.IsWhiteSpace(Line[_pos])) _pos++;
                        Emit(Line[start.._pos]);
                        break;
                    }
                case "saynewline":
                    {
                        var saved = _trim;
                        _trim = false;
                        Emit("\r\n");
                        _trim = saved;
                        break;
                    }
                case "sayoutput": Emit(Output(A(1))); break;
                case "sayvar": Emit(_variable(A(1)) ?? string.Empty); break;
                case "sayformat": Emit(FormatWithOutputs(cmd.Length > 1 ? cmd[1] : string.Empty)); break;
                case "saydate":
                    {
                        var number = NumberAt();
                        if (number is { } n)
                        {
                            var seconds = A(1).Equals("ms", StringComparison.OrdinalIgnoreCase) ? n / 1000 : n;
                            Emit(DateTimeOffset.FromUnixTimeSeconds((long)seconds).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                        }
                        break;
                    }
                case "sayduration":
                    {
                        var number = NumberAt();
                        if (number is { } n)
                        {
                            var unit = A(1).ToLowerInvariant();
                            var t = unit == "ms" ? TimeSpan.FromMilliseconds(n) : unit == "m" ? TimeSpan.FromMinutes(n) : TimeSpan.FromSeconds(n);
                            var text = N(2) == 1 || t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
                            if (N(3) == 1) text += "." + t.Milliseconds.ToString("000", CultureInfo.InvariantCulture);
                            Emit(text);
                        }
                        break;
                    }
                case "sayregexp":
                    {
                        var regex = Regexes.Get(A(1), RegexOptions.None);
                        if (regex is null) break;
                        var sep = cmd.Length > 2 ? A(2) : " ";
                        var stopAt = cmd.Length > 3 ? A(3) : null;
                        var text = string.Join("\n", _lines.Skip(_line).Select((l, i) => i == 0 ? Rest : l));
                        if (stopAt is not null)
                        {
                            var stop = text.IndexOf(stopAt, StringComparison.Ordinal);
                            if (stop < 0) break;
                            text = text[..stop];
                        }
                        Emit(string.Join(sep, regex.Matches(text).Select(m => m.Groups.Count > 1 ? m.Groups[1].Value : m.Value)));
                        break;
                    }
                case "set":
                    _outputs[A(1)] = new StringBuilder(cmd.Length > 2 ? A(2) : string.Empty);
                    break;
                case "outputto": _current = A(1); break;
                case "insert":
                    if (_line < _lines.Count) _lines[_line] = Line.Insert(Math.Min(_pos, Line.Length), A(1));
                    break;
                case "use":
                    _lines = Split(A(1));
                    _line = 0;
                    _pos = 0;
                    break;
                case "useformat":
                    _lines = Split(FormatWithOutputs(cmd.Length > 1 ? cmd[1] : string.Empty));
                    _line = 0;
                    _pos = 0;
                    break;
                case "killtag":
                    {
                        var tag = A(1);
                        var with = A(2);
                        var pattern = tag == "*" ? "<[^>]*>" : $@"</?{Regex.Escape(tag)}\b[^>]*>";
                        if (_line < _lines.Count) _lines[_line] = Regex.Replace(Line, pattern, with, RegexOptions.IgnoreCase);
                        break;
                    }
                case "replace":
                    {
                        var find = A(1);
                        if (find.Length == 0) break;
                        var with = A(2);
                        for (var l = 0; l < _lines.Count; l++) _lines[l] = _lines[l].Replace(find, with, StringComparison.Ordinal);
                        break;
                    }
                case "regexpreplace":
                    {
                        var regex = Regexes.Get(A(1), RegexOptions.None);
                        if (regex is null) break;
                        var text = string.Join("\n", _lines);
                        _lines = Split(regex.Replace(text, A(2)));
                        _line = Math.Min(_line, Math.Max(0, _lines.Count - 1));
                        break;
                    }
                case "joinuntil":
                    {
                        var what = A(1);
                        while (_line + 1 < _lines.Count && !Line.Contains(what, StringComparison.Ordinal))
                        {
                            _lines[_line] += _lines[_line + 1];
                            _lines.RemoveAt(_line + 1);
                        }
                        break;
                    }
                case "joinlines":
                    {
                        var n = N(1);
                        var joins = n < 0 ? _lines.Count : n;
                        for (var k = 0; k < joins && _line + 1 < _lines.Count; k++)
                        {
                            _lines[_line] += _lines[_line + 1];
                            _lines.RemoveAt(_line + 1);
                        }
                        break;
                    }
                case "if":
                case "ifnot":
                case "ifoutput":
                case "ifnotoutput":
                case "ifgreater":
                case "ifless":
                case "ifvar":
                case "ifnotvar":
                    {
                        var truth = name.ToLowerInvariant() switch
                        {
                            "if" => Rest.StartsWith(A(1), StringComparison.Ordinal),
                            "ifnot" => !Rest.StartsWith(A(1), StringComparison.Ordinal),
                            "ifoutput" => Output(A(1)).Trim().Length > 0,
                            "ifnotoutput" => Output(A(1)).Trim().Length == 0,
                            "ifgreater" => NumberAt() is { } g && g > N(1),
                            "ifless" => NumberAt() is { } l && l < N(1),
                            "ifvar" => string.Equals(_variable(A(1)) ?? string.Empty, A(2), StringComparison.OrdinalIgnoreCase),
                            _ => !string.Equals(_variable(A(1)) ?? string.Empty, A(2), StringComparison.OrdinalIgnoreCase),
                        };
                        if (!truth) next = SkipToElseOrEnd(pc) + 1;
                        break;
                    }
                case "else":
                    // Reached by the true branch: jump past the Endif.
                    next = SkipToEnd(pc) + 1;
                    break;
                case "endif":
                    break;
                case "do":
                    doStack.Push(pc);
                    break;
                case "while":
                    {
                        if (doStack.Count == 0) break;
                        var start = doStack.Peek();
                        var max = N(2);
                        var iterations = _loopCounts.GetValueOrDefault(start) + 1;
                        _loopCounts[start] = iterations;
                        if (Rest.Contains(A(1), StringComparison.Ordinal) && (max <= 0 || iterations < max))
                        {
                            next = start + 1;
                        }
                        else
                        {
                            doStack.Pop();
                            _loopCounts.Remove(start);
                        }
                        break;
                    }
                case "debug":
                case "debugwriteinput":
                    break;

                // ---------------- JSON
                case "json":
                    if (A(1).Equals("on", StringComparison.OrdinalIgnoreCase))
                    {
                        _jsonRoot = JsonDocument.Parse(string.Join("\n", _lines)).RootElement.Clone();
                        _jsonObjects.Clear();
                        _jsonObjects.Push(_jsonRoot.Value);
                    }
                    else
                    {
                        _jsonRoot = null;
                    }
                    break;
                case "json_select":
                    UseValue(JsonPath(A(1)));
                    break;
                case "json_select_object":
                    {
                        var e = JsonPath(A(1));
                        _jsonObjects.Push(e ?? default);
                        UseText(A(1));
                        break;
                    }
                case "json_unselect_object":
                    if (_jsonObjects.Count > 1) _jsonObjects.Pop();
                    break;
                case "json_select_array":
                    {
                        var arr = JsonPath(A(1));
                        if (arr is not { ValueKind: JsonValueKind.Array } a)
                        {
                            UseText(string.Empty);
                            break;
                        }
                        var index = N(2);
                        if (index == -1) UseText(string.Join(A(3), a.EnumerateArray().Select(e => Text(e))));
                        else UseValue(index >= 0 && index < a.GetArrayLength() ? a[index] : null);
                        break;
                    }
                case "json_select_many":
                case "json_select_many_count":
                    {
                        var arr = JsonPath(A(1));
                        var items = arr is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray().ToList() : [];
                        var sub = A(2);
                        var values = items.Select(i => sub.Length > 0 ? Text(Path(i, sub)) : Text(i)).ToList();
                        if (name.Equals("json_select_many_count", StringComparison.OrdinalIgnoreCase))
                        {
                            var countEmpty = N(3) == 1;
                            UseText(values.Count(v => countEmpty || v.Length > 0).ToString(CultureInfo.InvariantCulture));
                            break;
                        }
                        var includeEmpty = N(6) == 1;
                        if (!includeEmpty) values = values.Where(v => v.Length > 0).ToList();
                        var max = N(5);
                        if (max > 0) values = values.Take(max).ToList();
                        var sep = A(3);
                        var lastSep = cmd.Length > 4 ? A(4) : sep;
                        var text = values.Count <= 1 ? string.Join(sep, values) : string.Join(sep, values.Take(values.Count - 1)) + lastSep + values[^1];
                        UseText(text);
                        break;
                    }
                case "json_foreach":
                case "json_foreach_reverse":
                    {
                        var arr = JsonPath(A(1));
                        var reverse = name.EndsWith("reverse", StringComparison.OrdinalIgnoreCase);
                        if (arr is not { ValueKind: JsonValueKind.Array } a || a.GetArrayLength() == 0)
                        {
                            UseText("0");
                            next = SkipForeach(pc) + 1;
                            break;
                        }
                        _jsonLoops.Push((a, reverse ? a.GetArrayLength() - 1 : 0, pc, reverse));
                        _jsonObjects.Push(a[reverse ? a.GetArrayLength() - 1 : 0]);
                        UseText(a.GetArrayLength().ToString(CultureInfo.InvariantCulture));
                        break;
                    }
                case "json_foreach_counter":
                    {
                        if (_jsonLoops.Count == 0) break;
                        var loop = _jsonLoops.Peek();
                        var counter = loop.Reverse ? loop.Array.GetArrayLength() - loop.Index : loop.Index + 1;
                        UseText(counter.ToString(new string('0', Math.Max(1, N(1, 1))), CultureInfo.InvariantCulture));
                        break;
                    }
                case "json_foreach_end":
                    {
                        if (_jsonLoops.Count == 0) break;
                        var loop = _jsonLoops.Pop();
                        _jsonObjects.Pop();
                        var nextIndex = loop.Reverse ? loop.Index - 1 : loop.Index + 1;
                        if (nextIndex >= 0 && nextIndex < loop.Array.GetArrayLength())
                        {
                            _jsonLoops.Push((loop.Array, nextIndex, loop.Start, loop.Reverse));
                            _jsonObjects.Push(loop.Array[nextIndex]);
                            next = loop.Start + 1;
                        }
                        break;
                    }
                default:
                    throw new ParserScriptException($"Unknown command \"{name}\".");
            }
            pc = next;
        }
    }

    private readonly Dictionary<int, int> _loopCounts = [];

    private double? NumberAt()
    {
        var rest = Rest;
        var m = Regex.Match(rest, @"-?\d+(\.\d+)?");
        return m.Success && double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    private string FormatWithOutputs(string format)
    {
        var fields = new TagFields();
        foreach (var (k, v) in _outputs)
        {
            if (k.Length > 0) fields.Set(k, v.ToString());
        }
        fields.Set("_CURRENT", Rest);
        return Script.Run(format, new ScriptContext { Overrides = fields });
    }

    private void UseText(string text)
    {
        _lines = Split(text);
        _line = 0;
        _pos = 0;
    }

    private void UseValue(JsonElement? e) => UseText(e is { } v ? Text(v) : string.Empty);

    private static string Text(JsonElement? e) => e switch
    {
        null => string.Empty,
        { ValueKind: JsonValueKind.String } s => s.GetString() ?? string.Empty,
        { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => string.Empty,
        { ValueKind: JsonValueKind.True } => "true",
        { ValueKind: JsonValueKind.False } => "false",
        { } v => v.GetRawText(),
    };

    private JsonElement? JsonPath(string path)
    {
        if (_jsonObjects.Count == 0) return null;
        return Path(_jsonObjects.Peek(), path);
    }

    private static JsonElement? Path(JsonElement start, string path)
    {
        JsonElement current = start;
        if (path.Length == 0) return current;
        foreach (var part in path.Split('.'))
        {
            if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(part, out var child)) current = child;
            else if (current.ValueKind == JsonValueKind.Array && int.TryParse(part, out var i) && i >= 0 && i < current.GetArrayLength()) current = current[i];
            else return null;
        }
        return current;
    }

    private int SkipToElseOrEnd(int from)
    {
        var depth = 0;
        for (var i = from + 1; i < _commands.Count; i++)
        {
            var c = _commands[i][0].ToLowerInvariant();
            if (c.StartsWith("if", StringComparison.Ordinal) && c is "if" or "ifnot" or "ifoutput" or "ifnotoutput" or "ifgreater" or "ifless" or "ifvar" or "ifnotvar") depth++;
            else if (c == "endif")
            {
                if (depth == 0) return i;
                depth--;
            }
            else if (c == "else" && depth == 0) return i;
        }
        return _commands.Count;
    }

    private int SkipToEnd(int from)
    {
        var depth = 0;
        for (var i = from + 1; i < _commands.Count; i++)
        {
            var c = _commands[i][0].ToLowerInvariant();
            if (c is "if" or "ifnot" or "ifoutput" or "ifnotoutput" or "ifgreater" or "ifless" or "ifvar" or "ifnotvar") depth++;
            else if (c == "endif")
            {
                if (depth == 0) return i;
                depth--;
            }
        }
        return _commands.Count;
    }

    private int SkipForeach(int from)
    {
        var depth = 0;
        for (var i = from + 1; i < _commands.Count; i++)
        {
            var c = _commands[i][0].ToLowerInvariant();
            if (c is "json_foreach" or "json_foreach_reverse") depth++;
            else if (c == "json_foreach_end")
            {
                if (depth == 0) return i;
                depth--;
            }
        }
        return _commands.Count;
    }
}
