namespace Ricochet.Mp3Tag.Core.Model;

/// <summary>
/// The fields of one file's tag: an ordered, case-insensitive multimap from a
/// field name (ARTIST, TITLE, MUSICBRAINZ_TRACKID...) to its values.
/// </summary>
/// <remarks>
/// Names are kept in upper case, the way they are shown in Extended Tags.
/// Placeholders in format strings are looked up case-insensitively, so
/// <c>%artist%</c> and <c>%ARTIST%</c> are the same field. A field with
/// several values (two artists, say) keeps them in order; the Tag Panel
/// and placeholders show them joined with <see cref="Separator"/>.
/// </remarks>
public sealed class TagFields
{
    /// <summary>How several values of one field are shown in a single line.</summary>
    public const string Separator = "\\\\";

    private readonly List<KeyValuePair<string, List<string>>> _items = [];

    public TagFields()
    {
    }

    public TagFields(TagFields other)
    {
        foreach (var item in other._items) _items.Add(new(item.Key, [.. item.Value]));
    }

    public IEnumerable<string> Names => _items.Select(i => i.Key);

    public int Count => _items.Count;

    public bool Contains(string name) => Index(name) >= 0;

    /// <summary>Every value of a field, or an empty list when it is absent.</summary>
    public IReadOnlyList<string> Get(string name)
    {
        var i = Index(name);
        return i < 0 ? [] : _items[i].Value;
    }

    /// <summary>The first value of a field, or an empty string.</summary>
    public string First(string name)
    {
        var values = Get(name);
        return values.Count > 0 ? values[0] : string.Empty;
    }

    /// <summary>All values joined with the display separator.</summary>
    public string Joined(string name) => string.Join(Separator, Get(name));

    /// <summary>Replaces a field's values. Empty values are dropped, and no
    /// values at all removes the field.</summary>
    public void Set(string name, IEnumerable<string> values)
    {
        name = Normalise(name);
        var list = values.Where(v => !string.IsNullOrEmpty(v)).ToList();
        var i = Index(name);
        if (list.Count == 0)
        {
            if (i >= 0) _items.RemoveAt(i);
            return;
        }
        if (i >= 0) _items[i] = new(_items[i].Key, list);
        else _items.Add(new(name, list));
    }

    /// <summary>Sets a field from a display line, splitting on the
    /// multi-value separator.</summary>
    public void SetJoined(string name, string? joined) =>
        Set(name, string.IsNullOrEmpty(joined) ? [] : joined.Split(Separator));

    public void Set(string name, string? value) => Set(name, value is null ? [] : [value]);

    public void Add(string name, string value)
    {
        if (string.IsNullOrEmpty(value)) return;
        name = Normalise(name);
        var i = Index(name);
        if (i >= 0) _items[i].Value.Add(value);
        else _items.Add(new(name, [value]));
    }

    public bool Remove(string name)
    {
        var i = Index(name);
        if (i < 0) return false;
        _items.RemoveAt(i);
        return true;
    }

    public void Clear() => _items.Clear();

    /// <summary>Renames a field, keeping its place and its values.</summary>
    public void Rename(string from, string to)
    {
        var i = Index(from);
        if (i < 0) return;
        var values = _items[i].Value;
        _items.RemoveAt(i);
        var existing = Index(to);
        if (existing >= 0) _items[existing].Value.AddRange(values);
        else _items.Insert(i, new(Normalise(to), values));
    }

    public IEnumerable<(string Name, string Value)> Flatten()
    {
        foreach (var item in _items)
        {
            foreach (var value in item.Value) yield return (item.Key, value);
        }
    }

    public bool ContentEquals(TagFields other)
    {
        if (other.Count != Count) return false;
        foreach (var item in _items)
        {
            var theirs = other.Get(item.Key);
            if (!theirs.SequenceEqual(item.Value)) return false;
        }
        return true;
    }

    public static string Normalise(string name) => name.Trim().ToUpperInvariant();

    private int Index(string name)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (string.Equals(_items[i].Key, name, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }
}
