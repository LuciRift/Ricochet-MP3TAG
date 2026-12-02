using Ricochet.Mp3Tag.Core.Model;
using TagLib;
using TagLib.Id3v2;
using Id3Tag = TagLib.Id3v2.Tag;

namespace Ricochet.Mp3Tag.Core.Tags;

/// <summary>
/// ID3v2 frames to and from field names.
/// </summary>
/// <remarks>
/// Only the frames this mapping knows are read into fields and replaced on
/// write. Everything else (PRIV, GEOB, RVA2, chapters...) is left exactly as
/// it was, and counted for <c>%_id3v2_unknown_frames%</c>.
/// </remarks>
internal static class Id3v2Codec
{
    /// <summary>Text frames, field name to frame id. YEAR and ORIGYEAR are
    /// handled separately because their frame depends on the version.</summary>
    public static readonly (string Field, string Frame)[] TextFrames =
    [
        ("TITLE", "TIT2"), ("ARTIST", "TPE1"), ("ALBUM", "TALB"), ("ALBUMARTIST", "TPE2"),
        ("TRACK", "TRCK"), ("DISCNUMBER", "TPOS"), ("GENRE", "TCON"), ("COMPOSER", "TCOM"),
        ("BPM", "TBPM"), ("COPYRIGHT", "TCOP"), ("ENCODEDBY", "TENC"), ("LYRICIST", "TEXT"),
        ("ORIGARTIST", "TOPE"), ("ORIGALBUM", "TOAL"), ("ORIGFILENAME", "TOFN"), ("ORIGLYRICIST", "TOLY"),
        ("PUBLISHER", "TPUB"), ("CONDUCTOR", "TPE3"), ("MIXARTIST", "TPE4"), ("SUBTITLE", "TIT3"),
        ("CONTENTGROUP", "TIT1"), ("MEDIATYPE", "TMED"), ("ISRC", "TSRC"), ("LANGUAGE", "TLAN"),
        ("ENCODERSETTINGS", "TSSE"), ("ALBUMSORT", "TSOA"), ("TITLESORT", "TSOT"), ("ARTISTSORT", "TSOP"),
        ("ALBUMARTISTSORT", "TSO2"), ("COMPOSERSORT", "TSOC"), ("COMPILATION", "TCMP"), ("LENGTH", "TLEN"),
        ("INITIALKEY", "TKEY"), ("FILETYPE", "TFLT"), ("RADIOSTATION", "TRSN"), ("RADIOSTATIONOWNER", "TRSO"),
        ("PLAYLISTDELAY", "TDLY"), ("ENCODINGTIME", "TDEN"), ("RELEASETIME", "TDRL"), ("TAGGINGTIME", "TDTG"),
        ("MOOD", "TMOO"), ("PRODUCEDNOTICE", "TPRO"), ("SETSUBTITLE", "TSST"), ("MOVEMENTNAME", "MVNM"),
        ("MOVEMENT", "MVIN"), ("GROUPING", "GRP1"), ("INVOLVEDPEOPLE", "TIPL"), ("MUSICIANCREDITS", "TMCL"),
        ("NETRADIOSTATION", "TRSN"),
    ];

    public static readonly (string Field, string Frame)[] UrlFrames =
    [
        ("WWWARTIST", "WOAR"), ("WWWCOMMERCIALINFO", "WCOM"), ("WWWCOPYRIGHT", "WCOP"),
        ("WWWAUDIOFILE", "WOAF"), ("WWWAUDIOSOURCE", "WOAS"), ("WWWRADIOPAGE", "WORS"),
        ("WWWPAYMENT", "WPAY"), ("WWWPUBLISHER", "WPUB"),
    ];

    /// <summary>TXXX descriptions written with their customary spelling,
    /// because some players compare them case-sensitively.</summary>
    private static readonly Dictionary<string, string> CanonicalTxxx = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MUSICBRAINZ ALBUM ID"] = "MusicBrainz Album Id",
        ["MUSICBRAINZ ARTIST ID"] = "MusicBrainz Artist Id",
        ["MUSICBRAINZ ALBUM ARTIST ID"] = "MusicBrainz Album Artist Id",
        ["MUSICBRAINZ RELEASE GROUP ID"] = "MusicBrainz Release Group Id",
        ["MUSICBRAINZ RELEASE TRACK ID"] = "MusicBrainz Release Track Id",
        ["MUSICBRAINZ ALBUM TYPE"] = "MusicBrainz Album Type",
        ["MUSICBRAINZ ALBUM STATUS"] = "MusicBrainz Album Status",
        ["MUSICBRAINZ ALBUM RELEASE COUNTRY"] = "MusicBrainz Album Release Country",
        ["MUSICBRAINZ WORK ID"] = "MusicBrainz Work Id",
        ["MUSICBRAINZ DISC ID"] = "MusicBrainz Disc Id",
        ["ACOUSTID ID"] = "Acoustid Id",
        ["ACOUSTID FINGERPRINT"] = "Acoustid Fingerprint",
        ["REPLAYGAIN_TRACK_GAIN"] = "replaygain_track_gain",
        ["REPLAYGAIN_TRACK_PEAK"] = "replaygain_track_peak",
        ["REPLAYGAIN_ALBUM_GAIN"] = "replaygain_album_gain",
        ["REPLAYGAIN_ALBUM_PEAK"] = "replaygain_album_peak",
        ["DISCOGS_RELEASE_ID"] = "DISCOGS_RELEASE_ID",
    };

    /// <summary>COMM descriptions that stay comments rather than becoming
    /// user text frames.</summary>
    private static readonly HashSet<string> CommentDescriptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "iTunNORM", "iTunSMPB", "iTunPGAP", "iTunes_CDDB_IDs", "iTunes_CDDB_1", "iTunes_CDDB_TrackNumber", "Songs-DB_Custom1",
    };

    private const string MbOwner = "http://musicbrainz.org";

    private static readonly HashSet<string> MappedFrames = new(
        TextFrames.Select(t => t.Frame)
            .Concat(UrlFrames.Select(u => u.Frame))
            .Concat(["TYER", "TDRC", "TDAT", "TIME", "TORY", "TDOR", "TXXX", "WXXX", "COMM", "USLT", "POPM", "APIC", "PCNT"]),
        StringComparer.Ordinal);

    public static TagFields Read(Id3Tag tag, out int unknownFrames)
    {
        var fields = new TagFields();
        unknownFrames = 0;
        var frameToField = TextFrames.GroupBy(t => t.Frame).ToDictionary(g => g.Key, g => g.First().Field);
        var urlToField = UrlFrames.ToDictionary(u => u.Frame, u => u.Field);
        string? tdat = null;

        foreach (var frame in tag.GetFrames())
        {
            var id = frame.FrameId.ToString();
            switch (frame)
            {
                case UserTextInformationFrame user:
                    if (!string.IsNullOrEmpty(user.Description))
                    {
                        foreach (var v in user.Text) fields.Add(user.Description, v);
                    }
                    break;
                case TextInformationFrame text when id is "TYER" or "TDRC":
                    foreach (var v in text.Text) fields.Add("YEAR", v);
                    break;
                case TextInformationFrame text when id == "TDAT":
                    tdat = text.Text.FirstOrDefault();
                    break;
                case TextInformationFrame text when id is "TORY" or "TDOR":
                    foreach (var v in text.Text) fields.Add("ORIGYEAR", v);
                    break;
                case TextInformationFrame text when id == "TIME":
                    break;
                case TextInformationFrame text when frameToField.TryGetValue(id, out var name):
                    foreach (var v in SplitGenres(id, text.Text)) fields.Add(name, v);
                    break;
                case CommentsFrame comment:
                    var key = string.IsNullOrEmpty(comment.Description) ? "COMMENT" : comment.Description;
                    if (!string.IsNullOrEmpty(comment.Description) && !CommentDescriptions.Contains(comment.Description))
                    {
                        key = "COMMENT " + comment.Description;
                    }
                    fields.Add(key, comment.Text);
                    break;
                case UnsynchronisedLyricsFrame lyrics:
                    fields.Add("UNSYNCEDLYRICS", lyrics.Text);
                    break;
                case UserUrlLinkFrame wxxx:
                    var urlName = string.IsNullOrEmpty(wxxx.Description) ? "WWW" : "WWW " + wxxx.Description;
                    foreach (var v in wxxx.Text) fields.Add(urlName, v);
                    break;
                case UrlLinkFrame url when urlToField.TryGetValue(id, out var urlField):
                    foreach (var v in url.Text) fields.Add(urlField, v);
                    break;
                case PopularimeterFrame popm:
                    fields.Add(string.IsNullOrEmpty(popm.User) ? "RATING" : "RATING " + popm.User, popm.Rating.ToString());
                    break;
                case UniqueFileIdentifierFrame ufid when ufid.Owner == MbOwner:
                    fields.Add("MUSICBRAINZ_TRACKID", System.Text.Encoding.ASCII.GetString(ufid.Identifier.Data));
                    break;
                case AttachmentFrame:
                    break;
                default:
                    if (!MappedFrames.Contains(id)) unknownFrames++;
                    break;
            }
        }

        // ID3v2.3 splits the date: TYER holds the year, TDAT the DDMM.
        if (tdat is { Length: 4 } && fields.First("YEAR") is { Length: 4 } year)
        {
            fields.Set("YEAR", $"{year}-{tdat[2..4]}-{tdat[..2]}");
        }
        return fields;
    }

    /// <summary>ID3v2.3 genres can be "(17)Rock" or "(17)"; ID3v2.4 lists
    /// them as separate strings, sometimes as bare numbers.</summary>
    private static IEnumerable<string> SplitGenres(string id, string[] values)
    {
        if (id != "TCON")
        {
            foreach (var v in values) yield return v;
            yield break;
        }
        foreach (var raw in values)
        {
            var v = raw;
            if (v.StartsWith('(') && v.IndexOf(')') is var close and > 1)
            {
                var number = v[1..close];
                var rest = v[(close + 1)..];
                if (rest.Length > 0)
                {
                    yield return rest;
                    continue;
                }
                v = number;
            }
            if (byte.TryParse(v, out var index) && Genres.Name(index) is { } name) yield return name;
            else if (v == "RX") yield return "Remix";
            else if (v == "CR") yield return "Cover";
            else yield return v;
        }
    }

    public static void Write(Id3Tag tag, TagFields fields, int version)
    {
        // Clear every frame this mapping owns, then add from the fields.
        foreach (var frame in tag.GetFrames().ToList())
        {
            var id = frame.FrameId.ToString();
            if (frame is AttachmentFrame) continue;
            if (frame is UniqueFileIdentifierFrame u && u.Owner != MbOwner) continue;
            if (frame is UniqueFileIdentifierFrame || MappedFrames.Contains(id) || TextFrames.Any(t => t.Frame == id))
            {
                tag.RemoveFrame(frame);
            }
        }

        var handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (field, frameId) in TextFrames)
        {
            if (!handled.Add(field)) continue;
            var values = fields.Get(field);
            if (values.Count == 0) continue;
            var frame = new TextInformationFrame(ByteVector.FromString(frameId, StringType.Latin1), Id3Tag.DefaultEncoding)
            {
                Text = version >= 4 ? [.. values] : [string.Join("/", values)],
            };
            if (field == "GENRE" && version < 4) frame.Text = [string.Join("/", values)];
            tag.AddFrame(frame);
        }

        WriteDate(tag, fields.Get("YEAR"), version >= 4 ? "TDRC" : "TYER", version);
        handled.Add("YEAR");
        WriteDate(tag, fields.Get("ORIGYEAR"), version >= 4 ? "TDOR" : "TORY", version);
        handled.Add("ORIGYEAR");

        foreach (var (field, frameId) in UrlFrames)
        {
            handled.Add(field);
            foreach (var v in fields.Get(field).Take(1))
            {
                var frame = new UrlLinkFrame(ByteVector.FromString(frameId, StringType.Latin1)) { Text = [v] };
                tag.AddFrame(frame);
            }
        }

        foreach (var name in fields.Names.ToList())
        {
            if (handled.Contains(name)) continue;
            var values = fields.Get(name);
            if (name == "COMMENT" || name.StartsWith("COMMENT ", StringComparison.Ordinal))
            {
                var description = name == "COMMENT" ? string.Empty : name[8..];
                tag.AddFrame(new CommentsFrame(description, "eng", Id3Tag.DefaultEncoding) { Text = string.Join(TagFields.Separator, values) });
            }
            else if (CommentDescriptions.Contains(name))
            {
                var description = CommentDescriptions.First(d => d.Equals(name, StringComparison.OrdinalIgnoreCase));
                tag.AddFrame(new CommentsFrame(description, "eng", Id3Tag.DefaultEncoding) { Text = values[0] });
            }
            else if (name == "UNSYNCEDLYRICS")
            {
                tag.AddFrame(new UnsynchronisedLyricsFrame(string.Empty, "eng", Id3Tag.DefaultEncoding) { Text = values[0] });
            }
            else if (name == "WWW" || name.StartsWith("WWW ", StringComparison.Ordinal))
            {
                var frame = new UserUrlLinkFrame(name == "WWW" ? string.Empty : name[4..]) { Text = [values[0]] };
                tag.AddFrame(frame);
            }
            else if (name == "RATING" || name.StartsWith("RATING ", StringComparison.Ordinal))
            {
                if (byte.TryParse(values[0], out var rating))
                {
                    var popm = new PopularimeterFrame(name == "RATING" ? string.Empty : name[7..]) { Rating = rating };
                    tag.AddFrame(popm);
                }
            }
            else if (name == "MUSICBRAINZ_TRACKID")
            {
                tag.AddFrame(new UniqueFileIdentifierFrame(MbOwner, ByteVector.FromString(values[0], StringType.Latin1)));
            }
            else
            {
                var description = CanonicalTxxx.TryGetValue(name, out var canonical) ? canonical : name;
                var frame = new UserTextInformationFrame(description, Id3Tag.DefaultEncoding) { Text = [.. values] };
                if (version < 4 && values.Count > 1) frame.Text = [string.Join("/", values)];
                tag.AddFrame(frame);
            }
        }
    }

    private static void WriteDate(Id3Tag tag, IReadOnlyList<string> values, string frameId, int version)
    {
        if (values.Count == 0) return;
        var value = values[0];
        if (version < 4 && frameId == "TYER" && value.Length >= 10 && value[4] == '-' && value[7] == '-')
        {
            // 2.3 keeps only the year in TYER; the day and month go to TDAT.
            tag.AddFrame(new TextInformationFrame("TYER", Id3Tag.DefaultEncoding) { Text = [value[..4]] });
            tag.AddFrame(new TextInformationFrame("TDAT", Id3Tag.DefaultEncoding) { Text = [value[8..10] + value[5..7]] });
            return;
        }
        if (version < 4 && value.Length > 4 && frameId == "TYER") value = value[..4];
        tag.AddFrame(new TextInformationFrame(ByteVector.FromString(frameId, StringType.Latin1), Id3Tag.DefaultEncoding) { Text = [value] });
    }
}
