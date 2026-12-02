using System.Globalization;
using System.Text;
using Ricochet.Mp3Tag.Core.Model;

namespace Ricochet.Mp3Tag.Core.Sources;

/// <summary>
/// freedb-style lookups by disc ID: online at GnuDB, or in a local freedb
/// folder (Ctrl+L).
/// </summary>
/// <remarks>
/// A disc ID is computed from the selected files' lengths as if they were
/// the tracks of a CD, in order, starting after the usual two-second lead-in.
/// That is how a ripped album is found again: the lengths identify it.
/// </remarks>
public sealed class FreedbSource : ITagSource
{
    private readonly Func<IReadOnlyList<AudioFile>> _selection;
    private readonly Func<string> _localFolder;
    private readonly Func<string> _user;

    public FreedbSource(Func<IReadOnlyList<AudioFile>> selection, Func<string> localFolder, Func<string> user, bool local)
    {
        _selection = selection;
        _localFolder = localFolder;
        _user = user;
        IsLocal = local;
    }

    public bool IsLocal { get; }

    public string Name => IsLocal ? "freedb (local)" : "GnuDB (freedb)";

    public IReadOnlyList<string> SearchFields { get; } = [];

    public static (string DiscId, int[] Offsets, int TotalSeconds) DiscId(IReadOnlyList<TimeSpan> lengths)
    {
        var offsets = new int[lengths.Count];
        var frame = 150;
        var n = 0;
        for (var i = 0; i < lengths.Count; i++)
        {
            offsets[i] = frame;
            n += DigitSum(frame / 75);
            frame += (int)Math.Round(lengths[i].TotalSeconds * 75);
        }
        var total = frame / 75 - offsets[0] / 75;
        var id = ((uint)(n % 0xFF) << 24) | ((uint)total << 8) | (uint)lengths.Count;
        return (id.ToString("x8", CultureInfo.InvariantCulture), offsets, frame / 75);
    }

    private static int DigitSum(int n)
    {
        var sum = 0;
        while (n > 0)
        {
            sum += n % 10;
            n /= 10;
        }
        return sum;
    }

    public async Task<List<SearchResult>> SearchAsync(SourceQuery query, CancellationToken cancel)
    {
        var files = _selection();
        if (files.Count == 0) throw new InvalidOperationException("Select the album's files, in track order, first.");
        var (id, offsets, seconds) = DiscId(files.Select(f => f.Info.Duration).ToList());

        if (IsLocal)
        {
            var folder = _localFolder();
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                throw new InvalidOperationException("Choose the local freedb folder in Options, Tag Sources.");
            }
            var results = new List<SearchResult>();
            foreach (var genreDir in Directory.EnumerateDirectories(folder))
            {
                var path = Path.Combine(genreDir, id);
                if (!File.Exists(path)) continue;
                var record = Parse(await File.ReadAllTextAsync(path, Encoding.UTF8, cancel));
                results.Add(new SearchResult(path, record.Album.First("ALBUM"), record.Album.First("ARTIST"), record.Album.First("YEAR"), Path.GetFileName(genreDir) + " " + id));
            }
            return results;
        }

        var cmd = $"cddb query {id} {offsets.Length} {string.Join(' ', offsets)} {seconds}";
        var text = await CddbAsync(cmd, cancel);
        var lines = text.Replace("\r", string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var list = new List<SearchResult>();
        if (lines.Length == 0) return list;
        IEnumerable<string> matches = lines[0].StartsWith("200", StringComparison.Ordinal) ? [lines[0][4..]]
            : lines[0].StartsWith("21", StringComparison.Ordinal) ? lines.Skip(1).TakeWhile(l => l != ".")
            : [];
        foreach (var m in matches)
        {
            // genre discid Artist / Title
            var parts = m.Split(' ', 3);
            if (parts.Length < 3) continue;
            var title = parts[2];
            var slash = title.IndexOf(" / ", StringComparison.Ordinal);
            var artist = slash > 0 ? title[..slash] : string.Empty;
            var album = slash > 0 ? title[(slash + 3)..] : title;
            list.Add(new SearchResult(parts[0] + " " + parts[1], album, artist, string.Empty, parts[0]));
        }
        return list;
    }

    public async Task<Release> GetReleaseAsync(SearchResult result, CancellationToken cancel)
    {
        var text = IsLocal
            ? await File.ReadAllTextAsync(result.Id, Encoding.UTF8, cancel)
            : await CddbAsync("cddb read " + result.Id, cancel);
        var release = Parse(text);
        release.Source = Name;
        return release;
    }

    private async Task<string> CddbAsync(string command, CancellationToken cancel)
    {
        var user = _user();
        if (string.IsNullOrWhiteSpace(user)) user = "ricochet";
        var hello = $"{user} localhost RicochetMP3TAG {Web.Version}";
        var url = "https://gnudb.gnudb.org/~cddb/cddb.cgi?cmd=" + Uri.EscapeDataString(command).Replace("%20", "+")
            + "&hello=" + Uri.EscapeDataString(hello).Replace("%20", "+") + "&proto=6";
        return await Web.Client.GetStringAsync(url, cancel);
    }

    /// <summary>Parses an xmcd record.</summary>
    public static Release Parse(string xmcd)
    {
        var release = new Release();
        var values = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in xmcd.Replace("\r", string.Empty).Split('\n'))
        {
            if (raw.StartsWith('#') || !raw.Contains('=')) continue;
            var eq = raw.IndexOf('=');
            var key = raw[..eq].Trim();
            if (!values.TryGetValue(key, out var sb)) values[key] = sb = new StringBuilder();
            sb.Append(raw[(eq + 1)..]);
        }
        string V(string k) => values.TryGetValue(k, out var sb) ? sb.ToString().Replace("\\n", "\n").Replace("\\t", "\t").Replace("\\\\", "\\") : string.Empty;

        var dtitle = V("DTITLE");
        var slash = dtitle.IndexOf(" / ", StringComparison.Ordinal);
        var artist = slash > 0 ? dtitle[..slash] : dtitle;
        var album = slash > 0 ? dtitle[(slash + 3)..] : dtitle;
        release.Album.Set("ARTIST", artist);
        release.Album.Set("ALBUMARTIST", artist);
        release.Album.Set("ALBUM", album);
        release.Album.Set("YEAR", V("DYEAR"));
        release.Album.Set("GENRE", V("DGENRE"));
        release.Album.Set("COMMENT", V("EXTD").Trim());

        var count = values.Keys.Count(k => k.StartsWith("TTITLE", StringComparison.OrdinalIgnoreCase));
        for (var i = 0; i < count; i++)
        {
            var fields = new TagFields();
            var title = V("TTITLE" + i);
            // "Various" discs write "Artist / Title" per track.
            var ts = title.IndexOf(" / ", StringComparison.Ordinal);
            if (ts > 0 && artist.Contains("Various", StringComparison.OrdinalIgnoreCase))
            {
                fields.Set("ARTIST", title[..ts]);
                title = title[(ts + 3)..];
            }
            fields.Set("TITLE", title);
            fields.Set("TRACK", $"{i + 1}/{count}");
            release.Tracks.Add(fields);
        }
        return release;
    }
}
