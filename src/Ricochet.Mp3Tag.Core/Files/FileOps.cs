using System.Runtime.InteropServices;
using System.Text;
using Ricochet.Mp3Tag.Core.Tags;

namespace Ricochet.Mp3Tag.Core.Files;

/// <summary>
/// The characters a file name cannot hold, and what to put instead.
/// </summary>
/// <remarks>Applied to every placeholder's value when a file is renamed
/// from its tag, so an artist called "AC/DC" becomes "AC-DC" rather than a
/// folder called "AC" holding a file called "DC".</remarks>
public sealed class FileNameRules
{
    public Dictionary<string, string> Replacements { get; set; } = new()
    {
        ["\\"] = "-",
        ["/"] = "-",
        [":"] = "-",
        ["*"] = string.Empty,
        ["?"] = string.Empty,
        ["\""] = "''",
        ["<"] = string.Empty,
        [">"] = string.Empty,
        ["|"] = "-",
    };

    /// <summary>Maximum length of one path component, 0 for no limit.</summary>
    public int MaxComponentLength { get; set; } = 250;

    public string CleanValue(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (Replacements.TryGetValue(ch.ToString(), out var with)) sb.Append(with);
            else if (ch < 32) continue;
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>Tidies a generated path: trims spaces and dots from each
    /// part, drops characters that are still invalid, and shortens parts
    /// over the limit.</summary>
    public string CleanPath(string path)
    {
        var root = string.Empty;
        if (path.Length >= 2 && path[1] == ':')
        {
            root = path[..2];
            path = path[2..];
        }
        else if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var parts = path[2..].Split('\\');
            if (parts.Length >= 2)
            {
                root = @"\\" + parts[0] + "\\" + parts[1];
                path = path[root.Length..];
            }
        }
        var invalid = Path.GetInvalidFileNameChars();
        var components = path.Split('\\').Select((part, index) =>
        {
            if (part is "." or "..") return part;
            var clean = new string(part.Where(c => !invalid.Contains(c)).ToArray()).Trim().TrimEnd('.');
            if (MaxComponentLength > 0 && clean.Length > MaxComponentLength) clean = clean[..MaxComponentLength].TrimEnd();
            return clean;
        });
        var joined = string.Join('\\', components.Where((c, i) => c.Length > 0 || i == 0));
        return root + joined;
    }
}

/// <summary>File system operations used by the renamer, undo, and the
/// Edit menu's copy/move/delete.</summary>
public static class FileOps
{
    /// <summary>Moves or renames a file, creating folders as needed. A change
    /// of case alone goes through a temporary name, which Windows needs.</summary>
    public static void Move(string from, string to)
    {
        var dir = Path.GetDirectoryName(to);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(from, to, StringComparison.Ordinal)) return;
            var temp = from + ".rename-" + Guid.NewGuid().ToString("N")[..8];
            File.Move(from, temp);
            File.Move(temp, to);
            return;
        }
        if (File.Exists(to)) throw new IOException($"\"{Path.GetFileName(to)}\" already exists.");
        File.Move(from, to);
    }

    public static void Copy(string from, string to)
    {
        var dir = Path.GetDirectoryName(to);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (File.Exists(to)) throw new IOException($"\"{Path.GetFileName(to)}\" already exists.");
        File.Copy(from, to);
    }

    /// <summary>Sends files to the Recycle Bin.</summary>
    public static bool Recycle(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        if (list.Count == 0) return true;
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = string.Join('\0', list) + "\0\0",
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
        };
        return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
    }

    /// <summary>Deletes files outright.</summary>
    public static void Delete(IEnumerable<string> paths)
    {
        foreach (var p in paths) File.Delete(p);
    }

    /// <summary>Every supported audio file under a folder.</summary>
    public static IEnumerable<string> Scan(string folder, bool subfolders, Func<string, bool>? include = null)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = subfolders,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.System,
            MatchType = MatchType.Simple,
        };
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(folder, "*", options);
        }
        catch (Exception)
        {
            yield break;
        }
        foreach (var file in files)
        {
            if (Formats.IsSupported(file) && (include?.Invoke(file) ?? true)) yield return file;
        }
    }

    /// <summary>Expands a mix of files and folders (from a drop or the
    /// command line) to audio files.</summary>
    public static IEnumerable<string> Expand(IEnumerable<string> items, bool subfolders)
    {
        foreach (var item in items)
        {
            if (Directory.Exists(item))
            {
                foreach (var f in Scan(item, subfolders)) yield return f;
            }
            else if (File.Exists(item) && Formats.IsSupported(item))
            {
                yield return item;
            }
            else if (File.Exists(item) && Path.GetExtension(item).ToLowerInvariant() is ".m3u" or ".m3u8")
            {
                foreach (var f in Playlists.PlaylistReader.Read(item)) yield return f;
            }
        }
    }

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);
}
