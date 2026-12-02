using System.Globalization;
using System.IO.Hashing;
using System.Security.Cryptography;
using Ricochet.Mp3Tag.Core.Model;

namespace Ricochet.Mp3Tag.Core.Scripting;

/// <summary>Totals over the files being exported, for
/// <c>%_total_files%</c> and friends.</summary>
public sealed record ExportTotals(int Files, long Size, TimeSpan Time);

/// <summary>
/// Everything a format string can see while it is evaluated: the file, the
/// counter, user variables, and the hooks the renamer and exporter need.
/// </summary>
public sealed class ScriptContext
{
    public ScriptContext(AudioFile? file = null)
    {
        File = file;
    }

    public AudioFile? File { get; set; }

    /// <summary>Fields that take precedence over the file's own, such as
    /// those matched out of a file name by Filename - Filename.</summary>
    public TagFields? Overrides { get; set; }

    /// <summary>1-based position in the selection (or in an export loop).</summary>
    public int Counter { get; set; } = 1;

    public int MaxCounter { get; set; }

    /// <summary>Applied to every placeholder's value before it is inserted.
    /// The renamer uses it to replace characters file names cannot hold.</summary>
    public Func<string, string>? ValueFilter { get; set; }

    /// <summary>The folder files were loaded from, for <c>%_workingdir%</c>.</summary>
    public string WorkingDirectory { get; set; } = string.Empty;

    /// <summary>The file an export or playlist is being written to.</summary>
    public string OutputPath { get; set; } = string.Empty;

    public ExportTotals? Totals { get; set; }

    /// <summary>User variables from <c>$put</c> and <c>$puts</c>.</summary>
    public Dictionary<string, string> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The file list's columns, for <c>$columnNames</c> and
    /// <c>$columnValues</c>: name and value format string.</summary>
    public IReadOnlyList<(string Name, string Value)> Columns { get; set; } = [];

    /// <summary>Set by <c>$filename(name,encoding)</c> in an export template.</summary>
    public (string Name, string Encoding)? RequestedFileName { get; set; }

    public static string AppName { get; set; } = "Ricochet MP3TAG";

    /// <summary>Looks up a placeholder (without the percent signs).</summary>
    public string Resolve(string name)
    {
        string value;
        if (name.StartsWith('_')) value = Technical(name.ToLowerInvariant());
        else if (Overrides is not null && Overrides.Contains(name)) value = Overrides.Joined(name);
        else value = File?.Fields.Joined(name) ?? string.Empty;
        return ValueFilter is null || value.Length == 0 ? value : ValueFilter(value);
    }

    /// <summary>All values of a field.</summary>
    public IReadOnlyList<string> Values(string name)
    {
        if (name.StartsWith('_'))
        {
            var v = Technical(name.ToLowerInvariant());
            return v.Length == 0 ? [] : [v];
        }
        if (Overrides is not null && Overrides.Contains(name)) return Overrides.Get(name);
        return File?.Fields.Get(name) ?? [];
    }

    private static string Num(long n) => n.ToString(CultureInfo.InvariantCulture);

    private string Technical(string name)
    {
        var now = DateTime.Now;
        switch (name)
        {
            case "_app": return AppName;
            case "_counter": return Num(Counter);
            case "_max_counter": return Num(MaxCounter);
            case "_date": return now.ToString("d", CultureInfo.CurrentCulture);
            case "_datetime": return now.ToString("g", CultureInfo.CurrentCulture);
            case "_workingdir": return Path.GetFileName(WorkingDirectory.TrimEnd('\\'));
            case "_workingpath": return WithSlash(WorkingDirectory);
            case "_total_files": return Totals is null ? string.Empty : Num(Totals.Files);
            case "_total_size": return Totals is null ? string.Empty : Format.Size(Totals.Size);
            case "_total_size_raw": return Totals is null ? string.Empty : Num(Totals.Size);
            case "_total_time": return Totals is null ? string.Empty : Format.LongDuration(Totals.Time, true);
            case "_total_time2": return Totals is null ? string.Empty : Format.LongDuration(Totals.Time, false);
            case "_total_time_raw": return Totals is null ? string.Empty : Num((long)Totals.Time.TotalSeconds);
            case "_playlist_filename": return Path.GetFileNameWithoutExtension(OutputPath);
            case "_playlist_filename_ext": return Path.GetFileName(OutputPath);
            case "_playlist_folderpath": return WithSlash(Path.GetDirectoryName(OutputPath) ?? string.Empty);
        }

        var f = File;
        if (f is null) return string.Empty;
        var info = f.Info;
        var cover = f.Covers.FirstOrDefault();
        switch (name)
        {
            case "_bitrate": return info.Bitrate > 0 ? Num(info.Bitrate) : string.Empty;
            case "_bitspersample": return info.BitsPerSample > 0 ? Num(info.BitsPerSample) : string.Empty;
            case "_codec": return info.Codec;
            case "_length": return Format.Duration(info.Duration);
            case "_length_seconds": return Num((long)Math.Round(info.Duration.TotalSeconds));
            case "_length_ms": return Num((long)info.Duration.TotalMilliseconds);
            case "_mode": return info.Mode;
            case "_samplerate": return info.SampleRate > 0 ? Num(info.SampleRate) : string.Empty;
            case "_channels": return info.Channels > 0 ? Num(info.Channels) : string.Empty;
            case "_tool": return info.Tool;
            case "_vbr": return info.Vbr ? "VBR" : string.Empty;
            case "_cover_description": return cover?.Description ?? string.Empty;
            case "_cover_mimetype": return cover?.MimeType ?? string.Empty;
            case "_cover_size": return cover is null ? string.Empty : Num(cover.Data.Length);
            case "_cover_type": return cover is null ? string.Empty : CoverArt.TypeName(cover.Type);
            case "_cover_height": return cover is null || cover.Height == 0 ? string.Empty : Num(cover.Height);
            case "_cover_width": return cover is null || cover.Width == 0 ? string.Empty : Num(cover.Width);
            case "_covers":
                return string.Join(", ", f.Covers.Select(c => $"{CoverArt.TypeName(c.Type)} ({c.MimeType}, {c.Width}x{c.Height}, {Format.Size(c.Data.Length)})"));
            case "_id3v2_character_encoding": return f.Id3v2Encoding;
            case "_id3v2_unknown_frames": return f.Id3v2UnknownFrames > 0 ? Num(f.Id3v2UnknownFrames) : string.Empty;
            case "_tag": return f.TagTypes;
            case "_tag_read": return f.TagRead;
            case "_tag_size": return Num(f.TagSize);
            case "_tag_size_appended": return Num(f.TagSizeAppended);
            case "_tag_size_prepended": return Num(f.TagSizePrepended);
            case "_mp4_creation_time": return info.Mp4Created?.ToString("g", CultureInfo.CurrentCulture) ?? string.Empty;
            case "_mp4_creation_time_raw": return info.Mp4Created?.ToString("s", CultureInfo.InvariantCulture) ?? string.Empty;
            case "_mp4_modification_time": return info.Mp4Modified?.ToString("g", CultureInfo.CurrentCulture) ?? string.Empty;
            case "_mp4_modification_time_raw": return info.Mp4Modified?.ToString("s", CultureInfo.InvariantCulture) ?? string.Empty;
            case "_subsong": return string.Empty;
            case "_subsong_count": return f.Chapters > 0 ? Num(f.Chapters) : string.Empty;
            case "_video_bitrate": return info.VideoBitrate > 0 ? Num(info.VideoBitrate) : string.Empty;
            case "_video_codec": return info.VideoCodec;
            case "_video_height": return info.VideoHeight > 0 ? Num(info.VideoHeight) : string.Empty;
            case "_video_width": return info.VideoWidth > 0 ? Num(info.VideoWidth) : string.Empty;
            case "_directory": return Path.GetFileName(f.Directory);
            case "_parent_directory": return Path.GetFileName(Path.GetDirectoryName(f.Directory) ?? string.Empty);
            case "_extension": return f.Extension;
            case "_filename": return f.FileNameWithoutExtension;
            case "_filename_ext": return f.FileName;
            case "_folderpath": return WithSlash(f.Directory);
            case "_path": return f.Path;
            case "_volume": return Volume(f.Path);
            case "_file_create_date": return f.Created.ToString("d", CultureInfo.CurrentCulture);
            case "_file_create_datetime": return f.Created.ToString("g", CultureInfo.CurrentCulture);
            case "_file_create_datetime_raw": return f.Created.ToString("s", CultureInfo.InvariantCulture);
            case "_file_mod_date": return f.Modified.ToString("d", CultureInfo.CurrentCulture);
            case "_file_mod_datetime": return f.Modified.ToString("g", CultureInfo.CurrentCulture);
            case "_file_mod_datetime_raw": return f.Modified.ToString("s", CultureInfo.InvariantCulture);
            case "_file_size": return Format.Size(f.Size);
            case "_file_size_bytes": return Num(f.Size);
            case "_file_size_kb": return Num(f.Size / 1024);
            case "_file_size_mb": return (f.Size / 1048576.0).ToString("0.00", CultureInfo.CurrentCulture);
            case "_filename_rel": return Relative(f.Path);
            case "_folderpath_rel": return WithSlash(Relative(f.Directory));
            case "_crc": return Hash(f.Path, "crc");
            case "_md5": return Hash(f.Path, "md5");
            case "_md5audio": return Hash(f.Path, "md5audio", f.TagSizePrepended, f.TagSizeAppended);
            case "_tag_count": return Num(f.Fields.Count);
            case "_error": return f.Error ?? string.Empty;
        }
        return string.Empty;
    }

    private string Relative(string path)
    {
        var baseDir = Path.GetDirectoryName(OutputPath);
        if (string.IsNullOrEmpty(baseDir) || !string.Equals(Path.GetPathRoot(baseDir), Path.GetPathRoot(path), StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }
        return Path.GetRelativePath(baseDir, path);
    }

    private static string WithSlash(string dir) =>
        dir.Length == 0 || dir.EndsWith('\\') ? dir : dir + "\\";

    private static string Volume(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            return string.IsNullOrEmpty(root) ? string.Empty : new DriveInfo(root).VolumeLabel;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static string Hash(string path, string kind, long skipStart = 0, long skipEnd = 0)
    {
        try
        {
            using var stream = System.IO.File.OpenRead(path);
            if (kind == "crc")
            {
                var crc = new Crc32();
                crc.Append(stream);
                return Convert.ToHexString(crc.GetCurrentHash().Reverse().ToArray());
            }
            if (kind == "md5audio")
            {
                var length = Math.Max(0, stream.Length - skipStart - skipEnd);
                stream.Seek(skipStart, SeekOrigin.Begin);
                using var md5a = MD5.Create();
                var buffer = new byte[81920];
                long left = length;
                while (left > 0)
                {
                    var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                    if (read <= 0) break;
                    md5a.TransformBlock(buffer, 0, read, null, 0);
                    left -= read;
                }
                md5a.TransformFinalBlock([], 0, 0);
                return Convert.ToHexString(md5a.Hash!).ToLowerInvariant();
            }
            return Convert.ToHexString(MD5.HashData(stream)).ToLowerInvariant();
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }
}

/// <summary>Display formatting shared by placeholders, the status bar and export.</summary>
public static class Format
{
    public static string Duration(TimeSpan t)
    {
        if (t <= TimeSpan.Zero) return string.Empty;
        var total = (long)Math.Round(t.TotalSeconds);
        return total >= 3600
            ? $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}"
            : $"{total / 60}:{total % 60:00}";
    }

    public static string LongDuration(TimeSpan t, bool days)
    {
        var total = (long)Math.Round(t.TotalSeconds);
        if (days && total >= 86400)
        {
            return $"{total / 86400}:{total / 3600 % 24:00}:{total / 60 % 60:00}:{total % 60:00}";
        }
        return $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}";
    }

    public static string Size(long bytes)
    {
        string[] units = ["Bytes", "KB", "MB", "GB", "TB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} Bytes" : size.ToString(size >= 100 ? "0" : size >= 10 ? "0.0" : "0.00", CultureInfo.CurrentCulture) + " " + units[unit];
    }
}
