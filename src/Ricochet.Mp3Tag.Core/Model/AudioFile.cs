namespace Ricochet.Mp3Tag.Core.Model;

/// <summary>What the audio stream itself says, read once with the tag.</summary>
public sealed record AudioInfo
{
    public TimeSpan Duration { get; init; }
    public int Bitrate { get; init; }
    public int SampleRate { get; init; }
    public int Channels { get; init; }
    public int BitsPerSample { get; init; }
    public string Codec { get; init; } = string.Empty;
    public string Mode { get; init; } = string.Empty;
    public bool Vbr { get; init; }
    public string Tool { get; init; } = string.Empty;
    public int VideoWidth { get; init; }
    public int VideoHeight { get; init; }
    public string VideoCodec { get; init; } = string.Empty;
    public int VideoBitrate { get; init; }
    public DateTime? Mp4Created { get; init; }
    public DateTime? Mp4Modified { get; init; }
}

/// <summary>
/// One file in the list: where it is, what its tag says, what is embedded in
/// it, and whether anything has been changed and not saved.
/// </summary>
public sealed class AudioFile
{
    public AudioFile(string path)
    {
        Path = path;
    }

    /// <summary>The full path. Changes when the file is renamed or moved.</summary>
    public string Path { get; set; }

    public TagFields Fields { get; set; } = new();

    public List<CoverArt> Covers { get; set; } = [];

    public AudioInfo Info { get; set; } = new();

    /// <summary>The tag types present in the file, e.g. "ID3v1 ID3v2.3".</summary>
    public string TagTypes { get; set; } = string.Empty;

    /// <summary>The tag type the fields were read from.</summary>
    public string TagRead { get; set; } = string.Empty;

    public long TagSize { get; set; }

    public long TagSizePrepended { get; set; }

    public long TagSizeAppended { get; set; }

    public string Id3v2Encoding { get; set; } = string.Empty;

    public int Id3v2UnknownFrames { get; set; }

    public int Chapters { get; set; }

    public long Size { get; set; }

    public DateTime Created { get; set; }

    public DateTime Modified { get; set; }

    /// <summary>Set when the fields or covers differ from the file on disk.</summary>
    public bool IsDirty { get; set; }

    /// <summary>The last read or write error, shown in the list.</summary>
    public string? Error { get; set; }

    /// <summary>The tag as it is on disk, for undo and for discarding edits.</summary>
    public TagState? Saved { get; set; }

    /// <summary>Lets the list keep a user-chosen order.</summary>
    public int Order { get; set; }

    public string FileName => System.IO.Path.GetFileName(Path);

    public string FileNameWithoutExtension => System.IO.Path.GetFileNameWithoutExtension(Path);

    public string Extension => System.IO.Path.GetExtension(Path).TrimStart('.').ToLowerInvariant();

    public string Directory => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;

    public TagState Snapshot() => new(new TagFields(Fields), Covers.Select(c => c.Clone()).ToList());

    public void Restore(TagState state)
    {
        Fields = new TagFields(state.Fields);
        Covers = state.Covers.Select(c => c.Clone()).ToList();
    }

    public override string ToString() => Path;
}

/// <summary>A copy of a file's tag at a moment, for undo and for
/// discarding changes.</summary>
public sealed record TagState(TagFields Fields, List<CoverArt> Covers);
