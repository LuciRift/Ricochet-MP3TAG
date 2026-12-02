using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Scripting;

namespace Ricochet.Mp3Tag.Core.Filtering;

/// <summary>
/// The file list filter.
/// </summary>
/// <remarks>
/// <para>Plain words match files where every word appears somewhere in a
/// field or the file name. Otherwise the expression language applies:</para>
/// <code>
/// field HAS words      field IS text       field MATCHES regexp
/// field GREATER n      field LESS n        field EQUAL n
/// field PRESENT        field ABSENT        field MISSING
/// expr AND expr        expr OR expr        NOT expr      ( ... )
/// </code>
/// <para><c>*</c> as the field means any field. A field written as
/// <c>"%_bitrate%"</c> (with % or $) is evaluated as a format string.
/// Keywords are upper case; matching ignores case.</para>
/// </remarks>
public sealed class FilterExpression
{
    private static readonly HashSet<string> Operators = ["HAS", "IS", "MATCHES", "GREATER", "LESS", "EQUAL", "PRESENT", "ABSENT", "MISSING"];
    private static readonly HashSet<string> Keywords = ["AND", "OR", "NOT", .. Operators];

    private readonly Func<AudioFile, bool> _test;

    private FilterExpression(string source, Func<AudioFile, bool> test, string? error)
    {
        Source = source;
        _test = test;
        Error = error;
    }

    public string Source { get; }

    /// <summary>Set when the expression could not be parsed; the filter then
    /// falls back to plain word matching.</summary>
    public string? Error { get; }

    public bool Matches(AudioFile file)
    {
        try
        {
            return _test(file);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    public static FilterExpression Parse(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return new FilterExpression(text, _ => true, null);
        var tokens = Tokenize(text);
        var looksLikeExpression = tokens.Any(t => !t.Quoted && Keywords.Contains(t.Text)) || tokens.Any(t => !t.Quoted && t.Text is "(" or ")");
        if (!looksLikeExpression) return new FilterExpression(text, Words(tokens.Select(t => t.Text).ToList()), null);
        try
        {
            var parser = new Parser(tokens);
            var test = parser.ParseOr();
            if (parser.Position < tokens.Count) throw new FormatException($"Unexpected '{tokens[parser.Position].Text}'");
            return new FilterExpression(text, test, null);
        }
        catch (FormatException error)
        {
            return new FilterExpression(text, Words(tokens.Select(t => t.Text).ToList()), error.Message);
        }
    }

    private static Func<AudioFile, bool> Words(List<string> words) => file =>
        words.All(word =>
            file.FileName.Contains(word, StringComparison.CurrentCultureIgnoreCase) ||
            file.Fields.Flatten().Any(f => f.Value.Contains(word, StringComparison.CurrentCultureIgnoreCase)));

    private sealed record Token(string Text, bool Quoted);

    private static List<Token> Tokenize(string s)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < s.Length)
        {
            if (char.IsWhiteSpace(s[i]))
            {
                i++;
                continue;
            }
            if (s[i] is '(' or ')')
            {
                tokens.Add(new Token(s[i].ToString(), false));
                i++;
                continue;
            }
            if (s[i] == '"')
            {
                var sb = new StringBuilder();
                i++;
                while (i < s.Length && s[i] != '"')
                {
                    if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] == '"')
                    {
                        sb.Append('"');
                        i += 2;
                        continue;
                    }
                    sb.Append(s[i]);
                    i++;
                }
                i++;
                tokens.Add(new Token(sb.ToString(), true));
                continue;
            }
            var start = i;
            while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not '(' and not ')') i++;
            tokens.Add(new Token(s[start..i], false));
        }
        return tokens;
    }

    private sealed class Parser(List<Token> tokens)
    {
        public int Position;

        private Token? Peek => Position < tokens.Count ? tokens[Position] : null;

        private bool IsKeyword(string word) => Peek is { Quoted: false } t && t.Text == word;

        public Func<AudioFile, bool> ParseOr()
        {
            var left = ParseAnd();
            while (IsKeyword("OR"))
            {
                Position++;
                var right = ParseAnd();
                var l = left;
                left = f => l(f) || right(f);
            }
            return left;
        }

        private Func<AudioFile, bool> ParseAnd()
        {
            var left = ParseNot();
            while (Peek is not null && !IsKeyword("OR") && !(Peek is { Quoted: false, Text: ")" }))
            {
                if (IsKeyword("AND")) Position++;
                var right = ParseNot();
                var l = left;
                left = f => l(f) && right(f);
            }
            return left;
        }

        private Func<AudioFile, bool> ParseNot()
        {
            if (IsKeyword("NOT"))
            {
                Position++;
                var inner = ParseNot();
                return f => !inner(f);
            }
            return ParsePrimary();
        }

        private Func<AudioFile, bool> ParsePrimary()
        {
            if (Peek is { Quoted: false, Text: "(" })
            {
                Position++;
                var inner = ParseOr();
                if (Peek is { Quoted: false, Text: ")" }) Position++;
                else throw new FormatException("Missing )");
                return inner;
            }
            var field = Peek ?? throw new FormatException("Expression ends too early");
            Position++;
            var op = Peek is { Quoted: false } o && Operators.Contains(o.Text) ? o.Text : null;
            if (op is null)
            {
                // A bare word: any field contains it.
                var word = field.Text;
                return Words([word]);
            }
            Position++;
            if (op is "PRESENT" or "ABSENT" or "MISSING")
            {
                var getter = Getter(field.Text);
                return op == "PRESENT" ? f => getter(f).Any(v => v.Length > 0) : f => !getter(f).Any(v => v.Length > 0);
            }
            var operand = Peek ?? throw new FormatException($"{op} needs a value");
            Position++;
            var get = Getter(field.Text);
            var value = operand.Text;
            switch (op)
            {
                case "HAS":
                    var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    return f => get(f).Any(v => words.All(w => v.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
                case "IS":
                    return f => get(f).Any(v => string.Equals(v, value, StringComparison.CurrentCultureIgnoreCase));
                case "MATCHES":
                    var regex = Regexes.Get(value, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                        ?? throw new FormatException("Invalid regular expression");
                    return f => get(f).Any(v => regex.IsMatch(v));
                case "GREATER":
                case "LESS":
                case "EQUAL":
                    var number = Functions.ParseDouble(value);
                    return f => get(f).Any(v =>
                    {
                        if (!double.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) d = Functions.ParseLong(v);
                        return op == "GREATER" ? d > number : op == "LESS" ? d < number : Math.Abs(d - number) < 1e-9;
                    });
            }
            throw new FormatException("Unknown operator " + op);
        }

        private static Func<AudioFile, IEnumerable<string>> Getter(string field)
        {
            if (field == "*")
            {
                return f => f.Fields.Flatten().Select(x => x.Value).Append(f.FileName);
            }
            if (field.Contains('%') || field.Contains('$'))
            {
                var script = Script.Parse(field);
                return f => [script.Evaluate(new ScriptContext(f))];
            }
            if (field.StartsWith('_'))
            {
                return f => [new ScriptContext(f).Resolve(field)];
            }
            return f => f.Fields.Get(field);
        }
    }
}
