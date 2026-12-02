using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Services;
using Ricochet.Mp3Tag.Views.Controls;

namespace Ricochet.Mp3Tag.Views.Sheets;

/// <summary>Find (Ctrl+F) and Extended Tags (Alt+T).</summary>
internal static class ToolSheets
{
    public static async Task FindAsync(MainWindow w)
    {
        var s = w.Vm.Settings;
        var history = SettingsStore.History(s, "Find");
        var box = Dialogs.HistoryBox(history, history.FirstOrDefault() ?? string.Empty);
        var fields = SettingsStore.History(s, "FindField", "All fields", "TITLE", "ARTIST", "ALBUM", "_FILENAME");
        var field = Dialogs.HistoryBox(fields, fields[0]);
        var matchCase = new CheckBox { Content = "Match case" };
        var whole = new CheckBox { Content = "Whole words only" };
        var regex = new CheckBox { Content = "Regular expression" };
        var within = new CheckBox { Content = "Search the selected files only", IsChecked = false, IsEnabled = w.Vm.Selected.Count > 1 };
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(Dialogs.Field("Find", box));
        body.Children.Add(Dialogs.Field("In", field));
        body.Children.Add(matchCase);
        body.Children.Add(whole);
        body.Children.Add(regex);
        body.Children.Add(within);
        var pick = await w.Dialogs.ShowAsync(new SheetSpec("FIND", "Find files", body, ("Cancel", "SecondaryButton"), ("Select matches", "PrimaryButton"))
        {
            Focus = box,
            Hook = finish => box.KeyDown += (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter) finish(1);
            },
        });
        if (pick != 1) return;
        var text = box.Text ?? string.Empty;
        var where = (field.Text ?? string.Empty).Trim();
        if (text.Length == 0) return;
        SettingsStore.Remember(s, "Find", text);
        SettingsStore.Remember(s, "FindField", where);
        w.Vm.SaveSettings();

        Regex pattern;
        try
        {
            var source = regex.IsChecked == true ? text : Regex.Escape(text);
            if (whole.IsChecked == true) source = $@"\b{source}\b";
            pattern = new Regex(source, (matchCase.IsChecked == true ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }
        catch (ArgumentException error)
        {
            await w.Dialogs.MessageAsync("FIND", "That expression is not valid", error.Message);
            return;
        }
        var all = where.Length == 0 || where.Equals("All fields", StringComparison.OrdinalIgnoreCase);
        IEnumerable<string> Values(AudioFile f)
        {
            if (all) return f.Fields.Flatten().Select(x => x.Value).Append(f.FileName);
            if (where.Equals("_FILENAME", StringComparison.OrdinalIgnoreCase)) return [f.FileName];
            return f.Fields.Get(where);
        }
        var scope = within.IsChecked == true ? w.Vm.Selected : w.Vm.Rows.Select(r => r.File).ToList();
        var found = scope.Where(f => Values(f).Any(v => pattern.IsMatch(v))).ToList();
        w.SelectFiles(found);
        w.Vm.Message = found.Count == 0 ? $"\"{text}\" was not found" : $"Found \"{text}\" in {(found.Count == 1 ? "1 file" : found.Count + " files")}";
    }

    private sealed class FieldRow
    {
        public string OriginalName { get; init; } = string.Empty;

        public string OriginalValue { get; init; } = string.Empty;

        public required TextBox Name { get; init; }

        public required TextBox Value { get; init; }

        public bool Removed { get; set; }
    }

    public static async Task ExtendedTagsAsync(MainWindow w)
    {
        if (w.TagPanel.HasEdits) w.TagPanel.Apply();
        var files = w.Vm.Selected;
        if (files.Count == 0)
        {
            await w.Dialogs.MessageAsync("EXTENDED TAGS", "Select files first", "Select one or more files to see every field in their tags.");
            return;
        }
        var names = files.SelectMany(f => f.Fields.Names).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var rows = new List<FieldRow>();
        var list = new StackPanel { Spacing = 6 };
        void AddRow(string name, string value, bool fresh)
        {
            var nameBox = Dialogs.TextField(name, "FIELD", mono: true);
            nameBox.Width = 200;
            nameBox.CharacterCasing = CharacterCasing.Upper;
            var valueBox = Dialogs.TextField(value, files.Count > 1 && !fresh ? TagPanel.Keep : string.Empty);
            valueBox.AcceptsReturn = value.Contains('\n');
            valueBox.TextWrapping = TextWrapping.Wrap;
            var row = new FieldRow { OriginalName = fresh ? string.Empty : name, OriginalValue = value, Name = nameBox, Value = valueBox };
            rows.Add(row);
            var remove = new PillButton { Style = Dialogs.FindStyle("IconButtonSmall"), Content = new FontIcon { Glyph = "", FontSize = 11 } };
            ToolTipService.SetToolTip(remove, "Remove this field");
            var line = new Grid { ColumnSpacing = 8 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.Children.Add(nameBox);
            Grid.SetColumn(valueBox, 1);
            line.Children.Add(valueBox);
            Grid.SetColumn(remove, 2);
            line.Children.Add(remove);
            remove.Click += (_, _) =>
            {
                row.Removed = true;
                list.Children.Remove(line);
            };
            list.Children.Add(line);
        }
        foreach (var name in names)
        {
            var values = files.Select(f => f.Fields.Joined(name)).Distinct().ToList();
            AddRow(name, values.Count == 1 ? values[0] : string.Empty, false);
        }
        var add = new PillButton { Style = Dialogs.FindStyle("SecondaryButtonSmall"), Content = "Add field" };
        add.Click += (_, _) => AddRow(string.Empty, string.Empty, true);

        // Covers: every picture in the first file, with its type.
        var covers = files[0].Covers.Select(c => c.Clone()).ToList();
        var sameCovers = files.All(f => string.Join("|", f.Covers.Select(c => c.Hash)) == string.Join("|", covers.Select(c => c.Hash)));
        var coverList = new StackPanel { Spacing = 8 };
        var coversChanged = false;
        void FillCovers()
        {
            coverList.Children.Clear();
            if (!sameCovers)
            {
                coverList.Children.Add(Dialogs.Hint("The selected files have different covers. Adding a cover here replaces them all."));
            }
            foreach (var cover in sameCovers ? covers : [])
            {
                var image = new Image { Width = 56, Height = 56, Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill };
                _ = TagPanel.SetImageAsync(image, cover.Data);
                var type = new ComboBox { Width = 210 };
                foreach (var t in Enum.GetValues<CoverType>()) type.Items.Add(CoverArt.TypeName(t));
                type.SelectedIndex = (int)cover.Type;
                type.SelectionChanged += (_, _) =>
                {
                    cover.Type = (CoverType)type.SelectedIndex;
                    coversChanged = true;
                };
                var description = Dialogs.TextField(cover.Description, "Description");
                description.TextChanged += (_, _) =>
                {
                    cover.Description = description.Text;
                    coversChanged = true;
                };
                var info = Dialogs.Hint($"{cover.MimeType} · {cover.Width}×{cover.Height} · {Core.Scripting.Format.Size(cover.Data.Length)}");
                var remove = new PillButton { Style = Dialogs.FindStyle("IconButtonSmall"), Content = new FontIcon { Glyph = "", FontSize = 12 } };
                ToolTipService.SetToolTip(remove, "Remove this picture");
                remove.Click += (_, _) =>
                {
                    covers.Remove(cover);
                    coversChanged = true;
                    FillCovers();
                };
                var save = new PillButton { Style = Dialogs.FindStyle("IconButtonSmall"), Content = new FontIcon { Glyph = "", FontSize = 12 } };
                ToolTipService.SetToolTip(save, "Save this picture to a file");
                save.Click += async (_, _) =>
                {
                    var path = await w.Pickers.SaveFileAsync("cover." + cover.Extension);
                    if (path is not null) await File.WriteAllBytesAsync(path, cover.Data);
                };
                var meta = new StackPanel { Spacing = 6 };
                var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                top.Children.Add(type);
                top.Children.Add(save);
                top.Children.Add(remove);
                meta.Children.Add(top);
                meta.Children.Add(description);
                meta.Children.Add(info);
                var line = new Grid { ColumnSpacing = 12 };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.Children.Add(new Border { CornerRadius = new CornerRadius(8), Child = image, VerticalAlignment = VerticalAlignment.Top });
                Grid.SetColumn(meta, 1);
                line.Children.Add(meta);
                coverList.Children.Add(line);
            }
        }
        FillCovers();
        var addCover = new PillButton { Style = Dialogs.FindStyle("SecondaryButtonSmall"), Content = "Add picture…" };
        addCover.Click += async (_, _) =>
        {
            var path = await w.Pickers.OpenFileAsync([".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp"]);
            if (path is null) return;
            var data = await File.ReadAllBytesAsync(path);
            var mime = CoverArt.Sniff(data);
            if (!mime.StartsWith("image/", StringComparison.Ordinal)) return;
            if (!sameCovers)
            {
                covers.Clear();
                sameCovers = true;
            }
            covers.Add(new CoverArt(data, mime, covers.Any(c => c.Type == CoverType.FrontCover) ? CoverType.Other : CoverType.FrontCover));
            coversChanged = true;
            FillCovers();
        };

        var fieldsPane = new StackPanel { Spacing = 10 };
        fieldsPane.Children.Add(Dialogs.Label("Fields"));
        fieldsPane.Children.Add(new ScrollViewer { Content = list, Height = 420, Padding = new Thickness(0, 0, 12, 0) });
        fieldsPane.Children.Add(add);
        fieldsPane.Children.Add(Dialogs.Hint("Several values in one field are separated with \\\\. A value left empty where the files differ is kept as it is."));
        var coversPane = new StackPanel { Spacing = 10 };
        coversPane.Children.Add(Dialogs.Label("Pictures"));
        coversPane.Children.Add(new ScrollViewer { Content = coverList, Height = 420 });
        coversPane.Children.Add(addCover);

        var body = new Grid { ColumnSpacing = 22 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
        body.Children.Add(fieldsPane);
        Grid.SetColumn(coversPane, 1);
        body.Children.Add(coversPane);

        var title = files.Count == 1 ? files[0].FileName : $"{files.Count} files";
        if (await w.Dialogs.ShowAsync(new SheetSpec("EXTENDED TAGS", title, body, ("Cancel", "SecondaryButton"), ("Save", "PrimaryButton")) { Width = 1000 }) != 1) return;

        var many = files.Count > 1;
        await w.Vm.EditAsync("Extended tags", files, f =>
        {
            foreach (var row in rows)
            {
                var name = row.Name.Text.Trim().ToUpperInvariant();
                if (row.Removed)
                {
                    if (row.OriginalName.Length > 0) f.Fields.Remove(row.OriginalName);
                    continue;
                }
                if (name.Length == 0) continue;
                var renamed = row.OriginalName.Length > 0 && !row.OriginalName.Equals(name, StringComparison.OrdinalIgnoreCase);
                var valueChanged = row.Value.Text != row.OriginalValue;
                if (renamed)
                {
                    if (valueChanged || !many) f.Fields.Remove(row.OriginalName);
                    else f.Fields.Rename(row.OriginalName, name);
                }
                // Where the files differ an untouched empty box keeps each value.
                if (!valueChanged && !(renamed && !many)) continue;
                if (row.Value.Text.Length == 0) f.Fields.Remove(name);
                else f.Fields.SetJoined(name, row.Value.Text.Replace("\r\n", "\n").Replace('\r', '\n'));
            }
            if (coversChanged) f.Covers = covers.Select(c => c.Clone()).ToList();
            return true;
        });
    }
}
