using System.Net.Http.Headers;
using Ricochet.Mp3Tag.Core.Model;

namespace Ricochet.Mp3Tag.Core.Sources;

/// <summary>What a person typed to search a tag source.</summary>
public sealed record SourceQuery(string Artist, string Album, string Free = "")
{
    public string Combined => string.Join(' ', new[] { Artist, Album, Free }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

/// <summary>One line in a search result list.</summary>
public sealed record SearchResult(string Id, string Title, string Artist, string Year, string Details, string? ThumbnailUrl = null)
{
    public string Display => string.Join(" · ", new[] { Artist, Title, Year, Details }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

/// <summary>A release as a source describes it: album-level fields, one set
/// of fields per track, and where its covers are.</summary>
public sealed class Release
{
    public TagFields Album { get; } = new();

    public List<TagFields> Tracks { get; } = [];

    public List<string> CoverUrls { get; } = [];

    public string Source { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;
}

/// <summary>An online database that can fill in tags.</summary>
public interface ITagSource
{
    string Name { get; }

    /// <summary>The search boxes this source wants, e.g. Artist and Album.</summary>
    IReadOnlyList<string> SearchFields { get; }

    Task<List<SearchResult>> SearchAsync(SourceQuery query, CancellationToken cancel);

    Task<Release> GetReleaseAsync(SearchResult result, CancellationToken cancel);
}

/// <summary>The one HTTP client, identified as this app as the
/// MusicBrainz and Discogs terms ask.</summary>
public static class Web
{
    public static string Version { get; set; } = "0.1.0";

    public static string? Proxy { get; set; }

    private static HttpClient? _client;
    private static readonly object Gate = new();

    public static HttpClient Client
    {
        get
        {
            lock (Gate)
            {
                if (_client is not null) return _client;
                var handler = new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All };
                if (!string.IsNullOrWhiteSpace(Proxy))
                {
                    handler.Proxy = new System.Net.WebProxy(Proxy);
                    handler.UseProxy = true;
                }
                _client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
                _client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RicochetMP3TAG", Version));
                _client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("(+https://github.com/LuciRift/Ricochet-MP3TAG)"));
                return _client;
            }
        }
    }

    /// <summary>Drops the client so a changed proxy setting takes effect.</summary>
    public static void Reset()
    {
        lock (Gate) _client = null;
    }

    public static async Task<byte[]?> DownloadAsync(string url, CancellationToken cancel)
    {
        try
        {
            return await Client.GetByteArrayAsync(url, cancel);
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }
}

/// <summary>
/// Copies a release onto files: album fields onto all, track fields in
/// order, only the fields the person left ticked.
/// </summary>
public static class ReleaseApplier
{
    public static void Apply(AudioFile file, Release release, int trackIndex, ISet<string> enabledFields, CoverArt? cover)
    {
        foreach (var name in release.Album.Names)
        {
            if (enabledFields.Contains(name)) file.Fields.Set(name, release.Album.Get(name));
        }
        if (trackIndex >= 0 && trackIndex < release.Tracks.Count)
        {
            var track = release.Tracks[trackIndex];
            foreach (var name in track.Names)
            {
                if (enabledFields.Contains(name)) file.Fields.Set(name, track.Get(name));
            }
        }
        if (cover is not null)
        {
            file.Covers.RemoveAll(c => c.Type == CoverType.FrontCover);
            file.Covers.Insert(0, cover.Clone());
        }
    }

    /// <summary>Every field name in a release, album fields first.</summary>
    public static List<string> FieldNames(Release release) =>
        release.Album.Names.Concat(release.Tracks.SelectMany(t => t.Names)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
