using TagLib;

namespace Ricochet.Mp3Tag.Core.Tags;

/// <summary>
/// File types TagLib# does not know, taught to it at start-up.
/// </summary>
/// <remarks>
/// TAK, OptimFROG and True Audio are raw audio streams with an APEv2 and/or
/// ID3v1 tag appended (and, for TTA, an ID3v2 tag in front): exactly what
/// TagLib's <see cref="TagLib.NonContainer.File"/> handles, so each needs
/// only its stream properties. Speex is an Ogg codec TagLib# has no provider
/// for; its second packet is a plain Vorbis comment.
/// </remarks>
public static class ExtraFormats
{
    private static int _registered;

    public static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 1) return;
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        FileTypes.Register(typeof(TrueAudioFile));
        FileTypes.Register(typeof(TakFile));
        FileTypes.Register(typeof(OptimFrogFile));
        TagLib.Ogg.Codec.AddCodecProvider(packet =>
            packet.Count >= 8 && packet.Mid(0, 8) == "Speex   " ? new SpeexCodec() : null);
    }
}

/// <summary>A raw stream with ID3v2 in front and APEv2/ID3v1 behind.</summary>
public abstract class AppendedTagFile : TagLib.NonContainer.File
{
    protected AppendedTagFile(string path, ReadStyle style) : base(path, style)
    {
    }

    protected AppendedTagFile(IFileAbstraction abstraction, ReadStyle style) : base(abstraction, style)
    {
    }

    public override TagLib.Tag? GetTag(TagTypes type, bool create)
    {
        var tag = ((TagLib.NonContainer.Tag)Tag).GetTag(type);
        if (tag is not null || !create) return tag;
        return type switch
        {
            TagTypes.Id3v1 or TagTypes.Ape => EndTag.AddTag(type, Tag),
            TagTypes.Id3v2 => StartTag.AddTag(type, Tag),
            _ => null,
        };
    }
}

[SupportedMimeType("taglib/tta", "tta")]
[SupportedMimeType("audio/x-tta")]
public sealed class TrueAudioFile : AppendedTagFile
{
    public TrueAudioFile(string path, ReadStyle style) : base(path, style)
    {
    }

    public TrueAudioFile(IFileAbstraction abstraction, ReadStyle style) : base(abstraction, style)
    {
    }

    protected override Properties ReadProperties(long start, long end, ReadStyle propertiesStyle)
    {
        Seek(start);
        var header = ReadBlock(22);
        if (header.Count < 22 || header.Mid(0, 4) != "TTA1") return new Properties(TimeSpan.Zero, new TtaCodec(0, 0, 0, 0, end - start));
        var channels = header.Mid(6, 2).ToUShort(false);
        var bits = header.Mid(8, 2).ToUShort(false);
        var rate = header.Mid(10, 4).ToUInt(false);
        var samples = header.Mid(14, 4).ToUInt(false);
        var codec = new TtaCodec(channels, bits, (int)rate, samples, end - start);
        return new Properties(codec.Duration, codec);
    }
}

[SupportedMimeType("taglib/tak", "tak")]
[SupportedMimeType("audio/x-tak")]
public sealed class TakFile : AppendedTagFile
{
    public TakFile(string path, ReadStyle style) : base(path, style)
    {
    }

    public TakFile(IFileAbstraction abstraction, ReadStyle style) : base(abstraction, style)
    {
    }

    protected override Properties ReadProperties(long start, long end, ReadStyle propertiesStyle) =>
        new(TimeSpan.Zero, new TtaCodec(0, 0, 0, 0, end - start, "TAK"));
}

[SupportedMimeType("taglib/ofr", "ofr")]
[SupportedMimeType("taglib/ofs", "ofs")]
[SupportedMimeType("audio/x-ofr")]
public sealed class OptimFrogFile : AppendedTagFile
{
    public OptimFrogFile(string path, ReadStyle style) : base(path, style)
    {
    }

    public OptimFrogFile(IFileAbstraction abstraction, ReadStyle style) : base(abstraction, style)
    {
    }

    protected override Properties ReadProperties(long start, long end, ReadStyle propertiesStyle) =>
        new(TimeSpan.Zero, new TtaCodec(0, 0, 0, 0, end - start, "OptimFROG"));
}

/// <summary>Stream properties for the raw formats above.</summary>
internal sealed class TtaCodec : IAudioCodec, ILosslessAudioCodec
{
    private readonly string _name;

    public TtaCodec(int channels, int bits, int rate, uint samples, long streamLength, string name = "True Audio")
    {
        AudioChannels = channels;
        BitsPerSample = bits;
        AudioSampleRate = rate;
        _name = name;
        Duration = rate > 0 ? TimeSpan.FromSeconds((double)samples / rate) : TimeSpan.Zero;
        AudioBitrate = Duration.TotalSeconds > 0 ? (int)(streamLength * 8 / Duration.TotalSeconds / 1000) : 0;
    }

    public int AudioBitrate { get; }
    public int AudioSampleRate { get; }
    public int AudioChannels { get; }
    public int BitsPerSample { get; }
    public TimeSpan Duration { get; }
    public MediaTypes MediaTypes => MediaTypes.Audio;
    public string Description => _name;
}

/// <summary>An Ogg Speex stream: header, then a Vorbis comment packet.</summary>
internal sealed class SpeexCodec : TagLib.Ogg.Codec, IAudioCodec
{
    private ByteVector? _comment;

    public override string Description => "Speex";

    public override MediaTypes MediaTypes => MediaTypes.Audio;

    public override ByteVector? CommentData => _comment;

    public int AudioBitrate { get; private set; }

    public int AudioSampleRate { get; private set; }

    public int AudioChannels { get; private set; }

    public override bool ReadPacket(ByteVector packet, int index)
    {
        if (index == 0)
        {
            if (packet.Count >= 52)
            {
                AudioSampleRate = (int)packet.Mid(36, 4).ToUInt(false);
                AudioChannels = (int)packet.Mid(48, 4).ToUInt(false);
                var bitrate = (int)packet.Mid(52 < packet.Count ? 52 : 48, 4).ToUInt(false);
                AudioBitrate = bitrate > 0 && bitrate < 1_000_000 ? bitrate / 1000 : 0;
            }
            return false;
        }
        if (index == 1)
        {
            _comment = packet;
            return true;
        }
        return true;
    }

    public override TimeSpan GetDuration(long firstGranularPosition, long lastGranularPosition) =>
        AudioSampleRate > 0 ? TimeSpan.FromSeconds((double)(lastGranularPosition - firstGranularPosition) / AudioSampleRate) : TimeSpan.Zero;

    public override void SetCommentPacket(ByteVectorCollection packets, TagLib.Ogg.XiphComment comment)
    {
        var data = comment.Render(false);
        if (packets.Count > 1) packets[1] = data;
        else packets.Add(data);
    }
}
