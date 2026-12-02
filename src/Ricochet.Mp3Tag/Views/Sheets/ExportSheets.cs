using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Ricochet.Mp3Tag.Core.Actions;
using Ricochet.Mp3Tag.Core.Export;
using Ricochet.Mp3Tag.Core.Playlists;
using Ricochet.Mp3Tag.Services;
using Ricochet.Mp3Tag.Views.Controls;

namespace Ricochet.Mp3Tag.Views.Sheets;

/// <summary>Export (templates over the files) and playlists.</summary>
internal static class ExportSheets
{
    private static List<string> Templates() =>
        Directory.EnumerateFiles(AppPaths.Export, "*.mte").Select(Path.GetFileNameWithoutExtension).OfType<string>()
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    public static async Task ExportAsync(MainWindow w)
    {
        var s = w.Vm.Settings.Export;
        var list = new ListView { SelectionMode = ListViewSelectionMode.Single, Height = 260 };
        void FillTemplates(string? select)
        {
            list.Items.Clear();
            foreach (var t in Templates()) list.Items.Add(t);
            list.SelectedItem = list.Items.Contains(select ?? string.Empty) ? select : list.Items.FirstOrDefault();
        }
        FillTemplates(s.Template);

        var fileName = Dialogs.TextField(s.FileName, "Empty: the name the template asks for, in the current folder", mono: true);
        var append = new CheckBox { Content = "Append to the file if it exists", IsChecked = s.Append };
        var open = new CheckBox { Content = "Open the file afterwards", IsChecked = s.OpenAfter };
        var selected = new CheckBox { Content = "Selected files only", IsChecked = s.SelectedOnly };
        var bom = new CheckBox { Content = "Write a byte order mark (UTF-8 BOM)", IsChecked = s.WriteBom };
        var perFile = Dialogs.TextField(string.Empty, "Optional: one file per %album%, for example", mono: true);

        var edit = new PillButton { Style = Dialogs.FindStyle("GhostButtonSmall"), Content = "Edit" };
        edit.Click += (_, _) =>
        {
            if (list.SelectedItem is string t) Launcher.Open(Path.Combine(AppPaths.Export, t + ".mte"));
        };
        var copy = new PillButton { Style = Dialogs.FindStyle("GhostButtonSmall"), Content = "Duplicate" };
        copy.Click += (_, _) =>
        {
            if (list.SelectedItem is not string t) return;
            var source = Path.Combine(AppPaths.Export, t + ".mte");
            var n = 2;
            string target;
            do target = Path.Combine(AppPaths.Export, $"{t} ({n++}).mte");
            while (File.Exists(target));
            File.Copy(source, target);
            FillTemplates(Path.GetFileNameWithoutExtension(target));
        };
        var folder = new PillButton { Style = Dialogs.FindStyle("GhostButtonSmall"), Content = "Open folder" };
        folder.Click += (_, _) => Launcher.Open(AppPaths.Export);
        var templateButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        templateButtons.Children.Add(edit);
        templateButtons.Children.Add(copy);
        templateButtons.Children.Add(folder);

        var left = new StackPanel { Spacing = 10 };
        left.Children.Add(Dialogs.Label("Template"));
        left.Children.Add(new GlassPanel { Style = Dialogs.FindStyle("InsetPanel"), Padding = new Thickness(4), Content = list });
        left.Children.Add(templateButtons);

        var right = new StackPanel { Spacing = 12 };
        right.Children.Add(Dialogs.Field("File name", fileName, "A format string; a relative name goes in the current folder."));
        right.Children.Add(Dialogs.Field("One file per", perFile));
        right.Children.Add(append);
        right.Children.Add(bom);
        right.Children.Add(selected);
        right.Children.Add(open);

        var body = new Grid { ColumnSpacing = 22 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(left);
        Grid.SetColumn(right, 1);
        body.Children.Add(right);

        if (await w.Dialogs.ShowAsync(new SheetSpec("EXPORT", "Export a list of the files", body, ("Cancel", "SecondaryButton"), ("Export", "PrimaryButton")) { Width = 760 }) != 1) return;
        if (list.SelectedItem is not string template) return;
        s.Template = template;
        s.FileName = fileName.Text;
        s.Append = append.IsChecked == true;
        s.OpenAfter = open.IsChecked == true;
        s.SelectedOnly = selected.IsChecked == true;
        s.WriteBom = bom.IsChecked == true;
        w.Vm.SaveSettings();

        var files = s.SelectedOnly && w.Vm.Selected.Count > 0 ? w.Vm.Selected : w.Vm.Rows.Select(r => r.File).ToList();
        if (files.Count == 0) return;
        var text = ActionRunner.ReadText(Path.Combine(AppPaths.Export, template + ".mte"));
        var request = new ExportRequest { FileName = s.FileName, Append = s.Append, WriteBom = s.WriteBom, OneFilePer = perFile.Text };
        var target = Directory.Exists(w.Vm.Directory) ? w.Vm.Directory : files[0].Directory;
        var written = await w.Vm.RunAsync("Exporting", (_, _) => ExportEngine.Export(text, files, request, target));
        if (written is null) return;
        w.Vm.Message = written.Count == 1 ? "Exported to " + written[0] : $"Exported {written.Count} files";
        if (s.OpenAfter && written.Count > 0) Launcher.Open(written[0]);
    }

    public static async Task PlaylistAsync(MainWindow w)
    {
        var o = w.Vm.Settings.Playlists;
        var files = w.Vm.SelectedOrAll;
        if (files.Count == 0) return;
        var name = Dialogs.TextField(o.FileNameFormat, "%_directory%.m3u8", mono: true);
        var entry = Dialogs.TextField(o.EntryFormat, "%artist% - %title%", mono: true);
        var extended = new CheckBox { Content = "Extended M3U (#EXTINF lines with length and title)", IsChecked = o.Extended };
        var relative = new CheckBox { Content = "Relative paths", IsChecked = o.RelativePaths };
        var perFolder = new CheckBox { Content = "One playlist per folder", IsChecked = false };
        var bom = new CheckBox { Content = "Write a byte order mark in .m3u8 files", IsChecked = o.WriteBom };
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(Dialogs.Body(w.Vm.Selected.Count > 0 ? $"A playlist of the {files.Count} selected files, in list order." : $"A playlist of all {files.Count} files in the list, in list order."));
        body.Children.Add(Dialogs.Field("Playlist file name", name, "A format string from the first file. .m3u8 is UTF-8; .m3u is ANSI."));
        body.Children.Add(Dialogs.Field("Entry title", entry));
        body.Children.Add(extended);
        body.Children.Add(relative);
        body.Children.Add(perFolder);
        body.Children.Add(bom);
        if (await w.Dialogs.ShowAsync(new SheetSpec("PLAYLIST", "Create a playlist", body, ("Cancel", "SecondaryButton"), ("Create", "PrimaryButton")) { Width = 560 }) != 1) return;
        o.FileNameFormat = name.Text;
        o.EntryFormat = entry.Text;
        o.Extended = extended.IsChecked == true;
        o.RelativePaths = relative.IsChecked == true;
        o.WriteBom = bom.IsChecked == true;
        w.Vm.SaveSettings();
        var each = perFolder.IsChecked == true;
        var written = await w.Vm.RunAsync("Writing playlist", (_, _) =>
            each ? PlaylistWriter.WritePerFolder(o, files) : new List<string> { PlaylistWriter.Write(o, files, PlaylistWriter.ResolveName(o, files[0])) });
        if (written is null) return;
        w.Vm.Message = written.Count == 1 ? "Playlist written: " + written[0] : $"{written.Count} playlists written";
    }
}
