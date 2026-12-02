using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Ricochet.Mp3Tag.Core.Model;

namespace Ricochet.Mp3Tag.Core.Sources;

/// <summary>MusicBrainz, with covers from the Cover Art Archive.</summary>
/// <remarks>The web service allows about one request a second per client;
/// requests are spaced to respect that.</remarks>
public sealed class MusicBrainzSource : ITagSource
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTime _last = DateTime.MinValue;

    public string Name => "MusicBrainz";

    public IReadOnlyList<string> SearchFields { get; } = ["Artist", "Album"];

    private static async Task<JsonDocument> GetAsync(string url, CancellationToken cancel)
    {
        await Gate.WaitAsync(cancel);
        try
        {
            var wait = _last.AddMilliseconds(1100) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancel);
            using var response = await Web.Client.GetAsync(url, cancel);
            _last = DateTime.UtcNow;
            response.EnsureSuccessStatusCode();
            return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancel), cancellationToken: cancel);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    public async Task<List<SearchResult>> SearchAsync(SourceQuery query, CancellationToken cancel)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(query.Artist)) parts.Add($"artist:\"{Escape(query.Artist)}\"");
        if (!string.IsNullOrWhiteSpace(query.Album)) parts.Add($"release:\"{Escape(query.Album)}\"");
        if (!string.IsNullOrWhiteSpace(query.Free)) parts.Add(Escape(query.Free));
        var lucene = string.Join(" AND ", parts);
        using var doc = await GetAsync($"https://musicbrainz.org/ws/2/release?fmt=json&limit=50&query={Uri.EscapeDataString(lucene)}", cancel);
        var results = new List<SearchResult>();
        if (!doc.RootElement.TryGetProperty("releases", out var releases)) return results;
        foreach (var r in releases.EnumerateArray())
        {
            var id = Str(r, "id");
            var title = Str(r, "title");
            var artist = Credit(r);
            var date = Str(r, "date");
            var country = Str(r, "country");
            var tracks = r.TryGetProperty("track-count", out var tc) ? tc.GetInt32() : 0;
            var format = r.TryGetProperty("media", out var media) && media.GetArrayLength() > 0 ? Str(media[0], "format") : string.Empty;
            var label = r.TryGetProperty("label-info", out var li) && li.GetArrayLength() > 0 && li[0].TryGetProperty("label", out var l) && l.ValueKind == JsonValueKind.Object ? Str(l, "name") : string.Empty;
            var details = string.Join(", ", new[] { format, $"{tracks} tracks", country, label }.Where(s => s.Length > 0 && s != "0 tracks"));
            results.Add(new SearchResult(id, title, artist, date.Length >= 4 ? date[..4] : date, details, $"https://coverartarchive.org/release/{id}/front-250"));
        }
        return results;
    }

    public async Task<Release> GetReleaseAsync(SearchResult result, CancellationToken cancel)
    {
        using var doc = await GetAsync($"https://musicbrainz.org/ws/2/release/{result.Id}?fmt=json&inc=recordings+artist-credits+labels+release-groups+genres+isrcs", cancel);
        var r = doc.RootElement;
        var release = new Release { Source = Name, Url = "https://musicbrainz.org/release/" + result.Id };
        var album = release.Album;
        album.Set("ALBUM", Str(r, "title"));
        album.Set("ALBUMARTIST", Credit(r));
        var date = Str(r, "date");
        if (date.Length > 0) album.Set("YEAR", date);
        album.Set("MUSICBRAINZ_ALBUMID", result.Id);
        album.Set("RELEASECOUNTRY", Str(r, "country"));
        album.Set("RELEASESTATUS", Str(r, "status").ToLowerInvariant());
        album.Set("BARCODE", Str(r, "barcode"));
        if (r.TryGetProperty("release-group", out var rg))
        {
            album.Set("MUSICBRAINZ_RELEASEGROUPID", Str(rg, "id"));
            album.Set("RELEASETYPE", Str(rg, "primary-type").ToLowerInvariant());
            var first = Str(rg, "first-release-date");
            if (first.Length > 0) album.Set("ORIGYEAR", first);
            if (rg.TryGetProperty("genres", out var g) && g.GetArrayLength() > 0) album.Set("GENRE", Str(g[0], "name"));
        }
        if (r.TryGetProperty("genres", out var genres) && genres.GetArrayLength() > 0) album.Set("GENRE", Mixed(Str(genres[0], "name")));
        if (r.TryGetProperty("label-info", out var labels) && labels.GetArrayLength() > 0)
        {
            if (labels[0].TryGetProperty("label", out var label) && label.ValueKind == JsonValueKind.Object) album.Set("PUBLISHER", Str(label, "name"));
            album.Set("CATALOGNUMBER", Str(labels[0], "catalog-number"));
        }
        if (r.TryGetProperty("artist-credit", out var ac) && ac.GetArrayLength() > 0 && ac[0].TryGetProperty("artist", out var aa))
        {
            album.Set("MUSICBRAINZ_ALBUMARTISTID", Str(aa, "id"));
        }

        var media = r.TryGetProperty("media", out var m) ? m.EnumerateArray().ToList() : [];
        var discs = media.Count;
        foreach (var medium in media)
        {
            var disc = medium.TryGetProperty("position", out var pos) ? pos.GetInt32() : 1;
            var tracks = medium.TryGetProperty("tracks", out var t) ? t.EnumerateArray().ToList() : [];
            foreach (var track in tracks)
            {
                var fields = new TagFields();
                fields.Set("TITLE", Str(track, "title"));
                fields.Set("ARTIST", Credit(track));
                fields.Set("TRACK", $"{Str(track, "number")}/{tracks.Count}");
                if (discs > 1) fields.Set("DISCNUMBER", $"{disc}/{discs}");
                fields.Set("MUSICBRAINZ_RELEASETRACKID", Str(track, "id"));
                if (track.TryGetProperty("recording", out var rec))
                {
                    fields.Set("MUSICBRAINZ_TRACKID", Str(rec, "id"));
                    if (rec.TryGetProperty("isrcs", out var isrcs) && isrcs.GetArrayLength() > 0) fields.Set("ISRC", isrcs[0].GetString());
                }
                if (track.TryGetProperty("length", out var len) && len.ValueKind == JsonValueKind.Number)
                {
                    fields.Set("_LENGTH", Scripting.Format.Duration(TimeSpan.FromMilliseconds(len.GetInt64())));
                }
                release.Tracks.Add(fields);
            }
        }
        release.CoverUrls.Add($"https://coverartarchive.org/release/{result.Id}/front");
        return release;
    }

    private static string Mixed(string s) => Scripting.Case.Mixed(s, string.Empty, true);

    internal static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;

    private static string Credit(JsonElement e)
    {
        if (!e.TryGetProperty("artist-credit", out var credits)) return string.Empty;
        var sb = new StringBuilder();
        foreach (var c in credits.EnumerateArray())
        {
            sb.Append(Str(c, "name").Length > 0 ? Str(c, "name") : c.TryGetProperty("artist", out var a) ? Str(a, "name") : string.Empty);
            sb.Append(Str(c, "joinphrase"));
        }
        return sb.ToString();
    }
}

/// <summary>Discogs, with the person's own access token.</summary>
public sealed class DiscogsSource(Func<string?> token) : ITagSource
{
    public string Name => "Discogs";

    public IReadOnlyList<string> SearchFields { get; } = ["Artist", "Album"];

    private async Task<JsonDocument> GetAsync(string url, CancellationToken cancel)
    {
        var key = token();
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException("Discogs needs a personal access token. Create one at discogs.com/settings/developers and enter it in Options, Tag Sources.");
        }
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Discogs", "token=" + key.Trim());
        using var response = await Web.Client.SendAsync(request, cancel);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new InvalidOperationException("Discogs refused the access token. Check it in Options, Tag Sources.");
        response.EnsureSuccessStatusCode();
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancel), cancellationToken: cancel);
    }

    public async Task<List<SearchResult>> SearchAsync(SourceQuery query, CancellationToken cancel)
    {
        var url = "https://api.discogs.com/database/search?type=release&per_page=50";
        if (!string.IsNullOrWhiteSpace(query.Artist)) url += "&artist=" + Uri.EscapeDataString(query.Artist);
        if (!string.IsNullOrWhiteSpace(query.Album)) url += "&release_title=" + Uri.EscapeDataString(query.Album);
        if (!string.IsNullOrWhiteSpace(query.Free)) url += "&q=" + Uri.EscapeDataString(query.Free);
        using var doc = await GetAsync(url, cancel);
        var results = new List<SearchResult>();
        foreach (var r in doc.RootElement.GetProperty("results").EnumerateArray())
        {
            var title = MusicBrainzSource.Str(r, "title");
            var artist = string.Empty;
            var dash = title.IndexOf(" - ", StringComparison.Ordinal);
            if (dash > 0)
            {
                artist = title[..dash];
                title = title[(dash + 3)..];
            }
            var formats = r.TryGetProperty("format", out var f) ? string.Join(", ", f.EnumerateArray().Select(x => x.GetString()).Distinct()) : string.Empty;
            var labels = r.TryGetProperty("label", out var l) && l.GetArrayLength() > 0 ? l[0].GetString() : string.Empty;
            var id = r.TryGetProperty("id", out var idEl) ? idEl.GetRawText() : string.Empty;
            results.Add(new SearchResult(id, title, artist, YearOf(r), string.Join(", ", new[] { formats, MusicBrainzSource.Str(r, "country"), labels }.Where(s => !string.IsNullOrEmpty(s))), MusicBrainzSource.Str(r, "thumb")));
        }
        return results;
    }

    private static string YearOf(JsonElement r) =>
        r.TryGetProperty("year", out var y) ? (y.ValueKind == JsonValueKind.String ? y.GetString() : y.GetRawText()) ?? string.Empty : string.Empty;

    public async Task<Release> GetReleaseAsync(SearchResult result, CancellationToken cancel)
    {
        using var doc = await GetAsync($"https://api.discogs.com/releases/{result.Id}", cancel);
        var r = doc.RootElement;
        var release = new Release { Source = Name, Url = MusicBrainzSource.Str(r, "uri") };
        var album = release.Album;
        album.Set("ALBUM", MusicBrainzSource.Str(r, "title"));
        album.Set("ALBUMARTIST", Artists(r));
        var released = MusicBrainzSource.Str(r, "released");
        album.Set("YEAR", released.Length > 0 ? released.TrimEnd('-', '0').Length >= 4 ? released.Replace("-00", string.Empty) : released : YearOf(r));
        if (r.TryGetProperty("genres", out var genres)) album.Set("GENRE", genres.EnumerateArray().Select(g => g.GetString() ?? string.Empty).ToList());
        if (r.TryGetProperty("styles", out var styles)) album.Set("STYLE", string.Join(", ", styles.EnumerateArray().Select(s => s.GetString())));
        if (r.TryGetProperty("labels", out var labels) && labels.GetArrayLength() > 0)
        {
            album.Set("PUBLISHER", MusicBrainzSource.Str(labels[0], "name"));
            album.Set("CATALOGNUMBER", MusicBrainzSource.Str(labels[0], "catno"));
        }
        album.Set("COUNTRY", MusicBrainzSource.Str(r, "country"));
        album.Set("DISCOGS_RELEASE_ID", result.Id);
        album.Set("WWW", MusicBrainzSource.Str(r, "uri"));

        var tracks = r.TryGetProperty("tracklist", out var tl)
            ? tl.EnumerateArray().Where(t => MusicBrainzSource.Str(t, "type_") is "track" or "").ToList()
            : [];
        var discCount = tracks.Select(t => DiscOf(MusicBrainzSource.Str(t, "position"))).Distinct().Count();
        var number = 0;
        var lastDisc = 0;
        foreach (var t in tracks)
        {
            var fields = new TagFields();
            var disc = DiscOf(MusicBrainzSource.Str(t, "position"));
            if (disc != lastDisc)
            {
                number = 0;
                lastDisc = disc;
            }
            number++;
            fields.Set("TITLE", MusicBrainzSource.Str(t, "title"));
            var artist = Artists(t);
            fields.Set("ARTIST", artist.Length > 0 ? artist : album.First("ALBUMARTIST"));
            fields.Set("TRACK", number.ToString(CultureInfo.InvariantCulture));
            if (discCount > 1) fields.Set("DISCNUMBER", disc.ToString(CultureInfo.InvariantCulture));
            fields.Set("_LENGTH", MusicBrainzSource.Str(t, "duration"));
            release.Tracks.Add(fields);
        }
        if (r.TryGetProperty("images", out var images))
        {
            foreach (var img in images.EnumerateArray().OrderByDescending(i => MusicBrainzSource.Str(i, "type") == "primary"))
            {
                var uri = MusicBrainzSource.Str(img, "uri");
                if (uri.Length > 0) release.CoverUrls.Add(uri);
            }
        }
        return release;
    }

    private static int DiscOf(string position)
    {
        var dash = position.IndexOfAny(['-', '.']);
        return dash > 0 && int.TryParse(position[..dash], out var d) ? d : 1;
    }

    private static string Artists(JsonElement e)
    {
        if (!e.TryGetProperty("artists", out var artists)) return string.Empty;
        var sb = new StringBuilder();
        foreach (var a in artists.EnumerateArray())
        {
            var name = MusicBrainzSource.Str(a, "anv");
            if (name.Length == 0) name = MusicBrainzSource.Str(a, "name");
            // Discogs numbers same-named artists: "Prince (2)".
            name = System.Text.RegularExpressions.Regex.Replace(name, @" \(\d+\)$", string.Empty);
            sb.Append(name);
            var join = MusicBrainzSource.Str(a, "join");
            if (join.Length > 0) sb.Append(join == "," ? ", " : " " + join + " ");
        }
        return sb.ToString().Trim();
    }
}
