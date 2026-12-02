using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ricochet.Mp3Tag.Core.Actions;

/// <summary>The 18 kinds of action.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ActionKind
{
    AdjustCover,
    CaseConversion,
    ConvertCodepage,
    Export,
    ExportCover,
    FormatValue,
    GeneratePlaylists,
    GuessValues,
    ImportCover,
    ImportTextFile,
    MergeDuplicateFields,
    RemoveDuplicateFields,
    RemoveFields,
    RemoveFieldsExcept,
    Replace,
    ReplaceRegex,
    SetCoverProperties,
    SplitField,
}

/// <summary>What kind of input a parameter wants, so the editor can be
/// built from the schema.</summary>
public enum ParamKind
{
    Text,
    Field,
    FormatString,
    MatchingPattern,
    Bool,
    Choice,
    Number,
    Fields,
}

public sealed record ParamSpec(string Key, string Label, ParamKind Kind, string Default = "", string[]? Choices = null, string? Hint = null);

/// <summary>One action: a kind and its parameter values.</summary>
public sealed class ActionItem
{
    public ActionKind Kind { get; set; }

    public bool Enabled { get; set; } = true;

    public Dictionary<string, string> Params { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string Get(string key)
    {
        if (Params.TryGetValue(key, out var v)) return v;
        return ActionCatalog.Spec(Kind).Params.FirstOrDefault(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Default ?? string.Empty;
    }

    public bool Flag(string key) => Get(key) is "1" or "true" or "True";

    public int Number(string key, int fallback = 0) => int.TryParse(Get(key), out var n) ? n : fallback;

    public ActionItem Clone() => new() { Kind = Kind, Enabled = Enabled, Params = new Dictionary<string, string>(Params, StringComparer.OrdinalIgnoreCase) };

    /// <summary>One line describing the action, for the group editor.</summary>
    public string Describe()
    {
        var spec = ActionCatalog.Spec(Kind);
        var field = Get("field");
        return Kind switch
        {
            ActionKind.Replace => $"Replace \"{Get("find")}\" with \"{Get("replace")}\" in {field}",
            ActionKind.ReplaceRegex => $"Replace /{Get("regex")}/ with \"{Get("replace")}\" in {field}",
            ActionKind.CaseConversion => $"{Get("mode")} for {field}",
            ActionKind.FormatValue => $"Format {field} as \"{Get("format")}\"",
            ActionKind.GuessValues => $"Guess \"{Get("pattern")}\" from \"{Get("source")}\"",
            ActionKind.SplitField => $"Split {field} by \"{Get("separator")}\"",
            ActionKind.MergeDuplicateFields => $"Merge {field} with \"{Get("separator")}\"",
            ActionKind.RemoveFields => $"Remove {Get("fields")}",
            ActionKind.RemoveFieldsExcept => $"Remove all fields except {Get("fields")}",
            ActionKind.RemoveDuplicateFields => $"Remove duplicate values of {field}",
            ActionKind.ImportCover => $"Import cover from \"{Get("file")}\"",
            ActionKind.ExportCover => $"Export cover to \"{Get("file")}\"",
            ActionKind.ImportTextFile => $"Import \"{Get("file")}\" into {field}",
            _ => spec.Name,
        };
    }
}

/// <summary>A named list of actions run together.</summary>
public sealed class ActionGroup
{
    public string Name { get; set; } = "New action group";

    public bool Enabled { get; set; } = true;

    public List<ActionItem> Actions { get; set; } = [];

    /// <summary>The name without the submenu path and accelerator marks.</summary>
    [JsonIgnore]
    public string DisplayName => Name.Split('#')[^1].Replace("&&", "\u0001").Replace("&", string.Empty).Replace("\u0001", "&");

    /// <summary>The submenu path from <c>#</c> separators.</summary>
    [JsonIgnore]
    public string[] MenuPath => Name.Split('#')[..^1];

    /// <summary>The accelerator character marked with <c>&amp;</c>, if any.</summary>
    [JsonIgnore]
    public char? Accelerator
    {
        get
        {
            var n = Name.Split('#')[^1];
            for (var i = 0; i < n.Length - 1; i++)
            {
                if (n[i] == '&' && n[i + 1] != '&') return char.ToUpperInvariant(n[i + 1]);
                if (n[i] == '&') i++;
            }
            return null;
        }
    }

    public ActionGroup Clone() => new() { Name = Name, Enabled = Enabled, Actions = Actions.Select(a => a.Clone()).ToList() };
}

public sealed record ActionSpec(ActionKind Kind, string Name, string Description, ParamSpec[] Params);

/// <summary>Every action type, its display name and its parameters.</summary>
public static class ActionCatalog
{
    private static readonly string[] CaseModes = ["Lower case", "Upper case", "First letter upper case", "Mixed Case"];
    private static readonly string[] CoverTypes = Enum.GetNames<Model.CoverType>();

    public static readonly ActionSpec[] All =
    [
        new(ActionKind.AdjustCover, "Adjust Cover", "Resizes and re-encodes embedded covers.",
        [
            new("maxSize", "Maximum width and height (pixels)", ParamKind.Number, "1000"),
            new("format", "Format", ParamKind.Choice, "JPEG", ["JPEG", "PNG", "Keep"]),
            new("quality", "JPEG quality (1-100)", ParamKind.Number, "90"),
            new("onlyLarger", "Only shrink, never enlarge", ParamKind.Bool, "1"),
        ]),
        new(ActionKind.CaseConversion, "Case Conversion", "Changes upper and lower case.",
        [
            new("field", "Field (_ALL for every field, _FILENAME for the file name)", ParamKind.Field, "_ALL"),
            new("mode", "Conversion", ParamKind.Choice, "Mixed Case", CaseModes),
            new("separators", "Characters that start a new word", ParamKind.Text, " ([{\"/-_."),
            new("except", "Words to leave as they are (space separated)", ParamKind.Text, string.Empty, Hint: "e.g. AC/DC DJ USA"),
        ]),
        new(ActionKind.ConvertCodepage, "Convert Codepage", "Repairs text read in the wrong character set.",
        [
            new("field", "Field", ParamKind.Field, "_ALL"),
            new("from", "Text was saved as code page", ParamKind.Number, "1252"),
            new("to", "Text actually is code page", ParamKind.Number, "1251"),
        ]),
        new(ActionKind.Export, "Export", "Writes an export file using a template.",
        [
            new("template", "Export configuration", ParamKind.Text, "CSV"),
            new("file", "Export file name", ParamKind.FormatString, "%_workingpath%export.csv"),
            new("append", "Append to existing file", ParamKind.Bool, "0"),
        ]),
        new(ActionKind.ExportCover, "Export Cover to File", "Saves embedded covers as image files.",
        [
            new("file", "File name (format string, no extension)", ParamKind.FormatString, "%_folderpath%folder"),
            new("all", "Export all covers, numbered", ParamKind.Bool, "0"),
            new("overwrite", "Overwrite existing files", ParamKind.Bool, "0"),
        ]),
        new(ActionKind.FormatValue, "Format Value", "Sets a field from a format string.",
        [
            new("field", "Field (_FILENAME renames the file)", ParamKind.Field, "TITLE"),
            new("format", "Format string", ParamKind.FormatString, "%title%"),
        ]),
        new(ActionKind.GeneratePlaylists, "Generate Playlists", "Writes M3U playlists for the files.",
        [
            new("perFolder", "One playlist per folder", ParamKind.Bool, "1"),
            new("file", "Playlist file name (format string)", ParamKind.FormatString, "%_directory%.m3u8"),
        ]),
        new(ActionKind.GuessValues, "Guess Values", "Splits text from a format string into fields.",
        [
            new("source", "Source format", ParamKind.FormatString, "%title%"),
            new("pattern", "Guessing pattern", ParamKind.MatchingPattern, "%artist% - %title%"),
        ]),
        new(ActionKind.ImportCover, "Import Cover from File", "Embeds an image file as a cover.",
        [
            new("file", "File name (format string; * and ? allowed)", ParamKind.FormatString, "%_folderpath%folder.jpg"),
            new("type", "Cover type", ParamKind.Choice, "FrontCover", CoverTypes),
            new("description", "Description", ParamKind.Text, string.Empty),
            new("mode", "Existing covers", ParamKind.Choice, "Replace same type", ["Replace same type", "Replace all", "Keep and add", "Skip if present"]),
        ]),
        new(ActionKind.ImportTextFile, "Import Text File", "Reads a text file into a field, e.g. lyrics.",
        [
            new("field", "Field", ParamKind.Field, "UNSYNCEDLYRICS"),
            new("file", "Text file name (format string)", ParamKind.FormatString, "%_folderpath%%_filename%.txt"),
        ]),
        new(ActionKind.MergeDuplicateFields, "Merge Duplicate Fields", "Joins several values of a field into one.",
        [
            new("field", "Field", ParamKind.Field, "ARTIST"),
            new("separator", "Separator", ParamKind.Text, "; "),
        ]),
        new(ActionKind.RemoveDuplicateFields, "Remove Duplicate Fields", "Removes repeated values of a field.",
        [
            new("field", "Field (_ALL for every field)", ParamKind.Field, "_ALL"),
        ]),
        new(ActionKind.RemoveFields, "Remove Fields", "Deletes fields.",
        [
            new("fields", "Fields to remove (separated by ;)", ParamKind.Fields, "COMMENT"),
        ]),
        new(ActionKind.RemoveFieldsExcept, "Remove Fields Except", "Deletes every field except those listed.",
        [
            new("fields", "Fields to keep (separated by ;)", ParamKind.Fields, "TITLE;ARTIST;ALBUM;ALBUMARTIST;TRACK;DISCNUMBER;YEAR;GENRE"),
            new("keepCovers", "Keep covers", ParamKind.Bool, "1"),
        ]),
        new(ActionKind.Replace, "Replace", "Replaces text in a field.",
        [
            new("field", "Field (_ALL for every field, _FILENAME for the file name)", ParamKind.Field, "_ALL"),
            new("find", "Original", ParamKind.Text, string.Empty),
            new("replace", "Replace with", ParamKind.Text, string.Empty),
            new("caseSensitive", "Case-sensitive", ParamKind.Bool, "0"),
            new("wholeWord", "Only as whole word", ParamKind.Bool, "0"),
        ]),
        new(ActionKind.ReplaceRegex, "Replace with Regular Expression", "Replaces with a regular expression.",
        [
            new("field", "Field (_ALL for every field, _FILENAME for the file name)", ParamKind.Field, "_ALL"),
            new("regex", "Regular expression", ParamKind.Text, string.Empty),
            new("replace", "Replace matches with ($1 for groups)", ParamKind.Text, string.Empty),
            new("caseSensitive", "Case-sensitive", ParamKind.Bool, "0"),
        ]),
        new(ActionKind.SetCoverProperties, "Set Cover Properties", "Changes the type and description of covers.",
        [
            new("which", "Covers", ParamKind.Choice, "First", ["First", "All"]),
            new("type", "Cover type", ParamKind.Choice, "FrontCover", CoverTypes),
            new("description", "Description (format string)", ParamKind.FormatString, string.Empty),
        ]),
        new(ActionKind.SplitField, "Split Field by Separator", "Splits one value into several.",
        [
            new("field", "Field", ParamKind.Field, "ARTIST"),
            new("separator", "Separator", ParamKind.Text, "; "),
        ]),
    ];

    public static ActionSpec Spec(ActionKind kind) => All.First(s => s.Kind == kind);

    public static ActionItem Create(ActionKind kind) =>
        new() { Kind = kind, Params = Spec(kind).Params.ToDictionary(p => p.Key, p => p.Default, StringComparer.OrdinalIgnoreCase) };
}

/// <summary>Saves and loads action groups, one JSON file each, in order.</summary>
public static class ActionStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private sealed record Index(List<string> Order);

    public static List<ActionGroup> Load(string folder)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "actions.json");
        if (!File.Exists(path)) return Defaults();
        try
        {
            return JsonSerializer.Deserialize<List<ActionGroup>>(File.ReadAllText(path), Options) ?? Defaults();
        }
        catch (JsonException)
        {
            return Defaults();
        }
    }

    public static void Save(string folder, IEnumerable<ActionGroup> groups)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "actions.json");
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(groups.ToList(), Options));
        File.Move(temp, path, true);
    }

    public static string ExportGroup(ActionGroup group) => JsonSerializer.Serialize(group, Options);

    public static ActionGroup? ImportGroup(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ActionGroup>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A few useful groups on first run.</summary>
    public static List<ActionGroup> Defaults()
    {
        ActionItem Make(ActionKind kind, params (string Key, string Value)[] p)
        {
            var item = ActionCatalog.Create(kind);
            foreach (var (k, v) in p) item.Params[k] = v;
            return item;
        }
        return
        [
            new ActionGroup
            {
                Name = "Case conversion#&Mixed Case for all fields",
                Enabled = false,
                Actions = [Make(ActionKind.CaseConversion, ("field", "_ALL"), ("mode", "Mixed Case"))],
            },
            new ActionGroup
            {
                Name = "Case conversion#Mixed Case for the &file name",
                Enabled = false,
                Actions = [Make(ActionKind.CaseConversion, ("field", "_FILENAME"), ("mode", "Mixed Case"))],
            },
            new ActionGroup
            {
                Name = "Replace#Underscores with &spaces",
                Enabled = false,
                Actions =
                [
                    Make(ActionKind.Replace, ("field", "_ALL"), ("find", "_"), ("replace", " ")),
                    Make(ActionKind.Replace, ("field", "_FILENAME"), ("find", "_"), ("replace", " ")),
                ],
            },
            new ActionGroup
            {
                Name = "Covers#&Import folder.jpg as front cover",
                Enabled = false,
                Actions = [Make(ActionKind.ImportCover, ("file", "%_folderpath%folder.jpg"))],
            },
            new ActionGroup
            {
                Name = "Covers#&Export front cover to folder.jpg",
                Enabled = false,
                Actions = [Make(ActionKind.ExportCover, ("file", "%_folderpath%folder"))],
            },
            new ActionGroup
            {
                Name = "Clean up#Remove &comments",
                Enabled = false,
                Actions = [Make(ActionKind.RemoveFields, ("fields", "COMMENT"))],
            },
            new ActionGroup
            {
                Name = "Clean up#Guess artist - title from title",
                Enabled = false,
                Actions = [Make(ActionKind.GuessValues, ("source", "%title%"), ("pattern", "%artist% - %title%"))],
            },
        ];
    }
}
