namespace Ricochet.Mp3Tag.Core.Tags;

/// <summary>Which tags are read, written and removed, and how.</summary>
/// <remarks>These are the "Tags" pages of Options. Defaults follow what a
/// fresh install of the classic tag editor does: ID3v2.3 in UTF-16 plus
/// ID3v1 for MP3, APEv2 for the APE family.</remarks>
public sealed class TagOptions
{
    /// <summary>3 or 4.</summary>
    public int Id3v2Version { get; set; } = 3;

    /// <summary>For ID3v2.4: UTF-8 when true, UTF-16 otherwise. ID3v2.3 is
    /// always UTF-16 (or ISO-8859-1 when <see cref="Id3v2Latin1"/>).</summary>
    public bool Id3v2Utf8 { get; set; } = true;

    /// <summary>Writes ISO-8859-1 when every character fits.</summary>
    public bool Id3v2Latin1 { get; set; }

    // MPEG (mp3, mp2, aac)
    public bool MpegWriteId3v1 { get; set; } = true;
    public bool MpegWriteId3v2 { get; set; } = true;
    public bool MpegWriteApe { get; set; }
    public bool MpegRemoveId3v1 { get; set; } = true;
    public bool MpegRemoveId3v2 { get; set; } = true;
    public bool MpegRemoveApe { get; set; } = true;

    /// <summary>Read order for MPEG files.</summary>
    public string MpegReadOrder { get; set; } = "ID3v2,APE,ID3v1";

    // APE family (ape, mpc, wv, tak, ofr, ofs, tta)
    public bool ApeWriteApe { get; set; } = true;
    public bool ApeWriteId3v1 { get; set; }
    public bool ApeRemoveApe { get; set; } = true;
    public bool ApeRemoveId3v1 { get; set; } = true;
    public bool ApeRemoveId3v2 { get; set; } = true;

    // WAV
    public bool WavWriteInfo { get; set; } = true;
    public bool WavWriteId3v2 { get; set; } = true;

    // FLAC
    public bool FlacRemoveId3 { get; set; } = true;

    /// <summary>Keeps a file's modified time when its tag is saved.</summary>
    public bool KeepFileTimestamp { get; set; }

    /// <summary>Padding left in ID3v2 for later edits, in bytes.</summary>
    public int Id3v2Padding { get; set; } = 1024;

    /// <summary>The character set assumed for ID3v1 and Latin-1 tags.</summary>
    public int Id3v1CodePage { get; set; } = 1252;

    public TagOptions Clone() => (TagOptions)MemberwiseClone();
}
