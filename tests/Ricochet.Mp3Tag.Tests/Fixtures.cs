using System.Text;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace Ricochet.Mp3Tag.Tests;

/// <summary>
/// Real audio files for the tests, made on the spot.
/// </summary>
/// <remarks>
/// A one-second sine WAV is written by hand, then encoded to MP3, M4A (AAC),
/// WMA and FLAC with the encoders Windows ships, so every fixture is a file
/// a real player would open. AIFF and True Audio are simple enough to write
/// directly. Everything is made once per test run in a temp folder; each
/// test copies what it needs, so tests never share a file.
/// </remarks>
public static class Fixtures
{
    private static readonly Lazy<string> Folder = new(Build);

    public static string Source(string extension) => Path.Combine(Folder.Value, "source." + extension);

    /// <summary>A private copy of a fixture in its own folder.</summary>
    public static string Copy(string extension, string? name = null)
    {
        var dir = NewFolder();
        var path = Path.Combine(dir, (name ?? "track") + "." + extension);
        File.Copy(Source(extension), path);
        return path;
    }

    public static string NewFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ricochet-tests", Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static IEnumerable<string> Available => Directory.EnumerateFiles(Folder.Value, "source.*").Select(p => Path.GetExtension(p).TrimStart('.'));

    private static string Build()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ricochet-tests", "fixtures-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        var wav = Path.Combine(dir, "source.wav");
        File.WriteAllBytes(wav, Wav(44100, 2, 16, 1.0));
        File.WriteAllBytes(Path.Combine(dir, "source.aiff"), Aiff(44100, 2, 16, 1.0));
        File.WriteAllBytes(Path.Combine(dir, "source.tta"), Tta(44100, 2, 16, 1.0));

        Encode(wav, Path.Combine(dir, "source.mp3"), MediaEncodingProfile.CreateMp3(AudioEncodingQuality.Medium));
        Encode(wav, Path.Combine(dir, "source.m4a"), MediaEncodingProfile.CreateM4a(AudioEncodingQuality.Medium));
        Encode(wav, Path.Combine(dir, "source.wma"), MediaEncodingProfile.CreateWma(AudioEncodingQuality.Medium));
        Encode(wav, Path.Combine(dir, "source.flac"), MediaEncodingProfile.CreateFlac(AudioEncodingQuality.Medium));
        return dir;
    }

    private static void Encode(string source, string target, MediaEncodingProfile profile)
    {
        try
        {
            Task.Run(async () =>
            {
                var input = await StorageFile.GetFileFromPathAsync(source);
                var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(target)!);
                var output = await folder.CreateFileAsync(Path.GetFileName(target), CreationCollisionOption.ReplaceExisting);
                var transcoder = new MediaTranscoder();
                var prepared = await transcoder.PrepareFileTranscodeAsync(input, output, profile);
                if (!prepared.CanTranscode) throw new InvalidOperationException(prepared.FailureReason.ToString());
                await prepared.TranscodeAsync();
            }).GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // An encoder missing from this Windows edition skips that format.
            if (File.Exists(target)) File.Delete(target);
        }
    }

    private static short[] Sine(int rate, int channels, double seconds)
    {
        var frames = (int)(rate * seconds);
        var samples = new short[frames * channels];
        for (var i = 0; i < frames; i++)
        {
            var v = (short)(Math.Sin(2 * Math.PI * 440 * i / rate) * 8000);
            for (var c = 0; c < channels; c++) samples[i * channels + c] = v;
        }
        return samples;
    }

    public static byte[] Wav(int rate, int channels, int bits, double seconds)
    {
        var samples = Sine(rate, channels, seconds);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        var dataBytes = samples.Length * 2;
        w.Write("RIFF"u8);
        w.Write(36 + dataBytes);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)channels);
        w.Write(rate);
        w.Write(rate * channels * bits / 8);
        w.Write((short)(channels * bits / 8));
        w.Write((short)bits);
        w.Write("data"u8);
        w.Write(dataBytes);
        foreach (var s in samples) w.Write(s);
        return ms.ToArray();
    }

    private static byte[] Aiff(int rate, int channels, int bits, double seconds)
    {
        var samples = Sine(rate, channels, seconds);
        using var ms = new MemoryStream();
        void Be32(int v) => ms.Write([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);
        void Be16(int v) => ms.Write([(byte)(v >> 8), (byte)v]);
        var frames = samples.Length / channels;
        var ssnd = 8 + samples.Length * 2;
        ms.Write("FORM"u8);
        Be32(4 + 8 + 18 + 8 + ssnd);
        ms.Write("AIFF"u8);
        ms.Write("COMM"u8);
        Be32(18);
        Be16(channels);
        Be32(frames);
        Be16(bits);
        ms.Write(Extended(rate));
        ms.Write("SSND"u8);
        Be32(ssnd);
        Be32(0);
        Be32(0);
        foreach (var s in samples) Be16(s);
        return ms.ToArray();
    }

    /// <summary>An 80-bit IEEE extended float, which AIFF uses for the sample rate.</summary>
    private static byte[] Extended(double value)
    {
        var exponent = (int)Math.Floor(Math.Log2(value));
        var mantissa = (ulong)(value / Math.Pow(2, exponent) * (1UL << 63));
        var e = (ushort)(exponent + 16383);
        var bytes = new byte[10];
        bytes[0] = (byte)(e >> 8);
        bytes[1] = (byte)e;
        for (var i = 0; i < 8; i++) bytes[2 + i] = (byte)(mantissa >> (56 - i * 8));
        return bytes;
    }

    private static byte[] Tta(int rate, int channels, int bits, double seconds)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("TTA1"u8);
        w.Write((short)1);
        w.Write((short)channels);
        w.Write((short)bits);
        w.Write(rate);
        w.Write((int)(rate * seconds));
        w.Write(0); // header CRC; not checked by readers of tags
        w.Write(new byte[4096]);
        return ms.ToArray();
    }

    public static string Text(string content)
    {
        var path = Path.Combine(NewFolder(), "lines.txt");
        File.WriteAllText(path, content, Encoding.UTF8);
        return path;
    }
}
