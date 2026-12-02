using System.Globalization;
using System.Text;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Scripting;

namespace Ricochet.Mp3Tag.Core.Playlists;

/// <summary>How playlists are written (Options, Playlist).</summary>
public sealed class PlaylistOptions
{
    /// <summary>Format string for the playlist's file name; relative names
    /// are placed in the folder of the first file.</summary>
    public string FileNameFormat { get; set; } = "%_directory%.m3u8";

    /// <summary>Writes #EXTM3U and an #EXTINF line per file.</summary>
    public bool Extended { get; set; } = true;

    /// <summary>Writes paths relative to the playlist's folder.</summary>
    public bool RelativePaths { get; set; } = true;

    /// <summary>Text after the length in each #EXTINF line.</summary>
    public string EntryFormat { get; set; } = "%artist% - %title%";

    /// <summary>Asks for the file name each time.</summary>
    public bool AskForFileName { get; set; }

    /// <summary>Writes a byte order mark into UTF-8 playlists.</summary>
    public bool WriteBom { get; set; }
}

public static class PlaylistWriter
{
    /// <summary>Works out a playlist's file name from the first of its files.</summary>
    public static string ResolveName(PlaylistOptions options, AudioFile first, string? overrideName = null)
    {
        var name = overrideName ?? Script.Run(options.FileNameFormat, new ScriptContext(first) { ValueFilter = new Files.FileNameRules().CleanValue });
        if (string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(name))) name = "playlist" + Path.GetExtension(name);
        if (Path.GetExtension(name).Length == 0) name += ".m3u8";
        return Path.IsPathRooted(name) ? name : Path.Combine(first.Directory, name);
    }

    /// <summary>Writes one playlist and returns its path.</summary>
    public static string Write(PlaylistOptions options, IReadOnlyList<AudioFile> files, string path)
    {
        var folder = Path.GetDirectoryName(path) ?? string.Empty;
        var sb = new StringBuilder();
        if (options.Extended) sb.Append("#EXTM3U\r\n");
        var counter = 0;
        foreach (var file in files)
        {
            counter++;
            if (options.Extended)
            {
                var context = new ScriptContext(file) { Counter = counter, OutputPath = path };
                var seconds = (long)Math.Round(file.Info.Duration.TotalSeconds);
                var title = Script.Run(options.EntryFormat, context);
                if (title.Trim(' ', '-').Length == 0) title = file.FileNameWithoutExtension;
                sb.Append("#EXTINF:").Append(seconds.ToString(CultureInfo.InvariantCulture)).Append(',').Append(title).Append("\r\n");
            }
            var entry = options.RelativePaths && string.Equals(Path.GetPathRoot(folder), Path.GetPathRoot(file.Path), StringComparison.OrdinalIgnoreCase)
                ? Path.GetRelativePath(folder, file.Path)
                : file.Path;
            sb.Append(entry).Append("\r\n");
        }

        Directory.CreateDirectory(folder);
        var utf8 = Path.GetExtension(path).Equals(".m3u8", StringComparison.OrdinalIgnoreCase);
        Encoding encoding = utf8 ? new UTF8Encoding(options.WriteBom) : Encoding.GetEncoding(1252);
        File.WriteAllText(path, sb.ToString(), encoding);
        return path;
    }

    /// <summary>One playlist per folder, for Ctrl+Shift+P.</summary>
    public static List<string> WritePerFolder(PlaylistOptions options, IReadOnlyList<AudioFile> files)
    {
        var written = new List<string>();
        foreach (var group in files.GroupBy(f => f.Directory, StringComparer.OrdinalIgnoreCase))
        {
            var list = group.ToList();
            written.Add(Write(options, list, ResolveName(options, list[0])));
        }
        return written;
    }
}

public static class PlaylistReader
{
    /// <summary>The files a M3U/M3U8 playlist lists, resolved to full paths.</summary>
    public static IEnumerable<string> Read(string path)
    {
        var folder = Path.GetDirectoryName(path) ?? string.Empty;
        string[] lines;
        try
        {
            var bytes = File.ReadAllBytes(path);
            var utf8 = Path.GetExtension(path).Equals(".m3u8", StringComparison.OrdinalIgnoreCase) || LooksUtf8(bytes);
            lines = (utf8 ? Encoding.UTF8 : Encoding.GetEncoding(1252)).GetString(bytes).Split('\n');
        }
        catch (Exception)
        {
            yield break;
        }
        foreach (var raw in lines)
        {
            var line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0 || line.StartsWith('#')) continue;
            string full;
            try
            {
                full = Path.GetFullPath(Path.IsPathRooted(line) ? line : Path.Combine(folder, line));
            }
            catch (Exception)
            {
                continue;
            }
            if (File.Exists(full)) yield return full;
        }
    }

    private static bool LooksUtf8(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return true;
        try
        {
            new UTF8Encoding(false, true).GetString(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }
}
