using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Ricochet.Mp3Tag.Services;
using Ricochet.Mp3Tag.Views.Controls;

namespace Ricochet.Mp3Tag.Views.Sheets;

/// <summary>
/// Options (Ctrl+O): a rail of sections on the left, the section on the
/// right. Edits go to a copy of the settings and are applied on OK.
/// </summary>
internal static class OptionsSheet
{
    private static readonly string[] Sections =
        ["General", "Directories", "Files", "Tags", "Tag Panel", "Columns", "Field Values", "Tag Sources", "Playlist", "Tools", "Networking"];

    public static async Task ShowAsync(MainWindow w, string? section = null)
    {
        var s = Clone(w.Vm.Settings);
        var discogs = SourceSheets.DiscogsToken(w);
        var newToken = (string?)null;
        var explorer = ExplorerIntegration.IsEnabled();

        var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        var rail = new StackPanel { Spacing = 4 };
        var built = new Dictionary<string, FrameworkElement>();
        RadioButton? first = null;
        foreach (var name in Sections)
        {
            var tab = new RadioButton { Style = Dialogs.FindStyle("RailTab"), GroupName = "options", Tag = name, Content = new TextBlock { Text = name } };
            tab.Checked += (_, _) =>
            {
                if (!built.TryGetValue(name, out var page)) built[name] = page = Build(name);
                host.Content = new ScrollViewer { Content = page, Height = 520, Padding = new Thickness(0, 0, 14, 0) };
            };
            rail.Children.Add(tab);
            if (name == (section ?? "General")) first = tab;
        }

        FrameworkElement Build(string name) => name switch
        {
            "General" => General(),
            "Directories" => DirectoriesPage(),
            "Files" => FilesPage(),
            "Tags" => TagsPage(),
            "Tag Panel" => PanelPage(),
            "Columns" => ColumnsPage(),
            "Field Values" => FieldValuesPage(),
            "Tag Sources" => SourcesPage(),
            "Playlist" => PlaylistPage(),
            "Tools" => ToolsPage(),
            _ => NetworkPage(),
        };

        StackPanel Page(string title, string? intro = null)
        {
            var page = new StackPanel { Spacing = 12 };
            page.Children.Add(new TextBlock { Style = Dialogs.FindStyle("CardTitleText"), Text = title });
            if (intro is not null) page.Children.Add(Dialogs.Hint(intro));
            return page;
        }

        CheckBox Check(string text, bool value, Action<bool> set)
        {
            var box = new CheckBox { Content = text, IsChecked = value };
            box.Click += (_, _) => set(box.IsChecked == true);
            return box;
        }

        TextBox Text(string value, Action<string> set, string placeholder = "", bool mono = false)
        {
            var box = Dialogs.TextField(value, placeholder, mono);
            box.TextChanged += (_, _) => set(box.Text);
            return box;
        }

        StackPanel General()
        {
            var p = Page("General");
            var dbl = new ComboBox { Width = 260 };
            dbl.Items.Add("Edit the cell");
            dbl.Items.Add("Play the file");
            dbl.SelectedIndex = s.ActionOnDoubleClick == "play" ? 1 : 0;
            dbl.SelectionChanged += (_, _) => s.ActionOnDoubleClick = dbl.SelectedIndex == 1 ? "play" : "edit";
            p.Children.Add(Dialogs.Field("Double-click in the file list", dbl));
            p.Children.Add(Check("Ask to save unsaved changes before opening another folder or closing", s.AskSaveOnLeave, v => s.AskSaveOnLeave = v));
            p.Children.Add(Check("Ask before removing tags", s.ConfirmRemoveTag, v => s.ConfirmRemoveTag = v));
            p.Children.Add(Check("Ask before deleting files", s.ConfirmDeleteFile, v => s.ConfirmDeleteFile = v));
            p.Children.Add(Check("Delete files to the Recycle Bin", s.UseRecycleBin, v => s.UseRecycleBin = v));
            p.Children.Add(Check("Show \"Open with Ricochet MP3TAG\" in Explorer's context menu for folders and audio files", explorer, v => explorer = v));
            var accent = Text(s.Accent, v => s.Accent = v.Trim(), "#1F6FEB", mono: true);
            accent.Width = 160;
            accent.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(Dialogs.Field("Accent colour", accent, "A hex colour such as #1F6FEB. Empty for the default blue. Applies on the next start."));
            return p;
        }

        StackPanel DirectoriesPage()
        {
            var p = Page("Directories");
            p.Children.Add(Check("Start in the last folder that was open", s.StartInLastDirectory, v => s.StartInLastDirectory = v));
            var start = Text(s.StartDirectory, v => s.StartDirectory = v, "C:\\Music");
            var browse = new PillButton { Style = Dialogs.FindStyle("SecondaryButtonSmall"), Content = "Browse…" };
            browse.Click += async (_, _) =>
            {
                var folder = await w.Pickers.FolderAsync();
                if (folder is not null) start.Text = folder;
            };
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(start);
            Grid.SetColumn(browse, 1);
            row.Children.Add(browse);
            p.Children.Add(Dialogs.Field("Otherwise start in", row));
            p.Children.Add(Check("Read subfolders", s.Subfolders, v => s.Subfolders = v));
            p.Children.Add(Dialogs.Field("Only these extensions", Text(s.Extensions, v => s.Extensions = v, "mp3;flac;m4a  (empty: every supported format)", mono: true)));
            var favs = Text(string.Join("\r\n", s.Favorites), v => s.Favorites = Lines(v), "One folder per line");
            favs.AcceptsReturn = true;
            favs.Height = 140;
            p.Children.Add(Dialogs.Field("Favourite folders", favs));
            var clear = new PillButton { Style = Dialogs.FindStyle("GhostButtonSmall"), Content = $"Clear the recent folders ({s.History.Count})" };
            clear.Click += (_, _) =>
            {
                s.History.Clear();
                clear.Content = "Recent folders cleared";
            };
            p.Children.Add(clear);
            return p;
        }

        StackPanel FilesPage()
        {
            var p = Page("Files", "How new file names are made when renaming from the tag.");
            p.Children.Add(Check("Keep the file's modified date when saving tags", s.Tags.KeepFileTimestamp, v => s.Tags.KeepFileTimestamp = v));
            var max = new NumberBox { Value = s.MaxFileNameLength, Minimum = 20, Maximum = 255, Width = 140, HorizontalAlignment = HorizontalAlignment.Left, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
            max.ValueChanged += (_, _) => s.MaxFileNameLength = double.IsNaN(max.Value) ? 250 : (int)max.Value;
            p.Children.Add(Dialogs.Field("Longest file or folder name", max));
            var map = Text(string.Join("\r\n", s.FileNameReplacements.Select(r => $"{r.Key} => {r.Value}")), v =>
            {
                var dict = new Dictionary<string, string>();
                foreach (var line in Lines(v))
                {
                    var i = line.IndexOf("=>", StringComparison.Ordinal);
                    if (i <= 0) continue;
                    var key = line[..i].Trim();
                    if (key.Length > 0) dict[key] = line[(i + 2)..].Trim();
                }
                s.FileNameReplacements = dict;
            }, mono: true);
            map.AcceptsReturn = true;
            map.Height = 170;
            p.Children.Add(Dialogs.Field("Characters not allowed in file names", map, "One per line: \"? =>\" drops a question mark, \": => -\" turns a colon into a dash."));
            return p;
        }

        StackPanel TagsPage()
        {
            var t = s.Tags;
            var p = Page("Tags", "Which tags are written and removed, per kind of file.");
            var version = new ComboBox { Width = 320 };
            version.Items.Add("ID3v2.3, UTF-16");
            version.Items.Add("ID3v2.3, ISO-8859-1");
            version.Items.Add("ID3v2.4, UTF-8");
            version.SelectedIndex = t.Id3v2Version == 4 ? 2 : t.Id3v2Latin1 ? 1 : 0;
            version.SelectionChanged += (_, _) =>
            {
                t.Id3v2Version = version.SelectedIndex == 2 ? 4 : 3;
                t.Id3v2Latin1 = version.SelectedIndex == 1;
                t.Id3v2Utf8 = version.SelectedIndex == 2 || t.Id3v2Utf8;
            };
            p.Children.Add(Dialogs.Field("ID3v2 version", version));
            p.Children.Add(Dialogs.Label("MP3, MP2, AAC"));
            p.Children.Add(Check("Write ID3v2", t.MpegWriteId3v2, v => t.MpegWriteId3v2 = v));
            p.Children.Add(Check("Write ID3v1", t.MpegWriteId3v1, v => t.MpegWriteId3v1 = v));
            p.Children.Add(Check("Write APEv2", t.MpegWriteApe, v => t.MpegWriteApe = v));
            p.Children.Add(Check("Remove ID3v2 when removing tags", t.MpegRemoveId3v2, v => t.MpegRemoveId3v2 = v));
            p.Children.Add(Check("Remove ID3v1 when removing tags", t.MpegRemoveId3v1, v => t.MpegRemoveId3v1 = v));
            p.Children.Add(Check("Remove APEv2 when removing tags", t.MpegRemoveApe, v => t.MpegRemoveApe = v));
            p.Children.Add(Dialogs.Field("Read order", Text(t.MpegReadOrder, v => t.MpegReadOrder = v, "ID3v2,APE,ID3v1", mono: true), "The first of these tags present in a file is the one shown."));
            p.Children.Add(Dialogs.Label("APE, Musepack, WavPack, TAK, TTA, OptimFROG"));
            p.Children.Add(Check("Write APEv2", t.ApeWriteApe, v => t.ApeWriteApe = v));
            p.Children.Add(Check("Write ID3v1", t.ApeWriteId3v1, v => t.ApeWriteId3v1 = v));
            p.Children.Add(Check("Remove ID3v2 when saving", t.ApeRemoveId3v2, v => t.ApeRemoveId3v2 = v));
            p.Children.Add(Dialogs.Label("WAV"));
            p.Children.Add(Check("Write RIFF INFO", t.WavWriteInfo, v => t.WavWriteInfo = v));
            p.Children.Add(Check("Write ID3v2", t.WavWriteId3v2, v => t.WavWriteId3v2 = v));
            p.Children.Add(Dialogs.Label("FLAC"));
            p.Children.Add(Check("Remove ID3 tags from FLAC files when saving", t.FlacRemoveId3, v => t.FlacRemoveId3 = v));
            var padding = new NumberBox { Value = t.Id3v2Padding, Minimum = 0, Maximum = 1_000_000, Width = 160, HorizontalAlignment = HorizontalAlignment.Left, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
            padding.ValueChanged += (_, _) => t.Id3v2Padding = double.IsNaN(padding.Value) ? 0 : (int)padding.Value;
            p.Children.Add(Dialogs.Field("ID3v2 padding (bytes)", padding, "Room left in the tag so the next edit need not rewrite the whole file."));
            return p;
        }

        StackPanel PanelPage()
        {
            var p = Page("Tag Panel", "The fields shown in the Tag Panel, top to bottom. Kind Info shows a format string; Heading starts a group. Half puts two fields on one row.");
            p.Children.Add(RowEditor.Build(s.TagPanel, () => new PanelItem { Label = "New field", Field = "FIELD" },
            [
                RowEditor.Choice<PanelItem>("Kind", 100, ["Field", "Heading", "Info"], i => (int)i.Kind, (i, v) => i.Kind = (PanelItemKind)v),
                RowEditor.Text<PanelItem>("Label", 140, i => i.Label, (i, v) => i.Label = v),
                RowEditor.Text<PanelItem>("Field or format", 170, i => i.Field, (i, v) => i.Field = v, mono: true),
                RowEditor.Flag<PanelItem>("Half", i => i.Half, (i, v) => i.Half = v),
            ]));
            var reset = new PillButton { Style = Dialogs.FindStyle("GhostButtonSmall"), Content = "Back to the default fields" };
            reset.Click += (_, _) =>
            {
                s.TagPanel = AppSettings.DefaultPanel();
                built.Remove("Tag Panel");
                host.Content = new ScrollViewer { Content = built["Tag Panel"] = PanelPage(), Height = 520 };
            };
            p.Children.Add(reset);
            return p;
        }

        StackPanel ColumnsPage()
        {
            var p = Page("Columns", "The file list's columns, left to right. Value is a format string; Sort by, when set, is what the column sorts on; Field makes the cell editable.");
            p.Children.Add(RowEditor.Build(s.Columns, () => new ColumnDef { Name = "New", Value = "%field%" },
            [
                RowEditor.Flag<ColumnDef>("Show", c => c.Visible, (c, v) => c.Visible = v),
                RowEditor.Text<ColumnDef>("Name", 110, c => c.Name, (c, v) => c.Name = v),
                RowEditor.Text<ColumnDef>("Value", 150, c => c.Value, (c, v) => c.Value = v, mono: true),
                RowEditor.Text<ColumnDef>("Sort by", 120, c => c.SortBy, (c, v) => c.SortBy = v, mono: true),
                RowEditor.Text<ColumnDef>("Field", 100, c => c.Field, (c, v) => c.Field = v.ToUpperInvariant(), mono: true),
                RowEditor.Number<ColumnDef>("Width", c => c.Width, (c, v) => c.Width = Math.Max(30, v)),
                RowEditor.Flag<ColumnDef>("Numeric", c => c.Numeric, (c, v) => c.Numeric = v),
            ]));
            var reset = new PillButton { Style = Dialogs.FindStyle("GhostButtonSmall"), Content = "Back to the default columns" };
            reset.Click += (_, _) =>
            {
                s.Columns = AppSettings.DefaultColumns();
                built.Remove("Columns");
                host.Content = new ScrollViewer { Content = built["Columns"] = ColumnsPage(), Height = 520 };
            };
            p.Children.Add(reset);
            return p;
        }

        StackPanel FieldValuesPage()
        {
            var p = Page("Field Values", "Values offered in a Tag Panel field's list, one field per line: FIELD: value; value; value. GENRE without a line here lists the ID3 genres.");
            var box = Text(string.Join("\r\n", s.FieldValues.Select(kv => $"{kv.Key}: {string.Join("; ", kv.Value)}")), v =>
            {
                var dict = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in Lines(v))
                {
                    var i = line.IndexOf(':');
                    if (i <= 0) continue;
                    dict[line[..i].Trim().ToUpperInvariant()] = line[(i + 1)..].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                }
                s.FieldValues = dict;
            }, mono: true);
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.Height = 260;
            p.Children.Add(box);
            return p;
        }

        StackPanel SourcesPage()
        {
            var p = Page("Tag Sources");
            var token = new PasswordBox { PlaceholderText = discogs is null ? "Not set" : "Saved. Type a new token to replace it." };
            token.PasswordChanged += (_, _) => newToken = token.Password;
            var forget = new PillButton { Style = Dialogs.FindStyle("GhostButtonSmall"), Content = "Forget the token", IsEnabled = discogs is not null };
            forget.Click += (_, _) =>
            {
                newToken = string.Empty;
                token.PlaceholderText = "Not set";
                forget.IsEnabled = false;
            };
            p.Children.Add(Dialogs.Field("Discogs personal access token", token, "Kept encrypted with your Windows account (DPAPI). Create one at discogs.com, Settings, Developers."));
            p.Children.Add(forget);
            p.Children.Add(Dialogs.Field("GnuDB user name", Text(s.FreedbUser, v => s.FreedbUser = v.Trim(), "Sent in the GnuDB hello line; any name works")));
            var folder = Text(s.FreedbFolder, v => s.FreedbFolder = v, "A folder with genre subfolders of freedb records");
            p.Children.Add(Dialogs.Field("Local freedb folder (Ctrl+L)", folder));
            p.Children.Add(Check("Resize covers from tag sources", s.TagSourceAdjustCover, v => s.TagSourceAdjustCover = v));
            var size = new NumberBox { Value = s.TagSourceCoverMaxSize, Minimum = 100, Maximum = 4000, Width = 140, HorizontalAlignment = HorizontalAlignment.Left, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
            size.ValueChanged += (_, _) => s.TagSourceCoverMaxSize = double.IsNaN(size.Value) ? 1000 : (int)size.Value;
            p.Children.Add(Dialogs.Field("Largest cover side (pixels)", size));
            var open = new PillButton { Style = Dialogs.FindStyle("GhostButtonSmall"), Content = "Open the Web Source (.src) folder" };
            open.Click += (_, _) => Launcher.Open(AppPaths.Sources);
            p.Children.Add(open);
            return p;
        }

        StackPanel PlaylistPage()
        {
            var o = s.Playlists;
            var p = Page("Playlist");
            p.Children.Add(Dialogs.Field("File name", Text(o.FileNameFormat, v => o.FileNameFormat = v, mono: true)));
            p.Children.Add(Dialogs.Field("Entry title", Text(o.EntryFormat, v => o.EntryFormat = v, mono: true)));
            p.Children.Add(Check("Extended M3U", o.Extended, v => o.Extended = v));
            p.Children.Add(Check("Relative paths", o.RelativePaths, v => o.RelativePaths = v));
            p.Children.Add(Check("Byte order mark in .m3u8", o.WriteBom, v => o.WriteBom = v));
            return p;
        }

        StackPanel ToolsPage()
        {
            var p = Page("Tools", "Programs to run on the selected files from the Tools menu; the first ten get Ctrl+1 to Ctrl+0. Parameters is a format string.");
            p.Children.Add(RowEditor.Build(s.Tools, () => new ToolDef { Name = "New tool" },
            [
                RowEditor.Text<ToolDef>("Name", 120, t => t.Name, (t, v) => t.Name = v),
                RowEditor.Text<ToolDef>("Program", 200, t => t.Path, (t, v) => t.Path = v.Trim('"'), mono: true),
                RowEditor.Text<ToolDef>("Parameters", 150, t => t.Parameters, (t, v) => t.Parameters = v, mono: true),
                RowEditor.Flag<ToolDef>("All at once", t => t.ForAllFiles, (t, v) => t.ForAllFiles = v),
            ]));
            return p;
        }

        StackPanel NetworkPage()
        {
            var p = Page("Networking", "Nothing is sent anywhere unless you start a tag source. There is no telemetry.");
            p.Children.Add(Dialogs.Field("Proxy", Text(s.Proxy, v => s.Proxy = v.Trim(), "http://proxy:8080  (empty: the Windows setting)", mono: true)));
            return p;
        }

        var body = new Grid { ColumnSpacing = 22 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(rail);
        Grid.SetColumn(host, 1);
        body.Children.Add(host);
        if (first is not null) first.IsChecked = true;

        if (await w.Dialogs.ShowAsync(new SheetSpec("OPTIONS", "Options", body, ("Cancel", "SecondaryButton"), ("OK", "PrimaryButton")) { Width = 1000 }) != 1) return;

        // Apply.
        Copy(s, w.Vm.Settings);
        if (newToken is not null) SourceSheets.SetDiscogsToken(w, newToken);
        try
        {
            if (explorer) ExplorerIntegration.Enable(Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Ricochet.Mp3Tag.exe"));
            else if (ExplorerIntegration.IsEnabled()) ExplorerIntegration.Disable();
        }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            w.Vm.Message = "The Explorer menu could not be changed: " + error.Message;
        }
        w.Vm.SettingsChanged();
        w.TagPanel.Build();
        w.FillToolsMenu();
    }

    private static List<string> Lines(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    private static AppSettings Clone(AppSettings settings) =>
        System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(settings, Json.Options), Json.Options) ?? new AppSettings();

    /// <summary>Copies every option onto the live settings object, so the
    /// references the window holds stay valid.</summary>
    private static void Copy(AppSettings from, AppSettings to)
    {
        foreach (var property in typeof(AppSettings).GetProperties().Where(p => p.CanRead && p.CanWrite))
        {
            property.SetValue(to, property.GetValue(from));
        }
    }
}

/// <summary>A small table editor for a list of objects: a row per item with
/// its cells, and buttons to add, remove and reorder.</summary>
internal static class RowEditor
{
    public sealed record Cell<T>(string Header, double Width, Func<T, FrameworkElement> Make);

    public static Cell<T> Text<T>(string header, double width, Func<T, string> get, Action<T, string> set, bool mono = false) =>
        new(header, width, item =>
        {
            var box = Dialogs.TextField(get(item), string.Empty, mono);
            box.TextChanged += (_, _) => set(item, box.Text);
            return box;
        });

    public static Cell<T> Flag<T>(string header, Func<T, bool> get, Action<T, bool> set) =>
        new(header, 64, item =>
        {
            var box = new CheckBox { IsChecked = get(item), MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Center };
            box.Click += (_, _) => set(item, box.IsChecked == true);
            return box;
        });

    public static Cell<T> Number<T>(string header, Func<T, double> get, Action<T, double> set) =>
        new(header, 80, item =>
        {
            var box = Dialogs.TextField(get(item).ToString("0", CultureInfo.InvariantCulture), string.Empty, mono: true);
            box.TextChanged += (_, _) =>
            {
                if (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) set(item, v);
            };
            return box;
        });

    public static Cell<T> Choice<T>(string header, double width, string[] choices, Func<T, int> get, Action<T, int> set) =>
        new(header, width, item =>
        {
            var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var c in choices) box.Items.Add(c);
            box.SelectedIndex = Math.Clamp(get(item), 0, choices.Length - 1);
            box.SelectionChanged += (_, _) => set(item, Math.Max(0, box.SelectedIndex));
            return box;
        });

    public static StackPanel Build<T>(List<T> items, Func<T> create, Cell<T>[] cells)
    {
        var outer = new StackPanel { Spacing = 8 };
        var rows = new StackPanel { Spacing = 6 };
        Grid Line()
        {
            var g = new Grid { ColumnSpacing = 6 };
            foreach (var c in cells) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Width) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            return g;
        }
        var head = Line();
        for (var i = 0; i < cells.Length; i++)
        {
            var label = Dialogs.Label(cells[i].Header);
            Grid.SetColumn(label, i);
            head.Children.Add(label);
        }
        void Fill()
        {
            rows.Children.Clear();
            for (var r = 0; r < items.Count; r++)
            {
                var item = items[r];
                var index = r;
                var line = Line();
                for (var i = 0; i < cells.Length; i++)
                {
                    var element = cells[i].Make(item);
                    Grid.SetColumn(element, i);
                    line.Children.Add(element);
                }
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                buttons.Children.Add(Small("\uE70E", "Move up", () =>
                {
                    if (index == 0) return;
                    (items[index - 1], items[index]) = (items[index], items[index - 1]);
                    Fill();
                }));
                buttons.Children.Add(Small("\uE70D", "Move down", () =>
                {
                    if (index >= items.Count - 1) return;
                    (items[index + 1], items[index]) = (items[index], items[index + 1]);
                    Fill();
                }));
                buttons.Children.Add(Small("\uE711", "Remove", () =>
                {
                    items.RemoveAt(index);
                    Fill();
                }));
                Grid.SetColumn(buttons, cells.Length);
                line.Children.Add(buttons);
                rows.Children.Add(line);
            }
        }
        Fill();
        var add = new PillButton { Style = Dialogs.FindStyle("SecondaryButtonSmall"), Content = "Add", HorizontalAlignment = HorizontalAlignment.Left };
        add.Click += (_, _) =>
        {
            items.Add(create());
            Fill();
        };
        outer.Children.Add(head);
        outer.Children.Add(rows);
        outer.Children.Add(add);
        return outer;
    }

    private static PillButton Small(string glyph, string tip, Action run)
    {
        var b = new PillButton { Style = Dialogs.FindStyle("IconButtonSmall"), Content = new FontIcon { Glyph = glyph, FontSize = 11 } };
        ToolTipService.SetToolTip(b, tip);
        AutomationPropertiesHelper.SetName(b, tip);
        b.Click += (_, _) => run();
        return b;
    }
}
