using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Ricochet.Mp3Tag.Core.Converters;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Services;

namespace Ricochet.Mp3Tag.Views.Sheets;

/// <summary>
/// The converters: Tag - Filename, Filename - Tag, Filename - Filename,
/// Text file - Tag, Tag - Tag, and the auto-numbering wizard. Each shows a
/// live preview of the selected files before anything is written.
/// </summary>
internal static class ConverterSheets
{
    private static async Task<IReadOnlyList<AudioFile>?> SelectionAsync(MainWindow w)
    {
        var files = w.Vm.Selected;
        if (files.Count > 0) return files;
        await w.Dialogs.MessageAsync("CONVERT", "Select files first", "Select the files to convert in the list. Ctrl+A selects them all.");
        return null;
    }

    private static string Count(int n) => n == 1 ? "1 file" : $"{n} files";

    public static async Task TagToFilenameAsync(MainWindow w)
    {
        var files = await SelectionAsync(w);
        if (files is null) return;
        var s = w.Vm.Settings;
        var history = SettingsStore.History(s, "TagToFilename", "%artist% - %title%", "%track% - %title%", "%albumartist%\\%album%\\$num(%track%,2) %title%");
        var box = Dialogs.HistoryBox(history, history[0]);
        var preview = new SheetParts.Preview("Current file name", "New file name");
        var rules = w.Vm.NameRules();
        void Update()
        {
            try
            {
                preview.Show(Converter.PreviewTagToFilename(files, SheetParts.BoxText(box), rules, w.Vm.Session.WorkingDirectory));
            }
            catch (Exception error)
            {
                preview.Error(error.Message);
            }
        }
        var later = SheetParts.Debounce(box, Update);
        SheetParts.OnChange(box, later);
        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(Dialogs.Field("Format string", SheetParts.WithHelper(box, false),
            "A backslash makes folders: %albumartist%\\%album%\\%track% %title%. The extension is kept."));
        body.Children.Add(preview.Element);
        Update();
        if (await Show(w, "TAG - FILENAME", $"Rename {Count(files.Count)} from the tag", body, box) != 1) return;
        var format = SheetParts.BoxText(box);
        SettingsStore.Remember(s, "TagToFilename", format);
        w.Vm.SaveSettings();
        await w.Vm.OperateAsync("Renaming", "renamed", files, (_, _) => Converter.ApplyTagToFilename(w.Vm.Session, files, format));
    }

    public static async Task FilenameToTagAsync(MainWindow w)
    {
        var files = await SelectionAsync(w);
        if (files is null) return;
        var s = w.Vm.Settings;
        var history = SettingsStore.History(s, "FilenameToTag", "%artist% - %title%", "%track% - %artist% - %title%", "%artist%\\%album%\\%track% %title%");
        var box = Dialogs.HistoryBox(history, history[0]);
        var preview = new SheetParts.Preview("File name", "Fields");
        void Update()
        {
            try
            {
                preview.Show(Converter.PreviewFilenameToTag(files, SheetParts.BoxText(box)));
            }
            catch (Exception error)
            {
                preview.Error(error.Message);
            }
        }
        SheetParts.OnChange(box, SheetParts.Debounce(box, Update));
        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(Dialogs.Field("Format string", SheetParts.WithHelper(box, true),
            "Describe the file name with fields: %artist% - %title%. %dummy% skips a part; \\ reaches into the folder names."));
        body.Children.Add(preview.Element);
        Update();
        if (await Show(w, "FILENAME - TAG", $"Fill the tag of {Count(files.Count)} from the file name", body, box) != 1) return;
        var pattern = SheetParts.BoxText(box);
        SettingsStore.Remember(s, "FilenameToTag", pattern);
        w.Vm.SaveSettings();
        await w.Vm.OperateAsync("Filename - Tag", "saved", files, (_, _) => Converter.ApplyFilenameToTag(w.Vm.Session, files, pattern));
    }

    public static async Task FilenameToFilenameAsync(MainWindow w)
    {
        var files = await SelectionAsync(w);
        if (files is null) return;
        var s = w.Vm.Settings;
        var sources = SettingsStore.History(s, "FilenameToFilenameSource", "%artist% - %title%", "%track% %title%");
        var targets = SettingsStore.History(s, "FilenameToFilenameTarget", "%title% - %artist%", "$num(%track%,2) %title%");
        var source = Dialogs.HistoryBox(sources, sources[0]);
        var target = Dialogs.HistoryBox(targets, targets[0]);
        var preview = new SheetParts.Preview("Current file name", "New file name");
        var rules = w.Vm.NameRules();
        void Update()
        {
            try
            {
                preview.Show(Converter.PreviewFilenameToFilename(files, SheetParts.BoxText(source), SheetParts.BoxText(target), rules));
            }
            catch (Exception error)
            {
                preview.Error(error.Message);
            }
        }
        var later = SheetParts.Debounce(source, Update);
        SheetParts.OnChange(source, later);
        SheetParts.OnChange(target, later);
        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(Dialogs.Field("Pattern for the current name", SheetParts.WithHelper(source, true)));
        body.Children.Add(Dialogs.Field("New name", SheetParts.WithHelper(target, false)));
        body.Children.Add(preview.Element);
        Update();
        if (await Show(w, "FILENAME - FILENAME", $"Rename {Count(files.Count)} from their current names", body, source) != 1) return;
        var from = SheetParts.BoxText(source);
        var to = SheetParts.BoxText(target);
        SettingsStore.Remember(s, "FilenameToFilenameSource", from);
        SettingsStore.Remember(s, "FilenameToFilenameTarget", to);
        w.Vm.SaveSettings();
        await w.Vm.OperateAsync("Renaming", "renamed", files, (_, _) => Converter.ApplyFilenameToFilename(w.Vm.Session, files, from, to));
    }

    public static async Task TextToTagAsync(MainWindow w)
    {
        var files = await SelectionAsync(w);
        if (files is null) return;
        var s = w.Vm.Settings;
        var patterns = SettingsStore.History(s, "TextToTag", "%title%", "%track%. %title%", "%artist% - %title%");
        var box = Dialogs.HistoryBox(patterns, patterns[0]);
        var source = new TextBox
        {
            Style = Dialogs.FindStyle("MonoFieldBox"),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            Height = 130,
            PlaceholderText = "One line per file, in list order. Paste a track list, or open a text file.",
        };
        ScrollViewer.SetVerticalScrollBarVisibility(source, ScrollBarVisibility.Auto);
        var open = new Controls.PillButton { Style = Dialogs.FindStyle("SecondaryButtonSmall"), Content = "Open text file…" };
        open.Click += async (_, _) =>
        {
            var path = await w.Pickers.OpenFileAsync([".txt", ".csv", ".cue", ".nfo", ".m3u", ".m3u8"]);
            if (path is not null) source.Text = Core.Actions.ActionRunner.ReadText(path);
        };
        var paste = new Controls.PillButton { Style = Dialogs.FindStyle("GhostButtonSmall"), Content = "Paste" };
        paste.Click += async (_, _) =>
        {
            var view = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
            if (view.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)) source.Text = await view.GetTextAsync();
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(open);
        buttons.Children.Add(paste);

        var preview = new SheetParts.Preview("Line", "Fields");
        void Update()
        {
            try
            {
                preview.Show(Converter.PreviewTextToTag(files, Converter.SplitLines(source.Text), SheetParts.BoxText(box)));
            }
            catch (Exception error)
            {
                preview.Error(error.Message);
            }
        }
        var later = SheetParts.Debounce(box, Update);
        SheetParts.OnChange(box, later);
        source.TextChanged += (_, _) => later();
        var body = new StackPanel { Spacing = 14 };
        var text = Dialogs.Field("Text", source);
        text.Children.Add(buttons);
        body.Children.Add(text);
        body.Children.Add(Dialogs.Field("Format string", SheetParts.WithHelper(box, true), "How each line reads, for example %track%. %title%."));
        body.Children.Add(preview.Element);
        Update();
        if (await Show(w, "TEXT FILE - TAG", $"Fill the tag of {Count(files.Count)} from text", body, box, 760) != 1) return;
        var pattern = SheetParts.BoxText(box);
        var lines = Converter.SplitLines(source.Text);
        SettingsStore.Remember(s, "TextToTag", pattern);
        w.Vm.SaveSettings();
        await w.Vm.OperateAsync("Text file - Tag", "saved", files, (_, _) => Converter.ApplyTextToTag(w.Vm.Session, files, lines, pattern));
    }

    public static async Task TagToTagAsync(MainWindow w)
    {
        var files = await SelectionAsync(w);
        if (files is null) return;
        var s = w.Vm.Settings;
        var fieldHistory = SettingsStore.History(s, "TagToTagField", "TITLE", "ARTIST", "ALBUM", "ALBUMARTIST", "COMMENT", "TRACK");
        var formats = SettingsStore.History(s, "TagToTagFormat", "$caps(%title%)", "%artist% - %title%", "$num(%track%,2)");
        var field = Dialogs.HistoryBox(fieldHistory, fieldHistory[0]);
        var box = Dialogs.HistoryBox(formats, formats[0]);
        var preview = new SheetParts.Preview("Current value", "New value");
        void Update()
        {
            try
            {
                preview.Show(Converter.PreviewTagToTag(files, SheetParts.BoxText(field).Split(';')[0].Trim(), SheetParts.BoxText(box)));
            }
            catch (Exception error)
            {
                preview.Error(error.Message);
            }
        }
        var later = SheetParts.Debounce(box, Update);
        SheetParts.OnChange(box, later);
        SheetParts.OnChange(field, later);
        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(Dialogs.Field("Field", field, "Several fields: separate them with semicolons. _FILENAME renames."));
        body.Children.Add(Dialogs.Field("Format string", SheetParts.WithHelper(box, false)));
        body.Children.Add(preview.Element);
        Update();
        if (await Show(w, "TAG - TAG", $"Set a field in {Count(files.Count)}", body, box) != 1) return;
        var target = SheetParts.BoxText(field).Trim();
        var format = SheetParts.BoxText(box);
        SettingsStore.Remember(s, "TagToTagField", target);
        SettingsStore.Remember(s, "TagToTagFormat", format);
        w.Vm.SaveSettings();
        var counters = files.Select((f, i) => (f, i)).ToDictionary(p => p.f, p => p.i + 1);
        var names = target.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        await w.Vm.EditAsync("Tag - Tag", files, f =>
        {
            var value = Core.Scripting.Script.Run(format, new Core.Scripting.ScriptContext(f) { Counter = counters[f] });
            foreach (var name in names)
            {
                if (value.Length == 0 && !name.StartsWith('_')) f.Fields.Remove(name);
                else f.Fields.SetJoined(name, value);
            }
            return true;
        });
    }

    public static async Task AutoNumberAsync(MainWindow w)
    {
        var files = await SelectionAsync(w);
        if (files is null) return;
        var o = w.Vm.Settings.AutoNumber;
        NumberBox Number(int value, int min = 0) => new()
        {
            Value = value,
            Minimum = min,
            Maximum = 9999,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Width = 120,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        CheckBox Check(string text, bool value) => new() { Content = text, IsChecked = value };
        var begin = Number(o.BeginTrack, 0);
        var digits = Number(o.TrackDigits, 1);
        var totalTracks = Check("Save the total number of tracks (track/total)", o.SaveTotalTracks);
        var writeDisc = Check("Write disc numbers", o.WriteDiscNumber);
        var beginDisc = Number(o.BeginDisc, 0);
        var discDigits = Number(o.DiscDigits, 1);
        var totalDiscs = Check("Save the total number of discs", o.SaveTotalDiscs);
        var perFolder = Check("New disc when the folder changes", o.NextDiscOnDirectoryChange);
        var perField = Check("New disc when this changes:", o.NextDiscOnFieldChange);
        var discField = Dialogs.TextField(o.DiscField, "%album%", mono: true);
        var reset = Check("Start the track numbers again on each disc", o.ResetTrackOnNextDisc);
        var preview = new SheetParts.Preview("File", "Track · Disc");

        AutoNumberOptions Read() => new()
        {
            BeginTrack = (int)begin.Value,
            TrackDigits = (int)digits.Value,
            SaveTotalTracks = totalTracks.IsChecked == true,
            WriteDiscNumber = writeDisc.IsChecked == true,
            BeginDisc = (int)beginDisc.Value,
            DiscDigits = (int)discDigits.Value,
            SaveTotalDiscs = totalDiscs.IsChecked == true,
            NextDiscOnDirectoryChange = perFolder.IsChecked == true,
            NextDiscOnFieldChange = perField.IsChecked == true,
            DiscField = discField.Text,
            ResetTrackOnNextDisc = reset.IsChecked == true,
        };
        void Update() => preview.Show(Converter.PreviewAutoNumber(files, Read()));
        foreach (var n in new[] { begin, digits, beginDisc, discDigits }) n.ValueChanged += (_, _) => Update();
        foreach (var c in new[] { totalTracks, writeDisc, totalDiscs, perFolder, perField, reset })
        {
            c.Checked += (_, _) => Update();
            c.Unchecked += (_, _) => Update();
        }
        discField.TextChanged += (_, _) => Update();

        var tracks = new Grid { ColumnSpacing = 16 };
        tracks.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tracks.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tracks.Children.Add(Dialogs.Field("Begin at", begin));
        var d = Dialogs.Field("Digits", digits);
        Grid.SetColumn(d, 1);
        tracks.Children.Add(d);
        var discs = new Grid { ColumnSpacing = 16 };
        discs.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        discs.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        discs.Children.Add(Dialogs.Field("First disc", beginDisc));
        var dd = Dialogs.Field("Disc digits", discDigits);
        Grid.SetColumn(dd, 1);
        discs.Children.Add(dd);

        var left = new StackPanel { Spacing = 10 };
        left.Children.Add(Dialogs.Label("Track numbers"));
        left.Children.Add(tracks);
        left.Children.Add(totalTracks);
        left.Children.Add(Dialogs.Label("Disc numbers"));
        left.Children.Add(writeDisc);
        left.Children.Add(discs);
        left.Children.Add(totalDiscs);
        left.Children.Add(perFolder);
        left.Children.Add(perField);
        left.Children.Add(discField);
        left.Children.Add(reset);

        var body = new Grid { ColumnSpacing = 24 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(left);
        Grid.SetColumn(preview.Element, 1);
        body.Children.Add(preview.Element);
        Update();
        if (await Show(w, "AUTO-NUMBERING", $"Number {Count(files.Count)} in list order", body, null, 860) != 1) return;
        var options = Read();
        w.Vm.Settings.AutoNumber = options;
        w.Vm.SaveSettings();
        await w.Vm.OperateAsync("Numbering", "saved", files, (_, _) => Converter.ApplyAutoNumber(w.Vm.Session, files, options));
    }

    private static Task<int> Show(MainWindow w, string eyebrow, string title, FrameworkElement body, Control? focus, double width = 680) =>
        w.Dialogs.ShowAsync(new SheetSpec(eyebrow, title, body, ("Cancel", "SecondaryButton"), ("OK", "PrimaryButton"))
        {
            Width = width,
            Focus = focus,
            Hook = finish =>
            {
                if (focus is not null)
                {
                    focus.KeyDown += (_, e) =>
                    {
                        if (e.Key == Windows.System.VirtualKey.Enter && !Keys.Ctrl) finish(1);
                    };
                }
            },
        });
}
