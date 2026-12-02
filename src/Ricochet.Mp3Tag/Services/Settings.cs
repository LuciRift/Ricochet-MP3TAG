using System.Text.Json;
using Ricochet.Mp3Tag.Core.Converters;
using Ricochet.Mp3Tag.Core.Playlists;
using Ricochet.Mp3Tag.Core.Tags;

namespace Ricochet.Mp3Tag.Services;

/// <summary>One column of the file list: a title and a format string.</summary>
public sealed class ColumnDef
{
    public string Name { get; set; } = string.Empty;

    /// <summary>What the cell shows, as a format string.</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>What the column sorts by; the value when empty.</summary>
    public string SortBy { get; set; } = string.Empty;

    /// <summary>The field an edit in the cell writes to; read-only when empty.</summary>
    public string Field { get; set; } = string.Empty;

    public double Width { get; set; } = 140;

    public bool Numeric { get; set; }

    public bool Visible { get; set; } = true;

    public ColumnDef Clone() => (ColumnDef)MemberwiseClone();
}

public enum PanelItemKind
{
    Field,
    Heading,
    Info,
}

/// <summary>One line of the Tag Panel.</summary>
public sealed class PanelItem
{
    public PanelItemKind Kind { get; set; } = PanelItemKind.Field;

    public string Label { get; set; } = string.Empty;

    /// <summary>The field it edits, or for Info lines a format string.</summary>
    public string Field { get; set; } = string.Empty;

    /// <summary>Half width: two such fields share a row.</summary>
    public bool Half { get; set; }

    public PanelItem Clone() => (PanelItem)MemberwiseClone();
}

/// <summary>An external program run on the selected files (Ctrl+1..0).</summary>
public sealed class ToolDef
{
    public string Name { get; set; } = string.Empty;

    public string Path { get; set; } = string.Empty;

    /// <summary>The arguments, a format string; %_path% by default.</summary>
    public string Parameters { get; set; } = "\"%_path%\"";

    /// <summary>Run once with every selected file, rather than once per file.</summary>
    public bool ForAllFiles { get; set; }

    public ToolDef Clone() => (ToolDef)MemberwiseClone();
}

public sealed class ExportSettings
{
    public string Template { get; set; } = "CSV";

    public string FileName { get; set; } = string.Empty;

    public bool Append { get; set; }

    public bool OpenAfter { get; set; } = true;

    public bool WriteBom { get; set; } = true;

    public bool SelectedOnly { get; set; } = true;
}

/// <summary>Everything that persists between runs.</summary>
public sealed class AppSettings
{
    public TagOptions Tags { get; set; } = new();

    public Dictionary<string, string> FileNameReplacements { get; set; } = new Core.Files.FileNameRules().Replacements;

    public int MaxFileNameLength { get; set; } = 250;

    public bool Subfolders { get; set; } = true;

    /// <summary>Extensions to load, separated by semicolons; empty for every
    /// supported format.</summary>
    public string Extensions { get; set; } = string.Empty;

    public string StartDirectory { get; set; } = string.Empty;

    public bool StartInLastDirectory { get; set; } = true;

    public string LastDirectory { get; set; } = string.Empty;

    public List<string> History { get; set; } = [];

    public List<string> Favorites { get; set; } = [];

    public List<ColumnDef> Columns { get; set; } = DefaultColumns();

    public List<PanelItem> TagPanel { get; set; } = DefaultPanel();

    /// <summary>Extra values offered in a Tag Panel field's list, e.g. genres.</summary>
    public Dictionary<string, List<string>> FieldValues { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The last format strings used in each dialog.</summary>
    public Dictionary<string, List<string>> Histories { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public PlaylistOptions Playlists { get; set; } = new();

    public bool PlaylistAfterLoad { get; set; }

    public ExportSettings Export { get; set; } = new();

    public AutoNumberOptions AutoNumber { get; set; } = new();

    public List<ToolDef> Tools { get; set; } = [];

    public string DiscogsTokenProtected { get; set; } = string.Empty;

    public string FreedbFolder { get; set; } = string.Empty;

    public string FreedbUser { get; set; } = string.Empty;

    public bool TagSourceAdjustCover { get; set; }

    public int TagSourceCoverMaxSize { get; set; } = 1000;

    public string Proxy { get; set; } = string.Empty;

    public bool ConfirmRemoveTag { get; set; } = true;

    public bool ConfirmDeleteFile { get; set; } = true;

    public bool UseRecycleBin { get; set; } = true;

    public bool AskSaveOnLeave { get; set; } = true;

    public bool TagPanelVisible { get; set; } = true;

    public bool ToolbarVisible { get; set; } = true;

    public bool StatusVisible { get; set; } = true;

    /// <summary>The left rail shows icons only (Ctrl+Shift+L).</summary>
    public bool RailCompact { get; set; }

    public double TagPanelWidth { get; set; } = 330;

    public int WindowWidth { get; set; } = 1440;

    public int WindowHeight { get; set; } = 900;

    public string SortColumn { get; set; } = string.Empty;

    public bool SortDescending { get; set; }

    public bool ExplorerIntegration { get; set; }

    public bool CheckForUpdates { get; set; }

    public string Accent { get; set; } = string.Empty;

    public string ActionOnDoubleClick { get; set; } = "edit";

    public static List<ColumnDef> DefaultColumns() =>
    [
        new() { Name = "Path", Value = "%_folderpath%", Width = 220, Visible = false },
        new() { Name = "Filename", Value = "%_filename_ext%", Field = "_FILENAME", Width = 260 },
        new() { Name = "Tag", Value = "%_tag%", Width = 110 },
        new() { Name = "Title", Value = "%title%", Field = "TITLE", Width = 200 },
        new() { Name = "Artist", Value = "%artist%", Field = "ARTIST", Width = 170 },
        new() { Name = "Album", Value = "%album%", Field = "ALBUM", Width = 180 },
        new() { Name = "Track", Value = "%track%", SortBy = "$num(%track%,3)", Field = "TRACK", Width = 64, Numeric = true },
        new() { Name = "Year", Value = "%year%", Field = "YEAR", Width = 64 },
        new() { Name = "Genre", Value = "%genre%", Field = "GENRE", Width = 110 },
        new() { Name = "Comment", Value = "%comment%", Field = "COMMENT", Width = 160 },
        new() { Name = "Album Artist", Value = "%albumartist%", Field = "ALBUMARTIST", Width = 150 },
        new() { Name = "Composer", Value = "%composer%", Field = "COMPOSER", Width = 140 },
        new() { Name = "Disc", Value = "%discnumber%", Field = "DISCNUMBER", Width = 56, Numeric = true },
        new() { Name = "Codec", Value = "%_codec%", Width = 130 },
        new() { Name = "Bitrate", Value = "%_bitrate%", SortBy = "$num(%_bitrate%,6)", Width = 74, Numeric = true },
        new() { Name = "Length", Value = "%_length%", SortBy = "$num(%_length_seconds%,8)", Width = 74, Numeric = true },
        new() { Name = "Size", Value = "%_file_size%", SortBy = "$num(%_file_size_bytes%,14)", Width = 84, Numeric = true },
        new() { Name = "Modified", Value = "%_file_mod_datetime%", Width = 140, Visible = false },
        new() { Name = "Cover", Value = "$if(%_covers%,%_cover_width%x%_cover_height%,)", Width = 84, Visible = false },
    ];

    public static List<PanelItem> DefaultPanel() =>
    [
        new() { Label = "Title", Field = "TITLE" },
        new() { Label = "Artist", Field = "ARTIST" },
        new() { Label = "Album", Field = "ALBUM" },
        new() { Label = "Year", Field = "YEAR", Half = true },
        new() { Label = "Track", Field = "TRACK", Half = true },
        new() { Label = "Genre", Field = "GENRE" },
        new() { Label = "Comment", Field = "COMMENT" },
        new() { Label = "Album Artist", Field = "ALBUMARTIST" },
        new() { Label = "Composer", Field = "COMPOSER" },
        new() { Label = "Discnumber", Field = "DISCNUMBER", Half = true },
        new() { Label = "BPM", Field = "BPM", Half = true },
        new() { Label = "Directory", Field = "_DIRECTORY" },
        new() { Label = "Filename", Field = "_FILENAME" },
    ];
}

/// <summary>Reads and writes <see cref="AppSettings"/> as JSON.</summary>
/// <remarks>A settings file that cannot be read is set aside, not deleted,
/// and the defaults are used, so a bad edit never stops the app.</remarks>
public static class SettingsStore
{
    private static readonly object Gate = new();

    public static AppSettings Load()
    {
        var path = AppPaths.Settings;
        try
        {
            if (File.Exists(path))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json.Options);
                if (settings is not null)
                {
                    if (settings.Columns.Count == 0) settings.Columns = AppSettings.DefaultColumns();
                    if (settings.TagPanel.Count == 0) settings.TagPanel = AppSettings.DefaultPanel();
                    return settings;
                }
            }
        }
        catch (Exception error) when (error is JsonException or IOException or NotSupportedException)
        {
            AppLog.Write("Settings could not be read: " + error.Message);
            try
            {
                File.Move(path, path + ".bad", overwrite: true);
            }
            catch (IOException)
            {
            }
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        lock (Gate)
        {
            var path = AppPaths.Settings;
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json.Options));
            File.Move(temp, path, overwrite: true);
        }
    }

    /// <summary>Puts a value at the top of a dialog's history, at most 20 kept.</summary>
    public static void Remember(AppSettings settings, string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        if (!settings.Histories.TryGetValue(key, out var list)) settings.Histories[key] = list = [];
        list.RemoveAll(v => v == value);
        list.Insert(0, value);
        if (list.Count > 20) list.RemoveRange(20, list.Count - 20);
    }

    public static List<string> History(AppSettings settings, string key, params string[] defaults)
    {
        var list = settings.Histories.TryGetValue(key, out var l) ? l.ToList() : [];
        foreach (var d in defaults)
        {
            if (!list.Contains(d)) list.Add(d);
        }
        return list;
    }
}
