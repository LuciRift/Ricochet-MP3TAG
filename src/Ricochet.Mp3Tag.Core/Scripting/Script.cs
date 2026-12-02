using System.Collections.Concurrent;
using System.Text;

namespace Ricochet.Mp3Tag.Core.Scripting;

/// <summary>
/// A parsed format string, ready to be evaluated against any number of files.
/// </summary>
/// <remarks>
/// <para>The language, in full:</para>
/// <list type="bullet">
/// <item><c>%name%</c> is a tag field or a <c>%_technical%</c> placeholder.</item>
/// <item><c>$name(a,b,...)</c> calls a function; each argument is itself a
/// format string, so calls nest.</item>
/// <item><c>[ ... ]</c> is shown only if at least one placeholder inside it
/// had a value.</item>
/// <item><c>'...'</c> is raw text, where nothing is special; <c>''</c> is
/// one apostrophe.</item>
/// <item>Everything else is literal text, including <c>\</c>, which the
/// renamer turns into folders.</item>
/// </list>
/// <para>Parsing never fails: a stray <c>%</c>, <c>$</c> or bracket is taken
/// as literal text, the way a person typing a pattern would expect.</para>
/// </remarks>
public sealed class Script
{
    private static readonly ConcurrentDictionary<string, Script> Cache = new();

    private readonly Node[] _nodes;

    private Script(string source, Node[] nodes)
    {
        Source = source;
        _nodes = nodes;
    }

    public string Source { get; }

    internal IReadOnlyList<Node> Nodes => _nodes;

    /// <summary>Parses a format string, reusing an earlier parse of the same text.</summary>
    public static Script Parse(string source)
    {
        if (Cache.TryGetValue(source, out var cached)) return cached;
        var parser = new Parser(source);
        var script = new Script(source, parser.ParseSequence(Stop.None));
        if (Cache.Count > 4096) Cache.Clear();
        Cache[source] = script;
        return script;
    }

    /// <summary>Evaluates against a context and returns the text.</summary>
    public string Evaluate(ScriptContext context) => Evaluator.Sequence(_nodes, context).Text;

    /// <summary>Shorthand: parse and evaluate.</summary>
    public static string Run(string source, ScriptContext context) => Parse(source).Evaluate(context);

    /// <summary>Every field name a format string refers to (not the
    /// technical ones), for the format string helpers and previews.</summary>
    public IEnumerable<string> FieldNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(IEnumerable<Node> nodes)
        {
            foreach (var node in nodes)
            {
                switch (node)
                {
                    case FieldNode f when !f.Name.StartsWith('_'):
                        names.Add(f.Name);
                        break;
                    case CondNode c:
                        Walk(c.Children);
                        break;
                    case FuncNode fn:
                        foreach (var a in fn.Args) Walk(a);
                        break;
                }
            }
        }
        Walk(_nodes);
        return names;
    }

    private enum Stop
    {
        None,
        Bracket,
        Argument,
    }

    private sealed class Parser(string s)
    {
        private int _i;

        public Node[] ParseSequence(Stop stop)
        {
            var nodes = new List<Node>();
            var text = new StringBuilder();

            void Flush()
            {
                if (text.Length == 0) return;
                nodes.Add(new TextNode(text.ToString()));
                text.Clear();
            }

            // Inside a function argument, plain parentheses nest (a regular
            // expression's groups), and \, is a literal comma.
            var depth = 0;
            while (_i < s.Length)
            {
                var c = s[_i];
                if (stop == Stop.Bracket && c == ']') break;
                if (stop == Stop.Argument)
                {
                    if (c == '\\' && _i + 1 < s.Length && s[_i + 1] == ',')
                    {
                        text.Append(',');
                        _i += 2;
                        continue;
                    }
                    if (c == '(')
                    {
                        depth++;
                        text.Append(c);
                        _i++;
                        continue;
                    }
                    if (c == ')' && depth > 0)
                    {
                        depth--;
                        text.Append(c);
                        _i++;
                        continue;
                    }
                    if (c == ',' || c == ')') break;
                }

                if (c == '\'')
                {
                    // Raw text up to the next lone apostrophe; '' is one apostrophe.
                    if (_i + 1 < s.Length && s[_i + 1] == '\'')
                    {
                        text.Append('\'');
                        _i += 2;
                        continue;
                    }
                    var end = s.IndexOf('\'', _i + 1);
                    if (end < 0)
                    {
                        text.Append(s, _i + 1, s.Length - _i - 1);
                        _i = s.Length;
                        continue;
                    }
                    text.Append(s, _i + 1, end - _i - 1);
                    _i = end + 1;
                    continue;
                }

                if (c == '%')
                {
                    var end = s.IndexOf('%', _i + 1);
                    if (end > _i + 1 && IsFieldName(s.AsSpan(_i + 1, end - _i - 1)))
                    {
                        Flush();
                        nodes.Add(new FieldNode(s.Substring(_i + 1, end - _i - 1)));
                        _i = end + 1;
                        continue;
                    }
                    text.Append(c);
                    _i++;
                    continue;
                }

                if (c == '$')
                {
                    var j = _i + 1;
                    while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '_')) j++;
                    if (j > _i + 1 && j < s.Length && s[j] == '(')
                    {
                        Flush();
                        var name = s.Substring(_i + 1, j - _i - 1);
                        _i = j + 1;
                        var args = new List<Node[]>();
                        // $f() has no arguments at all.
                        if (_i < s.Length && s[_i] == ')')
                        {
                            _i++;
                            nodes.Add(new FuncNode(name, args));
                            continue;
                        }
                        while (true)
                        {
                            args.Add(ParseSequence(Stop.Argument));
                            if (_i >= s.Length) break;
                            if (s[_i] == ',')
                            {
                                _i++;
                                continue;
                            }
                            _i++; // ')'
                            break;
                        }
                        nodes.Add(new FuncNode(name, args));
                        continue;
                    }
                    text.Append(c);
                    _i++;
                    continue;
                }

                if (c == '[')
                {
                    Flush();
                    _i++;
                    var children = ParseSequence(Stop.Bracket);
                    if (_i < s.Length && s[_i] == ']') _i++;
                    nodes.Add(new CondNode(children));
                    continue;
                }

                text.Append(c);
                _i++;
            }
            Flush();
            return [.. nodes];
        }

        private static bool IsFieldName(ReadOnlySpan<char> name)
        {
            foreach (var ch in name)
            {
                if (ch is '%' or '\n' or '\r' or '$' or '(' or ')' or ',' or '[' or ']') return false;
            }
            return name.Trim().Length > 0;
        }
    }
}

internal abstract record Node;

internal sealed record TextNode(string Text) : Node;

internal sealed record FieldNode(string Name) : Node;

internal sealed record CondNode(Node[] Children) : Node;

internal sealed record FuncNode(string Name, List<Node[]> Args) : Node;

/// <summary>The result of evaluating a piece of a format string.</summary>
/// <param name="Text">The text produced.</param>
/// <param name="Truth">Set by boolean functions; otherwise non-empty text is true.</param>
/// <param name="Hit">Whether a placeholder inside had a value, for <c>[...]</c>.</param>
internal readonly record struct Value(string Text, bool? Truth = null, bool Hit = false)
{
    public bool IsTrue => Truth ?? (Text.Length > 0);

    public static Value Bool(bool b) => new(b ? "1" : "0", b);
}

internal static class Evaluator
{
    public static Value Sequence(IReadOnlyList<Node> nodes, ScriptContext context)
    {
        if (nodes.Count == 1) return Node(nodes[0], context);
        var sb = new StringBuilder();
        var hit = false;
        bool? truth = null;
        foreach (var node in nodes)
        {
            var v = Node(node, context);
            sb.Append(v.Text);
            hit |= v.Hit;
            if (v.Truth is { } t) truth = (truth ?? false) || t;
        }
        return new Value(sb.ToString(), truth, hit);
    }

    public static Value Node(Node node, ScriptContext context)
    {
        switch (node)
        {
            case TextNode t:
                return new Value(t.Text);
            case FieldNode f:
                var text = context.Resolve(f.Name);
                return new Value(text, null, text.Length > 0);
            case CondNode c:
                var inner = Sequence(c.Children, context);
                return inner.Hit ? new Value(inner.Text, null, true) : new Value(string.Empty);
            case FuncNode fn:
                var result = Functions.Call(fn, context);
                return result;
            default:
                return new Value(string.Empty);
        }
    }
}
