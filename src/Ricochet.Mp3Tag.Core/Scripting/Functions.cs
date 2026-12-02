using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ricochet.Mp3Tag.Core.Scripting;

/// <summary>
/// Every <c>$function</c> of the scripting language.
/// </summary>
/// <remarks>
/// Arguments are evaluated lazily, so <c>$if</c> only evaluates the branch it
/// takes. A function's result counts as "having a value" for <c>[...]</c> if
/// any placeholder among the arguments it evaluated had one.
/// </remarks>
internal static class Functions
{
    /// <summary>Names shown in the format string helper menu, with a usage line.</summary>
    public static readonly (string Name, string Usage)[] Catalogue =
    [
        ("abbr", "$abbr(x)"), ("add", "$add(x,y)"), ("and", "$and(x,y)"), ("ansi", "$ansi(x)"),
        ("caps", "$caps(x,y)"), ("caps2", "$caps2(x,y)"), ("caps3", "$caps3(x,y)"), ("char", "$char(x)"),
        ("columnNames", "$columnNames(x,y)"), ("columnValues", "$columnValues(x,y)"), ("cutLeft", "$cutLeft(x,n)"),
        ("cutRight", "$cutRight(x,n)"), ("dedup", "$dedup(x,y,c)"), ("distance", "$distance(x,y)"), ("div", "$div(x,y)"),
        ("eql", "$eql(x,y)"), ("filename", "$filename(name,enc)"), ("fmtDate", "$fmtDate(fmt,x)"),
        ("fmtDuration", "$fmtDuration(x,y,h,ms)"), ("fmtNum", "$fmtNum(x)"), ("folderdepth", "$folderdepth(x)"),
        ("geql", "$geql(x,y)"), ("get", "$get(x)"), ("getenv", "$getenv(x)"), ("grtr", "$grtr(x,y)"), ("if", "$if(x,y,z)"),
        ("if2", "$if2(x,y)"), ("if3", "$if3(a,b,...,else)"), ("ifequal", "$ifequal(a,b,x,y)"), ("ifgreater", "$ifgreater(a,b,x,y)"),
        ("iflonger", "$iflonger(a,b,x,y)"), ("isdigit", "$isdigit(x)"), ("left", "$left(x,n)"), ("len", "$len(x)"),
        ("leql", "$leql(x,y)"), ("less", "$less(x,y)"), ("list", "$list(x,y,z,v)"), ("longest", "$longest(a,b,...)"),
        ("loop", "$loop(%field%,num)"), ("loopend", "$loopend()"), ("lower", "$lower(x)"), ("max", "$max(a,b,...)"),
        ("meta", "$meta(x,n)"), ("meta_sep", "$meta_sep(x,sep)"), ("mid", "$mid(x,i,n)"), ("min", "$min(a,b,...)"),
        ("mod", "$mod(x,y)"), ("mul", "$mul(x,y)"), ("neql", "$neql(x,y)"), ("not", "$not(x)"), ("num", "$num(x,y)"),
        ("odd", "$odd(x)"), ("or", "$or(x,y)"), ("ord", "$ord(x)"), ("pad", "$pad(x,n,c)"), ("put", "$put(x,y)"),
        ("puts", "$puts(x,y)"), ("rand", "$rand()"), ("regexp", "$regexp(x,e,r,c)"), ("repeat", "$repeat(x,n)"),
        ("replace", "$replace(x,y,z)"), ("reverse", "$reverse(x)"), ("right", "$right(x,n)"), ("shortest", "$shortest(a,b,...)"),
        ("sort", "$sort(x,y)"), ("strchr", "$strchr(x,y)"), ("strcmp", "$strcmp(x,y)"), ("stricmp", "$stricmp(x,y)"),
        ("strrchr", "$strrchr(x,y)"), ("strrstr", "$strrstr(x,y)"), ("strstr", "$strstr(x,y)"), ("sub", "$sub(x,y)"),
        ("trim", "$trim(x,c)"), ("trimLeft", "$trimLeft(x,c)"), ("trimRight", "$trimRight(x,c)"), ("upper", "$upper(x)"),
        ("uuid", "$uuid()"), ("validate", "$validate(x,y)"),
    ];

    private static readonly Random Random = new();

    private sealed class Args(FuncNode node, ScriptContext context)
    {
        public bool Hit;

        public int Count => node.Args.Count;

        public Value Get(int i)
        {
            if (i >= node.Args.Count) return new Value(string.Empty);
            var v = Evaluator.Sequence(node.Args[i], context);
            Hit |= v.Hit;
            return v;
        }

        public string S(int i) => Get(i).Text;

        public string S(int i, string fallback) => i < Count ? S(i) : fallback;

        public long L(int i) => ParseLong(S(i));

        public double D(int i) => ParseDouble(S(i));

        public bool B(int i) => Get(i).IsTrue;

        public IEnumerable<string> All()
        {
            for (var i = 0; i < Count; i++) yield return S(i);
        }

        /// <summary>The raw field name of an argument like %artist% or artist.</summary>
        public string FieldName(int i)
        {
            if (i >= node.Args.Count) return string.Empty;
            var arg = node.Args[i];
            if (arg is [FieldNode f]) return f.Name;
            return Evaluator.Sequence(arg, context).Text.Trim('%');
        }
    }

    public static long ParseLong(string s)
    {
        s = s.Trim();
        var end = 0;
        if (end < s.Length && (s[end] == '-' || s[end] == '+')) end++;
        while (end < s.Length && char.IsAsciiDigit(s[end])) end++;
        return long.TryParse(s.AsSpan(0, end), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : 0;
    }

    public static double ParseDouble(string s) =>
        double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d
        : double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out d) ? d : ParseLong(s);

    private static bool IsNumber(string s) => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    private static string N(long n) => n.ToString(CultureInfo.InvariantCulture);

    public static Value Call(FuncNode fn, ScriptContext ctx)
    {
        var a = new Args(fn, ctx);
        var result = Dispatch(fn.Name.ToLowerInvariant(), a, ctx);
        return result with { Hit = result.Hit || a.Hit };
    }

    private static Value T(string s) => new(s);

    private static Value Dispatch(string name, Args a, ScriptContext ctx)
    {
        switch (name)
        {
            // ---- String functions
            case "ansi":
                {
                    var enc = Encoding.GetEncoding(1252, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback);
                    return T(enc.GetString(enc.GetBytes(a.S(0))));
                }
            case "caps": return T(Case.Mixed(a.S(0), a.S(1, string.Empty), lowerRest: true));
            case "caps2": return T(Case.Mixed(a.S(0), a.S(1, string.Empty), lowerRest: false));
            case "caps3": return T(Case.Sentence(a.S(0)));
            case "abbr":
                return T(string.Concat(a.S(0).Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Select(w => char.IsLetterOrDigit(w[0]) ? char.ToUpperInvariant(w[0]).ToString() : string.Empty)));
            case "char":
                {
                    var code = a.L(0);
                    return T(code is > 0 and <= 0x10FFFF ? char.ConvertFromUtf32((int)code) : string.Empty);
                }
            case "cutleft":
                {
                    var s = a.S(0);
                    var n = (int)Math.Clamp(a.L(1), 0, s.Length);
                    return T(s[n..]);
                }
            case "cutright":
                {
                    var s = a.S(0);
                    var n = (int)Math.Clamp(a.L(1), 0, s.Length);
                    return T(s[..^n]);
                }
            case "dedup":
                {
                    var sep = a.S(1, ", ");
                    if (sep.Length == 0) sep = ", ";
                    var comparer = a.Count > 2 && a.L(2) == 1 ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
                    var parts = a.S(0).Split(sep);
                    return T(string.Join(sep, parts.Distinct(comparer)));
                }
            case "distance": return T(N(Levenshtein(a.S(0), a.S(1))));
            case "fmtdate":
                {
                    var format = a.S(0).Replace("EEEE", "dddd").Replace("EE", "ddd");
                    var raw = a.S(1);
                    if (!TryDate(raw, out var date)) return T(string.Empty);
                    try
                    {
                        return T(date.ToString(format, CultureInfo.CurrentCulture));
                    }
                    catch (FormatException)
                    {
                        return T(string.Empty);
                    }
                }
            case "fmtduration":
                {
                    var value = a.D(0);
                    var unit = a.S(1, "s").ToLowerInvariant();
                    var seconds = unit switch { "m" => value * 60, "ms" => value / 1000, _ => value };
                    var showHours = a.Count > 2 && a.L(2) == 1;
                    var showMs = a.Count > 3 && a.L(3) == 1;
                    var t = TimeSpan.FromSeconds(seconds);
                    var text = showHours || t.TotalHours >= 1
                        ? $"{(long)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
                        : $"{(long)t.TotalMinutes}:{t.Seconds:00}";
                    if (showMs) text += "." + t.Milliseconds.ToString("000", CultureInfo.InvariantCulture);
                    return T(text);
                }
            case "fmtnum": return T(a.L(0).ToString("N0", CultureInfo.CurrentCulture));
            case "folderdepth": return T(N(a.S(0).Trim('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries).Length));
            case "left":
                {
                    var s = a.S(0);
                    return T(s[..(int)Math.Clamp(a.L(1), 0, s.Length)]);
                }
            case "right":
                {
                    var s = a.S(0);
                    var n = (int)Math.Clamp(a.L(1), 0, s.Length);
                    return T(s[^n..]);
                }
            case "mid":
                {
                    var s = a.S(0);
                    var start = (int)Math.Max(1, a.L(1)) - 1;
                    if (start >= s.Length) return T(string.Empty);
                    var n = a.Count > 2 ? (int)Math.Clamp(a.L(2), 0, s.Length - start) : 1;
                    return T(s.Substring(start, n));
                }
            case "len": return T(N(new StringInfo(a.S(0)).LengthInTextElements));
            case "lower": return T(a.S(0).ToLower(CultureInfo.CurrentCulture));
            case "upper": return T(a.S(0).ToUpper(CultureInfo.CurrentCulture));
            case "reverse":
                {
                    var arr = a.S(0).ToCharArray();
                    Array.Reverse(arr);
                    return T(new string(arr));
                }
            case "repeat":
                {
                    var s = a.S(0);
                    var n = (int)Math.Clamp(a.L(1), 0, 10000);
                    return T(string.Concat(Enumerable.Repeat(s, n)));
                }
            case "num":
                {
                    var digits = (int)Math.Clamp(a.L(1), 0, 64);
                    var n = a.L(0);
                    return T(n < 0 ? "-" + (-n).ToString(new string('0', Math.Max(1, digits)), CultureInfo.InvariantCulture) : n.ToString(new string('0', Math.Max(1, digits)), CultureInfo.InvariantCulture));
                }
            case "pad":
                {
                    var s = a.S(0);
                    var n = (int)Math.Clamp(a.L(1), 0, 1000);
                    var c = a.S(2, " ");
                    return T(s.PadRight(n, c.Length > 0 ? c[0] : ' '));
                }
            case "ord":
                {
                    var s = a.S(0);
                    return T(s.Length == 0 ? "0" : N(char.ConvertToUtf32(s, 0)));
                }
            case "regexp":
                {
                    var input = a.S(0);
                    var pattern = a.S(1);
                    var replacement = a.S(2);
                    var options = RegexOptions.CultureInvariant;
                    if (a.Count <= 3 || a.L(3) != 0) options |= RegexOptions.IgnoreCase;
                    return T(Regexes.Replace(input, pattern, replacement, options));
                }
            case "replace":
                {
                    var s = a.S(0);
                    for (var i = 1; i + 1 < a.Count; i += 2)
                    {
                        var from = a.S(i);
                        if (from.Length == 0) continue;
                        s = s.Replace(from, a.S(i + 1), StringComparison.Ordinal);
                    }
                    return T(s);
                }
            case "sort":
                {
                    var sep = a.S(1, ", ");
                    if (sep.Length == 0) sep = ", ";
                    var parts = a.S(0).Split(sep).OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase);
                    return T(string.Join(sep, parts));
                }
            case "strcmp": return Value.Bool(string.Equals(a.S(0), a.S(1), StringComparison.Ordinal));
            case "stricmp": return Value.Bool(string.Equals(a.S(0), a.S(1), StringComparison.OrdinalIgnoreCase));
            case "strchr":
                {
                    var c = a.S(1);
                    return T(c.Length == 0 ? "0" : N(a.S(0).IndexOf(c[0], StringComparison.Ordinal) + 1));
                }
            case "strrchr":
                {
                    var c = a.S(1);
                    return T(c.Length == 0 ? "0" : N(a.S(0).LastIndexOf(c[0]) + 1));
                }
            case "strstr":
                {
                    var needle = a.S(1);
                    return T(needle.Length == 0 ? "0" : N(a.S(0).IndexOf(needle, StringComparison.Ordinal) + 1));
                }
            case "strrstr":
                {
                    var needle = a.S(1);
                    return T(needle.Length == 0 ? "0" : N(a.S(0).LastIndexOf(needle, StringComparison.Ordinal) + 1));
                }
            case "trim":
                {
                    var s = a.S(0);
                    return T(a.Count > 1 && a.S(1) is { Length: > 0 } c ? s.Trim(c[0]) : s.Trim());
                }
            case "trimleft":
                {
                    var s = a.S(0);
                    return T(a.Count > 1 && a.S(1) is { Length: > 0 } c ? s.TrimStart(c[0]) : s.TrimStart());
                }
            case "trimright":
                {
                    var s = a.S(0);
                    return T(a.Count > 1 && a.S(1) is { Length: > 0 } c ? s.TrimEnd(c[0]) : s.TrimEnd());
                }
            case "validate":
                {
                    var s = a.S(0);
                    var with = a.S(1, string.Empty);
                    var sb = new StringBuilder(s.Length);
                    foreach (var ch in s)
                    {
                        if (ch is '/' or '?' or '*' or '"' or '<' or '>' or '\\' or '|' or ':') sb.Append(with);
                        else sb.Append(ch);
                    }
                    return T(sb.ToString());
                }
            case "longest":
                return T(a.All().OrderByDescending(s => s.Length).FirstOrDefault() ?? string.Empty);
            case "shortest":
                return T(a.All().OrderBy(s => s.Length).FirstOrDefault() ?? string.Empty);

            // ---- Boolean
            case "and":
                {
                    for (var i = 0; i < a.Count; i++)
                    {
                        if (!a.B(i)) return Value.Bool(false);
                    }
                    return Value.Bool(a.Count > 0);
                }
            case "or":
                {
                    for (var i = 0; i < a.Count; i++)
                    {
                        if (a.B(i)) return Value.Bool(true);
                    }
                    return Value.Bool(false);
                }
            case "not": return Value.Bool(!a.B(0));
            case "eql": return Value.Bool(string.Equals(a.S(0), a.S(1), StringComparison.OrdinalIgnoreCase));
            case "neql": return Value.Bool(!string.Equals(a.S(0), a.S(1), StringComparison.OrdinalIgnoreCase));
            case "less": return Value.Bool(Compare(a.S(0), a.S(1)) < 0);
            case "leql": return Value.Bool(Compare(a.S(0), a.S(1)) <= 0);
            case "grtr": return Value.Bool(Compare(a.S(0), a.S(1)) > 0);
            case "geql": return Value.Bool(Compare(a.S(0), a.S(1)) >= 0);
            case "if":
                return a.B(0) ? a.Get(1) with { Truth = null } : (a.Count > 2 ? a.Get(2) with { Truth = null } : T(string.Empty));
            case "if2":
                {
                    var first = a.Get(0);
                    return first.IsTrue ? first with { Truth = null } : a.Get(1) with { Truth = null };
                }
            case "if3":
                {
                    for (var i = 0; i < a.Count - 1; i++)
                    {
                        var v = a.Get(i);
                        if (v.IsTrue) return v with { Truth = null };
                    }
                    return a.Count > 0 ? a.Get(a.Count - 1) with { Truth = null } : T(string.Empty);
                }
            case "ifequal": return a.D(0) == a.D(1) ? a.Get(2) : a.Get(3);
            case "ifgreater": return a.D(0) > a.D(1) ? a.Get(2) : a.Get(3);
            case "iflonger":
                {
                    var s = a.S(0);
                    var other = a.S(1);
                    var limit = IsNumber(other) ? ParseLong(other) : other.Length;
                    return s.Length > limit ? a.Get(2) : a.Get(3);
                }
            case "isdigit":
                {
                    var s = a.S(0);
                    return Value.Bool(s.Length > 0 && s.All(char.IsDigit));
                }
            case "odd": return Value.Bool(Math.Abs(a.L(0)) % 2 == 1);

            // ---- Arithmetic (integers)
            case "add": return T(N(Fold(a, (x, y) => x + y)));
            case "sub": return T(N(Fold(a, (x, y) => x - y)));
            case "mul": return T(N(Fold(a, (x, y) => x * y)));
            case "div": return T(N(Fold(a, (x, y) => y == 0 ? 0 : x / y)));
            case "mod": return T(N(Fold(a, (x, y) => y == 0 ? 0 : x % y)));
            case "max": return T(N(a.All().Select(ParseLong).DefaultIfEmpty(0).Max()));
            case "min": return T(N(a.All().Select(ParseLong).DefaultIfEmpty(0).Min()));
            case "rand": return T(N(Random.Next()));
            case "uuid": return T(Guid.NewGuid().ToString());

            // ---- Variables
            case "getenv":
                {
                    var key = a.S(0);
                    if (key.Equals("MP3TAGAPP", StringComparison.OrdinalIgnoreCase) || key.Equals("RICOCHETAPP", StringComparison.OrdinalIgnoreCase))
                    {
                        return T(AppContext.BaseDirectory);
                    }
                    if (key.Equals("MP3TAGAPPDATA", StringComparison.OrdinalIgnoreCase) || key.Equals("RICOCHETAPPDATA", StringComparison.OrdinalIgnoreCase))
                    {
                        return T(Environment.GetEnvironmentVariable("RICOCHET_MP3TAG_DATA_RESOLVED") ?? string.Empty);
                    }
                    return T(Environment.GetEnvironmentVariable(key) ?? string.Empty);
                }
            case "get": return T(ctx.Variables.TryGetValue(a.S(0), out var got) ? got : string.Empty);
            case "put":
                {
                    var value = a.S(1);
                    ctx.Variables[a.S(0)] = value;
                    return T(value);
                }
            case "puts":
                ctx.Variables[a.S(0)] = a.S(1);
                return T(string.Empty);

            // ---- Metadata
            case "meta":
                {
                    var values = ctx.Values(a.FieldName(0));
                    a.Hit |= values.Count > 0;
                    if (a.Count > 1)
                    {
                        var n = (int)a.L(1);
                        return T(n >= 0 && n < values.Count ? values[n] : string.Empty);
                    }
                    return T(string.Join(", ", values));
                }
            case "meta_sep":
                {
                    var values = ctx.Values(a.FieldName(0));
                    a.Hit |= values.Count > 0;
                    return T(string.Join(a.S(1), values));
                }
            case "list":
                {
                    var prefix = a.S(0);
                    var between = a.S(1, "=");
                    var suffix = a.S(2, "\r\n");
                    var multi = a.S(3, ",");
                    var file = ctx.File;
                    if (file is null) return T(string.Empty);
                    var sb = new StringBuilder();
                    foreach (var field in file.Fields.Names)
                    {
                        sb.Append(prefix).Append(field).Append(between).Append(string.Join(multi, file.Fields.Get(field))).Append(suffix);
                    }
                    return T(sb.ToString());
                }
            case "columnnames":
                {
                    var prefix = a.S(0);
                    var suffix = a.S(1);
                    return T(string.Concat(ctx.Columns.Select(c => prefix + c.Name + suffix)));
                }
            case "columnvalues":
                {
                    var prefix = a.S(0);
                    var suffix = a.S(1);
                    return T(string.Concat(ctx.Columns.Select(c => prefix + Script.Run(c.Value, ctx) + suffix)));
                }

            // ---- Export
            case "filename":
                ctx.RequestedFileName = (a.S(0), a.S(1, "utf-8"));
                return T(string.Empty);
            case "loop":
            case "loopend":
                // Structure, handled by the export engine; nothing inline.
                return T(string.Empty);
        }

        return T($"[unknown function {name}]");
    }

    private static long Fold(Args a, Func<long, long, long> op)
    {
        if (a.Count == 0) return 0;
        var acc = a.L(0);
        for (var i = 1; i < a.Count; i++) acc = op(acc, a.L(i));
        return acc;
    }

    private static int Compare(string x, string y)
    {
        if (IsNumber(x) && IsNumber(y)) return ParseDouble(x).CompareTo(ParseDouble(y));
        return string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase);
    }

    private static bool TryDate(string raw, out DateTime date)
    {
        raw = raw.Trim();
        if (long.TryParse(raw, out var unix) && raw.Length >= 9 && raw.Length <= 11)
        {
            date = DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime;
            return true;
        }
        if (raw.Length == 4 && int.TryParse(raw, out var year) && year > 0)
        {
            date = new DateTime(year, 1, 1);
            return true;
        }
        return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out date)
            || DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out date);
    }

    public static int Levenshtein(string s, string t)
    {
        var d = new int[s.Length + 1, t.Length + 1];
        for (var i = 0; i <= s.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= t.Length; j++) d[0, j] = j;
        for (var i = 1; i <= s.Length; i++)
        {
            for (var j = 1; j <= t.Length; j++)
            {
                var cost = s[i - 1] == t[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
            }
        }
        return d[s.Length, t.Length];
    }
}

/// <summary>Case conversions shared by $caps and the Case Conversion action.</summary>
public static class Case
{
    /// <summary>The characters after which a new word starts, besides
    /// white space.</summary>
    public const string DefaultSeparators = "([{\"/-_.";

    public static string Mixed(string s, string extraSeparators, bool lowerRest)
    {
        var separators = DefaultSeparators + extraSeparators;
        var sb = new StringBuilder(s.Length);
        var start = true;
        foreach (var ch in s)
        {
            if (start && char.IsLetter(ch))
            {
                sb.Append(char.ToUpper(ch, CultureInfo.CurrentCulture));
                start = false;
            }
            else
            {
                sb.Append(lowerRest ? char.ToLower(ch, CultureInfo.CurrentCulture) : ch);
                if (char.IsLetterOrDigit(ch) || ch == '\'') start = false;
            }
            if (char.IsWhiteSpace(ch) || separators.Contains(ch)) start = true;
        }
        return sb.ToString();
    }

    public static string Sentence(string s)
    {
        var lower = s.ToLower(CultureInfo.CurrentCulture);
        for (var i = 0; i < lower.Length; i++)
        {
            if (char.IsLetter(lower[i])) return lower[..i] + char.ToUpper(lower[i], CultureInfo.CurrentCulture) + lower[(i + 1)..];
        }
        return lower;
    }
}

/// <summary>Regex helpers with a small cache and a timeout, so a
/// catastrophic pattern typed by hand cannot hang the window.</summary>
public static class Regexes
{
    private static readonly Dictionary<(string, RegexOptions), Regex?> Cache = [];

    public static Regex? Get(string pattern, RegexOptions options)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue((pattern, options), out var r)) return r;
            try
            {
                r = new Regex(pattern, options, TimeSpan.FromSeconds(2));
            }
            catch (ArgumentException)
            {
                r = null;
            }
            if (Cache.Count > 512) Cache.Clear();
            Cache[(pattern, options)] = r;
            return r;
        }
    }

    /// <summary>Replaces using $1-style references, plus \u \l \U \L \E
    /// case operators the way the classic editor's Boost engine does.</summary>
    public static string Replace(string input, string pattern, string replacement, RegexOptions options)
    {
        var regex = Get(pattern, options);
        if (regex is null) return input;
        try
        {
            if (!replacement.Contains('\\')) return regex.Replace(input, ConvertBackrefs(replacement));
            return regex.Replace(input, m => ApplyCaseOps(m, replacement));
        }
        catch (RegexMatchTimeoutException)
        {
            return input;
        }
    }

    /// <summary>Boost also accepts \1 for group 1; .NET wants $1.</summary>
    private static string ConvertBackrefs(string replacement) =>
        Regex.Replace(replacement, @"\\(\d)", "$${$1}");

    private static string ApplyCaseOps(Match m, string replacement)
    {
        var sb = new StringBuilder();
        var mode = ' ';
        var once = ' ';
        void Emit(string s)
        {
            foreach (var ch in s)
            {
                var c = ch;
                if (once == 'u') c = char.ToUpperInvariant(c);
                else if (once == 'l') c = char.ToLowerInvariant(c);
                else if (mode == 'U') c = char.ToUpperInvariant(c);
                else if (mode == 'L') c = char.ToLowerInvariant(c);
                once = ' ';
                sb.Append(c);
            }
        }
        for (var i = 0; i < replacement.Length; i++)
        {
            var c = replacement[i];
            if (c == '\\' && i + 1 < replacement.Length)
            {
                var n = replacement[i + 1];
                i++;
                switch (n)
                {
                    case 'u': once = 'u'; continue;
                    case 'l': once = 'l'; continue;
                    case 'U': mode = 'U'; continue;
                    case 'L': mode = 'L'; continue;
                    case 'E': mode = ' '; continue;
                    case 'n': Emit("\n"); continue;
                    case 't': Emit("\t"); continue;
                    default:
                        if (char.IsDigit(n)) Emit(m.Groups[n - '0'].Value);
                        else Emit(n.ToString());
                        continue;
                }
            }
            if (c == '$' && i + 1 < replacement.Length)
            {
                var j = i + 1;
                if (replacement[j] == '{')
                {
                    var close = replacement.IndexOf('}', j);
                    if (close > j && int.TryParse(replacement.AsSpan(j + 1, close - j - 1), out var g))
                    {
                        Emit(m.Groups[g].Value);
                        i = close;
                        continue;
                    }
                }
                var k = j;
                while (k < replacement.Length && char.IsDigit(replacement[k])) k++;
                if (k > j)
                {
                    Emit(m.Groups[int.Parse(replacement.AsSpan(j, k - j), CultureInfo.InvariantCulture)].Value);
                    i = k - 1;
                    continue;
                }
                if (replacement[j] == '&' || replacement[j] == '0')
                {
                    Emit(m.Value);
                    i = j;
                    continue;
                }
            }
            Emit(c.ToString());
        }
        return sb.ToString();
    }
}
