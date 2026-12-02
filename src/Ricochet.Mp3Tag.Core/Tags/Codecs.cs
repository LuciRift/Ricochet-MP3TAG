using System.Globalization;
using Ricochet.Mp3Tag.Core.Model;
using TagLib;

namespace Ricochet.Mp3Tag.Core.Tags;

/// <summary>The ID3v1 genre list and a few helpers around it.</summary>
public static class Genres
{
    public static IReadOnlyList<string> All { get; } = TagLib.Genres.Audio.OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToArray();

    public static string? Name(byte index)
    {
        var name = TagLib.Genres.IndexToAudio(index);
        return string.IsNullOrEmpty(name) ? null : name;
    }
}

/// <summary>Vorbis comments (FLAC, Ogg Vorbis, Opus, Speex).</summary>
internal static class XiphCodec
{
    private static readonly Dictionary<string, string> ToField = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TRACKNUMBER"] = "TRACK",
        ["DATE"] = "YEAR",
        ["TRACKTOTAL"] = "TOTALTRACKS",
        ["TOTALTRACKS"] = "TOTALTRACKS",
        ["DISCTOTAL"] = "TOTALDISCS",
        ["TOTALDISCS"] = "TOTALDISCS",
        ["ALBUM ARTIST"] = "ALBUMARTIST",
        ["ORIGINALDATE"] = "ORIGYEAR",
        ["ORIGINALYEAR"] = "ORIGYEAR",
    };

    private static readonly Dictionary<string, string> ToKey = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TRACK"] = "TRACKNUMBER",
        ["YEAR"] = "DATE",
        ["TOTALTRACKS"] = "TRACKTOTAL",
        ["TOTALDISCS"] = "DISCTOTAL",
        ["ORIGYEAR"] = "ORIGINALDATE",
    };

    public static TagFields Read(TagLib.Ogg.XiphComment tag)
    {
        var fields = new TagFields();
        foreach (var key in tag)
        {
            if (key.Equals("METADATA_BLOCK_PICTURE", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("COVERART", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("COVERARTMIME", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var name = ToField.TryGetValue(key, out var mapped) ? mapped : key;
            foreach (var value in tag.GetField(key)) fields.Add(name, value);
        }
        return fields;
    }

    public static void Write(TagLib.Ogg.XiphComment tag, TagFields fields)
    {
        foreach (var key in tag.ToList())
        {
            if (key.Equals("METADATA_BLOCK_PICTURE", StringComparison.OrdinalIgnoreCase)) continue;
            tag.RemoveField(key);
        }
        foreach (var name in fields.Names)
        {
            var values = fields.Get(name).ToList();
            if (name == "TRACK" && values.Count == 1 && values[0].Contains('/'))
            {
                var parts = values[0].Split('/', 2);
                tag.SetField("TRACKNUMBER", [parts[0]]);
                if (!fields.Contains("TOTALTRACKS") && parts[1].Length > 0) tag.SetField("TRACKTOTAL", [parts[1]]);
                continue;
            }
            if (name == "DISCNUMBER" && values.Count == 1 && values[0].Contains('/'))
            {
                var parts = values[0].Split('/', 2);
                tag.SetField("DISCNUMBER", [parts[0]]);
                if (!fields.Contains("TOTALDISCS") && parts[1].Length > 0) tag.SetField("DISCTOTAL", [parts[1]]);
                continue;
            }
            var key = ToKey.TryGetValue(name, out var mapped) ? mapped : name;
            tag.SetField(key, [.. values]);
        }
    }
}

/// <summary>APEv2 items (APE, Musepack, WavPack, TAK, OptimFROG, TTA, and
/// optionally MP3).</summary>
internal static class ApeCodec
{
    private static readonly Dictionary<string, string> ToKey = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TITLE"] = "Title", ["ARTIST"] = "Artist", ["ALBUM"] = "Album", ["YEAR"] = "Year", ["TRACK"] = "Track",
        ["GENRE"] = "Genre", ["COMMENT"] = "Comment", ["COMPOSER"] = "Composer", ["COPYRIGHT"] = "Copyright",
        ["PUBLISHER"] = "Publisher", ["CONDUCTOR"] = "Conductor", ["SUBTITLE"] = "Subtitle",
        ["UNSYNCEDLYRICS"] = "Lyrics", ["ISRC"] = "ISRC", ["LANGUAGE"] = "Language",
        ["ALBUMARTIST"] = "Album Artist", ["DISCNUMBER"] = "Disc",
    };

    private static readonly Dictionary<string, string> ToField = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Album Artist"] = "ALBUMARTIST", ["Disc"] = "DISCNUMBER", ["Lyrics"] = "UNSYNCEDLYRICS",
        ["Track"] = "TRACK", ["Year"] = "YEAR",
    };

    public static TagFields Read(TagLib.Ape.Tag tag)
    {
        var fields = new TagFields();
        foreach (var key in tag)
        {
            var item = tag.GetItem(key);
            if (item is null || item.Type != TagLib.Ape.ItemType.Text) continue;
            var name = ToField.TryGetValue(key, out var mapped) ? mapped : key;
            foreach (var v in item.ToStringArray()) fields.Add(name, v);
        }
        return fields;
    }

    public static void Write(TagLib.Ape.Tag tag, TagFields fields)
    {
        foreach (var key in tag.ToList())
        {
            var item = tag.GetItem(key);
            if (item is not null && item.Type == TagLib.Ape.ItemType.Text) tag.RemoveItem(key);
        }
        foreach (var name in fields.Names)
        {
            var key = ToKey.TryGetValue(name, out var mapped) ? mapped : name;
            tag.SetValue(key, [.. fields.Get(name)]);
        }
    }
}

/// <summary>MP4 / iTunes atoms.</summary>
internal static class Mp4Codec
{
    private enum Kind
    {
        Text,
        Int8,
        Int16,
        Int32,
        Bool,
    }

    private static readonly (string Field, string Atom, Kind Kind)[] Atoms =
    [
        ("TITLE", "©nam", Kind.Text), ("ARTIST", "©ART", Kind.Text), ("ALBUM", "©alb", Kind.Text),
        ("ALBUMARTIST", "aART", Kind.Text), ("YEAR", "©day", Kind.Text), ("GENRE", "©gen", Kind.Text),
        ("COMMENT", "©cmt", Kind.Text), ("COMPOSER", "©wrt", Kind.Text), ("CONTENTGROUP", "©grp", Kind.Text),
        ("UNSYNCEDLYRICS", "©lyr", Kind.Text), ("ENCODEDBY", "©too", Kind.Text), ("COPYRIGHT", "cprt", Kind.Text),
        ("DESCRIPTION", "desc", Kind.Text), ("LONGDESCRIPTION", "ldes", Kind.Text), ("TVSHOW", "tvsh", Kind.Text),
        ("TVEPISODEID", "tven", Kind.Text), ("TVNETWORK", "tvnn", Kind.Text), ("ALBUMSORT", "soal", Kind.Text),
        ("ARTISTSORT", "soar", Kind.Text), ("ALBUMARTISTSORT", "soaa", Kind.Text), ("TITLESORT", "sonm", Kind.Text),
        ("COMPOSERSORT", "soco", Kind.Text), ("SHOWSORT", "sosn", Kind.Text), ("PODCASTCATEGORY", "catg", Kind.Text),
        ("PODCASTKEYWORDS", "keyw", Kind.Text), ("PODCASTURL", "purl", Kind.Text), ("PODCASTID", "egid", Kind.Text),
        ("WORK", "©wrk", Kind.Text), ("MOVEMENTNAME", "©mvn", Kind.Text), ("ITUNESPURCHASEDATE", "purd", Kind.Text),
        ("ITUNESOWNER", "ownr", Kind.Text), ("ITUNESACCOUNT", "apID", Kind.Text), ("DIRECTOR", "©dir", Kind.Text),
        ("ENCODERSETTINGS", "©enc", Kind.Text), ("GROUPING", "grup", Kind.Text),
        ("BPM", "tmpo", Kind.Int16), ("COMPILATION", "cpil", Kind.Bool), ("ITUNESGAPLESS", "pgap", Kind.Bool),
        ("PODCAST", "pcst", Kind.Bool), ("ITUNESHDVIDEO", "hdvd", Kind.Int8), ("ITUNESMEDIATYPE", "stik", Kind.Int8),
        ("ITUNESADVISORY", "rtng", Kind.Int8), ("TVSEASON", "tvsn", Kind.Int32), ("TVEPISODE", "tves", Kind.Int32),
        ("ITUNESCATALOGID", "cnID", Kind.Int32), ("ITUNESARTISTID", "atID", Kind.Int32), ("ITUNESALBUMID", "plID", Kind.Int32),
        ("ITUNESGENREID", "geID", Kind.Int32), ("ITUNESCOMPOSERID", "cmID", Kind.Int32), ("ITUNESCOUNTRYID", "sfID", Kind.Int32),
        ("ITUNESACCOUNTTYPE", "akID", Kind.Int8), ("MOVEMENT", "©mvi", Kind.Int16), ("MOVEMENTTOTAL", "©mvc", Kind.Int16),
        ("SHOWMOVEMENT", "shwm", Kind.Bool),
    ];

    /// <summary>iTunes media kinds as numbers and as shown.</summary>
    public static readonly (int Value, string Name)[] MediaTypes =
    [
        (0, "Movie (old)"), (1, "Normal"), (2, "Audiobook"), (5, "Whacked Bookmark"), (6, "Music Video"), (9, "Movie"),
        (10, "TV Show"), (11, "Booklet"), (14, "Ringtone"), (21, "Podcast"), (23, "iTunes U"),
    ];

    private static readonly (int Value, string Name)[] Advisory = [(0, "None"), (1, "Explicit"), (2, "Clean"), (4, "Explicit (old)")];

    private static ByteVector Box(string atom)
    {
        var bytes = atom.Select(c => (byte)c).ToArray();
        return new ByteVector(bytes);
    }

    public static TagFields Read(TagLib.Mpeg4.AppleTag tag)
    {
        var fields = new TagFields();
        foreach (var (field, atom, kind) in Atoms)
        {
            var type = Box(atom);
            if (kind == Kind.Text)
            {
                foreach (var v in tag.GetText(type)) fields.Add(field, v);
                continue;
            }
            var box = tag.DataBoxes(type).FirstOrDefault();
            if (box is null || box.Data.Count == 0) continue;
            long number = 0;
            foreach (var b in box.Data) number = (number << 8) | b;
            fields.Add(field, field switch
            {
                "ITUNESMEDIATYPE" => MediaTypes.FirstOrDefault(m => m.Value == number).Name ?? number.ToString(CultureInfo.InvariantCulture),
                "ITUNESADVISORY" => Advisory.FirstOrDefault(m => m.Value == number).Name ?? number.ToString(CultureInfo.InvariantCulture),
                _ => number.ToString(CultureInfo.InvariantCulture),
            });
        }

        // Genre as a number (gnre) when there is no text genre.
        if (!fields.Contains("GENRE") && tag.DataBoxes(Box("gnre")).FirstOrDefault() is { Data.Count: >= 2 } gnre)
        {
            var index = (gnre.Data[0] << 8 | gnre.Data[1]) - 1;
            if (index is >= 0 and < 256 && Genres.Name((byte)index) is { } genre) fields.Add("GENRE", genre);
        }

        if (tag.Track > 0) fields.Add("TRACK", tag.TrackCount > 0 ? $"{tag.Track}/{tag.TrackCount}" : tag.Track.ToString(CultureInfo.InvariantCulture));
        if (tag.Disc > 0) fields.Add("DISCNUMBER", tag.DiscCount > 0 ? $"{tag.Disc}/{tag.DiscCount}" : tag.Disc.ToString(CultureInfo.InvariantCulture));

        // Free-form atoms: ----:mean:name.
        foreach (var box in tag)
        {
            if (box.BoxType != "----") continue;
            string? mean = null, name = null;
            var values = new List<string>();
            foreach (var child in box.Children)
            {
                if (child.BoxType == "mean") mean = AdditionalText(child);
                else if (child.BoxType == "name") name = AdditionalText(child);
                else if (child is TagLib.Mpeg4.AppleDataBox data && data.Text is { } text) values.Add(text);
            }
            if (name is null) continue;
            var fieldName = mean is null or "com.apple.iTunes" ? name : name;
            foreach (var v in values) fields.Add(fieldName, v);
        }
        return fields;
    }

    private static string? AdditionalText(TagLib.Mpeg4.Box box) =>
        box is TagLib.Mpeg4.AppleAdditionalInfoBox info ? info.Text : null;

    public static void Write(TagLib.Mpeg4.AppleTag tag, TagFields fields)
    {
        var handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "TRACK", "DISCNUMBER" };
        foreach (var (field, atom, kind) in Atoms)
        {
            handled.Add(field);
            var type = Box(atom);
            var values = fields.Get(field);
            if (values.Count == 0)
            {
                tag.ClearData(type);
                continue;
            }
            if (kind == Kind.Text)
            {
                tag.SetText(type, [.. values]);
                continue;
            }
            long number = field switch
            {
                "ITUNESMEDIATYPE" => MediaTypes.FirstOrDefault(m => m.Name.Equals(values[0], StringComparison.OrdinalIgnoreCase)) is { Name: not null } m ? m.Value : ParseLong(values[0]),
                "ITUNESADVISORY" => Advisory.FirstOrDefault(m => m.Name.Equals(values[0], StringComparison.OrdinalIgnoreCase)) is { Name: not null } a ? a.Value : ParseLong(values[0]),
                _ => ParseLong(values[0]),
            };
            var size = kind switch { Kind.Int8 or Kind.Bool => 1, Kind.Int16 => 2, _ => 4 };
            var bytes = new byte[size];
            for (var i = size - 1; i >= 0; i--)
            {
                bytes[i] = (byte)(number & 0xFF);
                number >>= 8;
            }
            tag.SetData(type, new ByteVector(bytes), (uint)TagLib.Mpeg4.AppleDataBox.FlagType.ContainsData);
        }
        tag.ClearData(Box("gnre"));

        var (track, trackCount) = SplitNumber(fields.First("TRACK"));
        tag.Track = track;
        tag.TrackCount = trackCount;
        var (disc, discCount) = SplitNumber(fields.First("DISCNUMBER"));
        tag.Disc = disc;
        tag.DiscCount = discCount;

        // Remove every free-form atom, then write the remaining fields as such.
        foreach (var box in tag.ToList())
        {
            if (box.BoxType != "----") continue;
            string? mean = null, name = null;
            foreach (var child in box.Children)
            {
                if (child.BoxType == "mean") mean = AdditionalText(child);
                else if (child.BoxType == "name") name = AdditionalText(child);
            }
            if (mean is not null && name is not null) tag.SetDashBoxes(mean, name, []);
        }
        foreach (var name in fields.Names)
        {
            if (handled.Contains(name)) continue;
            tag.SetDashBoxes("com.apple.iTunes", name, [.. fields.Get(name)]);
        }
    }

    private static long ParseLong(string s) => long.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    internal static (uint Number, uint Total) SplitNumber(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return (0, 0);
        var parts = value.Split('/', 2);
        uint.TryParse(parts[0].Trim(), out var n);
        uint t = 0;
        if (parts.Length > 1) uint.TryParse(parts[1].Trim(), out t);
        return (n, t);
    }
}

/// <summary>Windows Media (ASF) attributes.</summary>
internal static class AsfCodec
{
    private static readonly (string Field, string Name)[] Map =
    [
        ("ALBUM", "WM/AlbumTitle"), ("ALBUMARTIST", "WM/AlbumArtist"), ("TRACK", "WM/TrackNumber"),
        ("DISCNUMBER", "WM/PartOfSet"), ("YEAR", "WM/Year"), ("GENRE", "WM/Genre"), ("COMPOSER", "WM/Composer"),
        ("PUBLISHER", "WM/Publisher"), ("CONDUCTOR", "WM/Conductor"), ("BPM", "WM/BeatsPerMinute"),
        ("UNSYNCEDLYRICS", "WM/Lyrics"), ("ENCODEDBY", "WM/EncodedBy"), ("LYRICIST", "WM/Writer"),
        ("CONTENTGROUP", "WM/ContentGroupDescription"), ("SUBTITLE", "WM/SubTitle"), ("ORIGARTIST", "WM/OriginalArtist"),
        ("ORIGALBUM", "WM/OriginalAlbumTitle"), ("ORIGYEAR", "WM/OriginalReleaseYear"), ("ISRC", "WM/ISRC"),
        ("LANGUAGE", "WM/Language"), ("MOOD", "WM/Mood"), ("INITIALKEY", "WM/InitialKey"),
        ("ALBUMSORT", "WM/AlbumSortOrder"), ("ARTISTSORT", "WM/ArtistSortOrder"), ("TITLESORT", "WM/TitleSortOrder"),
        ("ALBUMARTISTSORT", "WM/AlbumArtistSortOrder"), ("COMPOSERSORT", "WM/ComposerSortOrder"),
        ("ENCODERSETTINGS", "WM/EncodingSettings"), ("MEDIATYPE", "WM/Media"), ("COMPILATION", "WM/IsCompilation"),
        ("MUSICBRAINZ_TRACKID", "MusicBrainz/Track Id"), ("MUSICBRAINZ_ALBUMID", "MusicBrainz/Album Id"),
        ("MUSICBRAINZ_ARTISTID", "MusicBrainz/Artist Id"), ("MUSICBRAINZ_ALBUMARTISTID", "MusicBrainz/Album Artist Id"),
        ("MUSICBRAINZ_RELEASEGROUPID", "MusicBrainz/Release Group Id"),
    ];

    /// <summary>Descriptors that describe the stream rather than the music.</summary>
    private static bool IsTechnical(string name) =>
        name is "WM/Picture" or "IsVBR" or "WMFSDKVersion" or "WMFSDKNeeded" or "DeviceConformanceTemplate" or "WM/MediaPrimaryClassID"
            or "WM/WMContentID" or "WM/WMCollectionID" or "WM/WMCollectionGroupID" or "WM/UniqueFileIdentifier" or "WM/Track"
            or "WM/ProviderStyle" or "WM/Provider" or "WM/ProviderRating" or "WM/MCDI" or "WM/MediaClassPrimaryID"
            or "WM/MediaClassSecondaryID" or "WM/EncodingTime" or "WM/ToolName" or "WM/ToolVersion" or "IsProtected"
            or "WM/WMADRCPeakReference" or "WM/WMADRCAverageReference" or "WM/WMADRCPeakTarget" or "WM/WMADRCAverageTarget"
            or "Is_Protected" or "WM/Codec" or "BufferAverage" or "WM/MediaStationCallSign" or "WM/MediaStationName";

    public static TagFields Read(TagLib.Asf.Tag tag)
    {
        var fields = new TagFields();
        if (!string.IsNullOrEmpty(tag.Title)) fields.Add("TITLE", tag.Title);
        if (tag.ContentDescriptionObject?.Author is { Length: > 0 } author) fields.Add("ARTIST", author);
        if (!string.IsNullOrEmpty(tag.Copyright)) fields.Add("COPYRIGHT", tag.Copyright);
        if (tag.ContentDescriptionObject?.Description is { Length: > 0 } description) fields.Add("COMMENT", description);

        var byName = Map.ToDictionary(m => m.Name, m => m.Field, StringComparer.OrdinalIgnoreCase);
        foreach (var descriptor in tag)
        {
            if (IsTechnical(descriptor.Name)) continue;
            if (descriptor.Type == TagLib.Asf.DataType.Bytes) continue;
            var field = byName.TryGetValue(descriptor.Name, out var mapped) ? mapped : descriptor.Name;
            var value = descriptor.Type == TagLib.Asf.DataType.Bool ? (descriptor.ToBool() ? "1" : "0") : descriptor.ToString();
            if (!string.IsNullOrEmpty(value)) fields.Add(field, value);
        }
        return fields;
    }

    public static void Write(TagLib.Asf.Tag tag, TagFields fields)
    {
        tag.Title = NullIfEmpty(fields.First("TITLE"));
        if (tag.ContentDescriptionObject is { } cd)
        {
            cd.Author = NullIfEmpty(fields.Joined("ARTIST").Replace(TagFields.Separator, "; "));
            cd.Description = NullIfEmpty(fields.First("COMMENT"));
        }
        tag.Copyright = NullIfEmpty(fields.First("COPYRIGHT"));

        foreach (var descriptor in tag.ToList())
        {
            if (IsTechnical(descriptor.Name) || descriptor.Type == TagLib.Asf.DataType.Bytes) continue;
            tag.RemoveDescriptors(descriptor.Name);
        }

        var handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "TITLE", "ARTIST", "COPYRIGHT", "COMMENT" };
        foreach (var (field, name) in Map)
        {
            handled.Add(field);
            var values = fields.Get(field);
            if (values.Count == 0) continue;
            tag.SetDescriptors(name, [.. values.Select(v => new TagLib.Asf.ContentDescriptor(name, v))]);
        }
        foreach (var name in fields.Names)
        {
            if (handled.Contains(name)) continue;
            tag.SetDescriptors(name, [.. fields.Get(name).Select(v => new TagLib.Asf.ContentDescriptor(name, v))]);
        }
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;
}

/// <summary>RIFF INFO chunks in WAV files.</summary>
internal static class RiffInfoCodec
{
    private static readonly (string Field, string Id)[] Map =
    [
        ("TITLE", "INAM"), ("ARTIST", "IART"), ("ALBUM", "IPRD"), ("YEAR", "ICRD"), ("GENRE", "IGNR"),
        ("COMMENT", "ICMT"), ("TRACK", "ITRK"), ("COPYRIGHT", "ICOP"), ("ENGINEER", "IENG"),
        ("ENCODERSETTINGS", "ISFT"), ("LANGUAGE", "ILNG"), ("COMPOSER", "IMUS"), ("SUBJECT", "ISBJ"),
        ("SOURCE", "ISRC"), ("TECHNICIAN", "ITCH"), ("KEYWORDS", "IKEY"), ("MEDIATYPE", "IMED"),
        ("LYRICIST", "IWRI"), ("ENCODEDBY", "ITCH"), ("RATING", "IRTD"), ("ALBUMARTIST", "IAAR"),
    ];

    public static TagFields Read(TagLib.Riff.InfoTag tag)
    {
        var fields = new TagFields();
        var seen = new HashSet<string>();
        foreach (var (field, id) in Map)
        {
            if (!seen.Add(id)) continue;
            foreach (var v in tag.GetValuesAsStrings(ByteVector.FromString(id, StringType.Latin1)))
            {
                if (!string.IsNullOrEmpty(v)) fields.Add(field, v.TrimEnd('\0'));
            }
        }
        if (!fields.Contains("TRACK"))
        {
            foreach (var v in tag.GetValuesAsStrings(ByteVector.FromString("IPRT", StringType.Latin1))) fields.Add("TRACK", v.TrimEnd('\0'));
        }
        return fields;
    }

    public static void Write(TagLib.Riff.InfoTag tag, TagFields fields)
    {
        var seen = new HashSet<string>();
        foreach (var (field, id) in Map)
        {
            if (!seen.Add(id)) continue;
            var key = ByteVector.FromString(id, StringType.Latin1);
            var values = fields.Get(field);
            if (values.Count == 0) tag.RemoveValue(key);
            else tag.SetValue(key, new string[] { string.Join("; ", values) });
        }
    }
}

/// <summary>Tags reached through TagLib's common properties: ID3v1 and
/// Matroska.</summary>
internal static class GenericCodec
{
    public static TagFields Read(TagLib.Tag tag)
    {
        var fields = new TagFields();
        void Add(string name, string? value)
        {
            if (!string.IsNullOrEmpty(value)) fields.Add(name, value);
        }
        Add("TITLE", tag.Title);
        foreach (var p in tag.Performers ?? []) Add("ARTIST", p);
        Add("ALBUM", tag.Album);
        foreach (var p in tag.AlbumArtists ?? []) Add("ALBUMARTIST", p);
        foreach (var p in tag.Composers ?? []) Add("COMPOSER", p);
        foreach (var g in tag.Genres ?? []) Add("GENRE", g);
        if (tag.Year > 0) Add("YEAR", tag.Year.ToString(CultureInfo.InvariantCulture));
        if (tag.Track > 0) Add("TRACK", tag.TrackCount > 0 ? $"{tag.Track}/{tag.TrackCount}" : tag.Track.ToString(CultureInfo.InvariantCulture));
        if (tag.Disc > 0) Add("DISCNUMBER", tag.DiscCount > 0 ? $"{tag.Disc}/{tag.DiscCount}" : tag.Disc.ToString(CultureInfo.InvariantCulture));
        Add("COMMENT", tag.Comment);
        Add("COPYRIGHT", tag.Copyright);
        Add("CONDUCTOR", tag.Conductor);
        if (tag.BeatsPerMinute > 0) Add("BPM", tag.BeatsPerMinute.ToString(CultureInfo.InvariantCulture));
        Add("UNSYNCEDLYRICS", tag.Lyrics);
        Add("CONTENTGROUP", tag.Grouping);
        Add("SUBTITLE", tag.Subtitle);
        return fields;
    }

    public static void Write(TagLib.Tag tag, TagFields fields)
    {
        static string? N(string s) => string.IsNullOrEmpty(s) ? null : s;
        tag.Title = N(fields.First("TITLE"));
        tag.Performers = [.. fields.Get("ARTIST")];
        tag.Album = N(fields.First("ALBUM"));
        try
        {
            tag.AlbumArtists = [.. fields.Get("ALBUMARTIST")];
            tag.Composers = [.. fields.Get("COMPOSER")];
            tag.Copyright = N(fields.First("COPYRIGHT"));
            tag.Conductor = N(fields.First("CONDUCTOR"));
            tag.Lyrics = N(fields.First("UNSYNCEDLYRICS"));
            tag.Grouping = N(fields.First("CONTENTGROUP"));
            tag.Subtitle = N(fields.First("SUBTITLE"));
            tag.BeatsPerMinute = uint.TryParse(fields.First("BPM"), out var bpm) ? bpm : 0;
            var (disc, discs) = Mp4Codec.SplitNumber(fields.First("DISCNUMBER"));
            tag.Disc = disc;
            tag.DiscCount = discs;
        }
        catch (NotSupportedException)
        {
            // ID3v1 has no room for these; it simply does not keep them.
        }
        tag.Genres = [.. fields.Get("GENRE")];
        var year = fields.First("YEAR");
        tag.Year = year.Length >= 4 && uint.TryParse(year[..4], out var y) ? y : 0;
        var (track, tracks) = Mp4Codec.SplitNumber(fields.First("TRACK"));
        tag.Track = track;
        tag.TrackCount = tracks;
        tag.Comment = N(fields.First("COMMENT"));
    }
}
