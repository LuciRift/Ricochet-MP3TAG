namespace Ricochet.Mp3Tag.Core.Tags;

/// <summary>Files grouped by the tags they carry.</summary>
public enum FormatFamily
{
    Unknown,
    Mpeg,
    ApeLike,
    Flac,
    Ogg,
    Mp4,
    Asf,
    Wav,
    Aiff,
    Dsf,
    Matroska,
}

public static class Formats
{
    /// <summary>Every extension the file list loads.</summary>
    public static readonly string[] Extensions =
    [
        "mp3", "mp2", "aac", "aif", "aifc", "aiff", "dsf", "ape", "flac", "mka", "mkv", "webm",
        "mp4", "m4a", "m4b", "m4v", "m4r", "mpc", "mp+", "ogg", "oga", "opus", "spx", "ofr", "ofs",
        "tak", "tta", "wav", "wv", "wma", "wmv", "asf",
    ];

    private static readonly HashSet<string> Known = new(Extensions, StringComparer.OrdinalIgnoreCase);

    public static bool IsSupported(string path) => Known.Contains(Path.GetExtension(path).TrimStart('.'));

    public static FormatFamily Family(string path) => Path.GetExtension(path).TrimStart('.').ToLowerInvariant() switch
    {
        "mp3" or "mp2" or "aac" => FormatFamily.Mpeg,
        "ape" or "mpc" or "mp+" or "wv" or "tak" or "ofr" or "ofs" or "tta" => FormatFamily.ApeLike,
        "flac" => FormatFamily.Flac,
        "ogg" or "oga" or "opus" or "spx" => FormatFamily.Ogg,
        "mp4" or "m4a" or "m4b" or "m4v" or "m4r" => FormatFamily.Mp4,
        "wma" or "wmv" or "asf" => FormatFamily.Asf,
        "wav" => FormatFamily.Wav,
        "aif" or "aifc" or "aiff" => FormatFamily.Aiff,
        "dsf" => FormatFamily.Dsf,
        "mka" or "mkv" or "webm" => FormatFamily.Matroska,
        _ => FormatFamily.Unknown,
    };
}
