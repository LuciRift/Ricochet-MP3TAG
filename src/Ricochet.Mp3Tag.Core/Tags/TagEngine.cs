using Ricochet.Mp3Tag.Core.Model;
using TagLib;
using File = TagLib.File;

namespace Ricochet.Mp3Tag.Core.Tags;

/// <summary>
/// Reads and writes tags with TagLib#, through the field mappings in
/// <see cref="Id3v2Codec"/> and <see cref="Codecs"/>.
/// </summary>
public sealed class TagEngine
{
    private static readonly object Id3Defaults = new();

    public TagEngine(TagOptions options)
    {
        Options = options;
        ExtraFormats.Register();
    }

    public TagOptions Options { get; set; }

    /// <summary>Reads a file. Never throws: a file that cannot be read comes
    /// back with <see cref="AudioFile.Error"/> set and empty fields.</summary>
    public AudioFile Read(string path)
    {
        var file = new AudioFile(path);
        Refresh(file);
        return file;
    }

    /// <summary>Re-reads a file in place, discarding unsaved changes.</summary>
    public void Refresh(AudioFile file)
    {
        file.Error = null;
        file.IsDirty = false;
        try
        {
            var info = new FileInfo(file.Path);
            file.Size = info.Length;
            file.Created = info.CreationTime;
            file.Modified = info.LastWriteTime;
            using var tf = File.Create(file.Path, ReadStyle.Average);
            ReadInto(file, tf);
            file.Saved = file.Snapshot();
        }
        catch (Exception error)
        {
            file.Fields = new TagFields();
            file.Covers = [];
            file.Error = error is UnsupportedFormatException ? "Unsupported format" : error is CorruptFileException ? "Corrupt file: " + error.Message : error.Message;
        }
    }

    private void ReadInto(AudioFile file, File tf)
    {
        var family = Formats.Family(file.Path);
        var present = new List<string>();
        var onDisk = tf.TagTypesOnDisk;
        var id3v2 = tf.GetTag(TagTypes.Id3v2) as TagLib.Id3v2.Tag;

        if (onDisk.HasFlag(TagTypes.Id3v1)) present.Add("ID3v1");
        if (id3v2 is not null && onDisk.HasFlag(TagTypes.Id3v2)) present.Add("ID3v2." + id3v2.Version);
        if (onDisk.HasFlag(TagTypes.Ape)) present.Add("APEv2");
        if (onDisk.HasFlag(TagTypes.Xiph)) present.Add("Vorbis Comments");
        if (onDisk.HasFlag(TagTypes.Apple)) present.Add("MP4");
        if (onDisk.HasFlag(TagTypes.Asf)) present.Add("WMA");
        if (onDisk.HasFlag(TagTypes.RiffInfo)) present.Add("RIFF INFO");
        if (onDisk.HasFlag(TagTypes.Matroska)) present.Add("Matroska");
        file.TagTypes = string.Join(" ", present);

        TagFields fields = new();
        IPicture[] pictures = [];
        var read = string.Empty;
        var unknown = 0;

        switch (family)
        {
            case FormatFamily.Mpeg:
                foreach (var kind in Options.MpegReadOrder.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (kind == "ID3v2" && id3v2 is not null && onDisk.HasFlag(TagTypes.Id3v2))
                    {
                        fields = Id3v2Codec.Read(id3v2, out unknown);
                        pictures = id3v2.Pictures;
                        read = "ID3v2." + id3v2.Version;
                        break;
                    }
                    if (kind == "APE" && onDisk.HasFlag(TagTypes.Ape) && tf.GetTag(TagTypes.Ape) is TagLib.Ape.Tag ape)
                    {
                        fields = ApeCodec.Read(ape);
                        pictures = ape.Pictures;
                        read = "APEv2";
                        break;
                    }
                    if (kind == "ID3v1" && onDisk.HasFlag(TagTypes.Id3v1) && tf.GetTag(TagTypes.Id3v1) is { } v1)
                    {
                        fields = GenericCodec.Read(v1);
                        read = "ID3v1";
                        break;
                    }
                }
                break;

            case FormatFamily.ApeLike:
                if (onDisk.HasFlag(TagTypes.Ape) && tf.GetTag(TagTypes.Ape) is TagLib.Ape.Tag apeTag)
                {
                    fields = ApeCodec.Read(apeTag);
                    pictures = apeTag.Pictures;
                    read = "APEv2";
                }
                else if (id3v2 is not null && onDisk.HasFlag(TagTypes.Id3v2))
                {
                    fields = Id3v2Codec.Read(id3v2, out unknown);
                    pictures = id3v2.Pictures;
                    read = "ID3v2." + id3v2.Version;
                }
                else if (onDisk.HasFlag(TagTypes.Id3v1) && tf.GetTag(TagTypes.Id3v1) is { } v1)
                {
                    fields = GenericCodec.Read(v1);
                    read = "ID3v1";
                }
                break;

            case FormatFamily.Flac:
            case FormatFamily.Ogg:
                if (tf.GetTag(TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
                {
                    fields = XiphCodec.Read(xiph);
                    read = "Vorbis Comments";
                }
                pictures = family == FormatFamily.Flac ? tf.Tag.Pictures : (tf.GetTag(TagTypes.Xiph) as TagLib.Ogg.XiphComment)?.Pictures ?? [];
                break;

            case FormatFamily.Mp4:
                if (tf.GetTag(TagTypes.Apple) is TagLib.Mpeg4.AppleTag apple)
                {
                    fields = Mp4Codec.Read(apple);
                    pictures = apple.Pictures;
                    read = "MP4";
                }
                break;

            case FormatFamily.Asf:
                if (tf.GetTag(TagTypes.Asf) is TagLib.Asf.Tag asf)
                {
                    fields = AsfCodec.Read(asf);
                    pictures = asf.Pictures;
                    read = "WMA";
                }
                break;

            case FormatFamily.Wav:
                if (id3v2 is not null && onDisk.HasFlag(TagTypes.Id3v2))
                {
                    fields = Id3v2Codec.Read(id3v2, out unknown);
                    pictures = id3v2.Pictures;
                    read = "ID3v2." + id3v2.Version;
                }
                else if (tf.GetTag(TagTypes.RiffInfo) is TagLib.Riff.InfoTag info)
                {
                    fields = RiffInfoCodec.Read(info);
                    read = "RIFF INFO";
                }
                break;

            case FormatFamily.Aiff:
            case FormatFamily.Dsf:
                if (id3v2 is not null)
                {
                    fields = Id3v2Codec.Read(id3v2, out unknown);
                    pictures = id3v2.Pictures;
                    read = "ID3v2." + id3v2.Version;
                }
                break;

            case FormatFamily.Matroska:
                fields = GenericCodec.Read(tf.Tag);
                pictures = tf.Tag.Pictures;
                read = "Matroska";
                break;
        }

        file.Fields = fields;
        file.TagRead = read;
        file.Covers = pictures.Select(ToCover).ToList();
        file.Id3v2UnknownFrames = unknown;
        file.Id3v2Encoding = id3v2 is null ? string.Empty : DescribeEncoding(id3v2);
        file.TagSizePrepended = Math.Max(0, tf.InvariantStartPosition);
        file.TagSizeAppended = Math.Max(0, tf.Length - tf.InvariantEndPosition);
        if (family is not (FormatFamily.Mpeg or FormatFamily.ApeLike))
        {
            file.TagSizePrepended = 0;
            file.TagSizeAppended = 0;
        }
        file.TagSize = file.TagSizePrepended + file.TagSizeAppended;
        file.Info = ReadInfo(tf);
    }

    private static string DescribeEncoding(TagLib.Id3v2.Tag tag)
    {
        var frame = tag.GetFrames<TagLib.Id3v2.TextInformationFrame>().FirstOrDefault();
        return frame?.TextEncoding switch
        {
            StringType.Latin1 => "ISO-8859-1",
            StringType.UTF16 => "UTF-16",
            StringType.UTF16BE => "UTF-16BE",
            StringType.UTF16LE => "UTF-16LE",
            StringType.UTF8 => "UTF-8",
            _ => string.Empty,
        };
    }

    private static AudioInfo ReadInfo(File tf)
    {
        var p = tf.Properties;
        if (p is null) return new AudioInfo();
        var audio = p.Codecs.OfType<IAudioCodec>().FirstOrDefault();
        var video = p.Codecs.OfType<IVideoCodec>().FirstOrDefault();
        var mode = string.Empty;
        var vbr = false;
        if (audio is TagLib.Mpeg.AudioHeader header)
        {
            mode = header.ChannelMode switch
            {
                TagLib.Mpeg.ChannelMode.Stereo => "Stereo",
                TagLib.Mpeg.ChannelMode.JointStereo => "Joint Stereo",
                TagLib.Mpeg.ChannelMode.DualChannel => "Dual Channel",
                TagLib.Mpeg.ChannelMode.SingleChannel => "Mono",
                _ => string.Empty,
            };
            vbr = header.XingHeader.Present || header.VBRIHeader.Present;
        }
        else if (p.AudioChannels > 0)
        {
            mode = p.AudioChannels switch { 1 => "Mono", 2 => "Stereo", _ => p.AudioChannels + " Channels" };
        }

        var codec = p.Description ?? string.Empty;
        if (tf is TagLib.Mpeg.AudioFile && audio is TagLib.Mpeg.AudioHeader h)
        {
            codec = $"MPEG {(h.Version == TagLib.Mpeg.Version.Version1 ? "1" : h.Version == TagLib.Mpeg.Version.Version2 ? "2" : "2.5")} Layer {h.AudioLayer}";
        }

        return new AudioInfo
        {
            Duration = p.Duration,
            Bitrate = p.AudioBitrate,
            SampleRate = p.AudioSampleRate,
            Channels = p.AudioChannels,
            BitsPerSample = p.BitsPerSample,
            Codec = codec,
            Mode = mode,
            Vbr = vbr,
            VideoWidth = p.VideoWidth,
            VideoHeight = p.VideoHeight,
            VideoCodec = video?.Description ?? string.Empty,
        };
    }

    private static CoverArt ToCover(IPicture picture) =>
        new(picture.Data.Data, picture.MimeType ?? string.Empty, (CoverType)(int)picture.Type, picture.Description ?? string.Empty);

    private static IPicture[] ToPictures(IEnumerable<CoverArt> covers) =>
        covers.Select(c => (IPicture)new Picture(new ByteVector(c.Data))
        {
            MimeType = c.MimeType,
            Type = (PictureType)(int)c.Type,
            Description = c.Description,
        }).ToArray();

    /// <summary>Writes a file's fields and covers. Throws on failure.</summary>
    public void Write(AudioFile file)
    {
        var keep = Options.KeepFileTimestamp ? (DateTime?)System.IO.File.GetLastWriteTime(file.Path) : null;
        lock (Id3Defaults)
        {
            TagLib.Id3v2.Tag.DefaultVersion = (byte)Options.Id3v2Version;
            TagLib.Id3v2.Tag.ForceDefaultVersion = true;
            TagLib.Id3v2.Tag.DefaultEncoding = Options.Id3v2Latin1 ? StringType.Latin1
                : Options.Id3v2Version >= 4 && Options.Id3v2Utf8 ? StringType.UTF8 : StringType.UTF16;
            TagLib.Id3v2.Tag.UseNumericGenres = false;

            using var tf = File.Create(file.Path, ReadStyle.Average);
            WriteInto(file, tf);
            tf.Save();
        }
        if (keep is { } time) System.IO.File.SetLastWriteTime(file.Path, time);
        var info = new FileInfo(file.Path);
        file.Size = info.Length;
        file.Modified = info.LastWriteTime;
        file.Saved = file.Snapshot();
        file.IsDirty = false;
        file.Error = null;
    }

    private void WriteInto(AudioFile file, File tf)
    {
        var fields = file.Fields;
        var pictures = ToPictures(file.Covers);
        var o = Options;

        void WriteId3v2()
        {
            var tag = (TagLib.Id3v2.Tag)tf.GetTag(TagTypes.Id3v2, true);
            tag.Version = (byte)o.Id3v2Version;
            Id3v2Codec.Write(tag, fields, o.Id3v2Version);
            tag.Pictures = pictures;
        }

        void WriteApe()
        {
            var tag = (TagLib.Ape.Tag)tf.GetTag(TagTypes.Ape, true);
            ApeCodec.Write(tag, fields);
            tag.Pictures = pictures;
        }

        void WriteId3v1() => GenericCodec.Write(tf.GetTag(TagTypes.Id3v1, true), fields);

        switch (Formats.Family(file.Path))
        {
            case FormatFamily.Mpeg:
                if (o.MpegWriteId3v2) WriteId3v2();
                if (o.MpegWriteApe) WriteApe();
                if (o.MpegWriteId3v1) WriteId3v1();
                break;
            case FormatFamily.ApeLike:
                if (o.ApeWriteApe || !o.ApeWriteId3v1) WriteApe();
                if (o.ApeWriteId3v1) WriteId3v1();
                break;
            case FormatFamily.Flac:
                XiphCodec.Write((TagLib.Ogg.XiphComment)tf.GetTag(TagTypes.Xiph, true), fields);
                tf.Tag.Pictures = pictures;
                if (tf.GetTag(TagTypes.Xiph) is TagLib.Ogg.XiphComment flacXiph) flacXiph.RemoveField("METADATA_BLOCK_PICTURE");
                if (o.FlacRemoveId3) tf.RemoveTags(TagTypes.Id3v1 | TagTypes.Id3v2);
                break;
            case FormatFamily.Ogg:
                var xiph = (TagLib.Ogg.XiphComment)tf.GetTag(TagTypes.Xiph, true);
                XiphCodec.Write(xiph, fields);
                xiph.Pictures = pictures;
                break;
            case FormatFamily.Mp4:
                var apple = (TagLib.Mpeg4.AppleTag)tf.GetTag(TagTypes.Apple, true);
                Mp4Codec.Write(apple, fields);
                apple.Pictures = pictures;
                break;
            case FormatFamily.Asf:
                var asf = (TagLib.Asf.Tag)tf.GetTag(TagTypes.Asf, true);
                AsfCodec.Write(asf, fields);
                asf.Pictures = pictures;
                break;
            case FormatFamily.Wav:
                if (o.WavWriteId3v2) WriteId3v2();
                if (o.WavWriteInfo) RiffInfoCodec.Write((TagLib.Riff.InfoTag)tf.GetTag(TagTypes.RiffInfo, true), fields);
                break;
            case FormatFamily.Aiff:
            case FormatFamily.Dsf:
                WriteId3v2();
                break;
            case FormatFamily.Matroska:
                GenericCodec.Write(tf.Tag, fields);
                tf.Tag.Pictures = pictures;
                break;
            default:
                throw new NotSupportedException("This file type cannot be written.");
        }
    }

    /// <summary>Removes the tag types chosen in Options (Ctrl+R).</summary>
    public void RemoveTags(AudioFile file)
    {
        var keep = Options.KeepFileTimestamp ? (DateTime?)System.IO.File.GetLastWriteTime(file.Path) : null;
        lock (Id3Defaults)
        {
            using var tf = File.Create(file.Path, ReadStyle.Average);
            var o = Options;
            var types = Formats.Family(file.Path) switch
            {
                FormatFamily.Mpeg => (o.MpegRemoveId3v1 ? TagTypes.Id3v1 : 0) | (o.MpegRemoveId3v2 ? TagTypes.Id3v2 : 0) | (o.MpegRemoveApe ? TagTypes.Ape : 0),
                FormatFamily.ApeLike => (o.ApeRemoveApe ? TagTypes.Ape : 0) | (o.ApeRemoveId3v1 ? TagTypes.Id3v1 : 0) | (o.ApeRemoveId3v2 ? TagTypes.Id3v2 : 0),
                FormatFamily.Flac => TagTypes.Xiph | TagTypes.FlacMetadata | TagTypes.Id3v1 | TagTypes.Id3v2,
                FormatFamily.Ogg => TagTypes.Xiph,
                FormatFamily.Mp4 => TagTypes.Apple,
                FormatFamily.Asf => TagTypes.Asf,
                FormatFamily.Wav => TagTypes.RiffInfo | TagTypes.Id3v2,
                FormatFamily.Aiff or FormatFamily.Dsf => TagTypes.Id3v2,
                FormatFamily.Matroska => TagTypes.Matroska,
                _ => TagTypes.AllTags,
            };
            if (Formats.Family(file.Path) is FormatFamily.Flac or FormatFamily.Ogg)
            {
                // Removing the Xiph comment entirely is not allowed in Ogg; empty it instead.
                if (tf.GetTag(TagTypes.Xiph) is TagLib.Ogg.XiphComment x)
                {
                    foreach (var key in x.ToList()) x.RemoveField(key);
                }
                if (Formats.Family(file.Path) == FormatFamily.Flac)
                {
                    tf.Tag.Pictures = [];
                    tf.RemoveTags(TagTypes.Id3v1 | TagTypes.Id3v2);
                }
            }
            else
            {
                tf.RemoveTags(types);
            }
            tf.Save();
        }
        if (keep is { } time) System.IO.File.SetLastWriteTime(file.Path, time);
        Refresh(file);
    }
}
