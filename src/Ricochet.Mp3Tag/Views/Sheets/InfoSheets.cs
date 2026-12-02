using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Scripting;
using Ricochet.Mp3Tag.Services;
using Ricochet.Mp3Tag.ViewModels;
using Ricochet.Mp3Tag.Views.Controls;

namespace Ricochet.Mp3Tag.Views.Sheets;

/// <summary>Read-only sheets: file properties, a cover full size, keyboard
/// shortcuts, the format string reference, the log, About.</summary>
internal static class InfoSheets
{
    private static Task Close(MainWindow w, string eyebrow, string title, FrameworkElement body, double width = 620) =>
        w.Dialogs.ShowAsync(new SheetSpec(eyebrow, title, body, ("Close", "PrimaryButton")) { Width = width });

    public static async Task CoverPreviewAsync(MainWindow w, CoverArt cover)
    {
        var image = new Image { Stretch = Stretch.Uniform, MaxHeight = 620, MaxWidth = 720 };
        await TagPanel.SetImageAsync(image, cover.Data, 0);
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(image);
        body.Children.Add(Dialogs.Hint($"{CoverArt.TypeName(cover.Type)} · {cover.MimeType} · {cover.Width}×{cover.Height} · {Format.Size(cover.Data.Length)}"
            + (cover.Description.Length > 0 ? " · " + cover.Description : string.Empty)));
        await Close(w, "COVER", "Cover", body, 760);
    }

    public static async Task PropertiesAsync(MainWindow w)
    {
        var file = w.Vm.Selected.FirstOrDefault();
        if (file is null) return;
        var c = new ScriptContext(file);
        var rows = new (string, string)[]
        {
            ("File", file.Path),
            ("Size", $"{Format.Size(file.Size)} ({file.Size:N0} bytes)"),
            ("Created", file.Created.ToString("g")),
            ("Modified", file.Modified.ToString("g")),
            ("Codec", file.Info.Codec),
            ("Length", c.Resolve("_length") + $" ({file.Info.Duration.TotalSeconds:0.###} s)"),
            ("Bitrate", file.Info.Bitrate > 0 ? $"{file.Info.Bitrate} kbit/s{(file.Info.Vbr ? " (VBR)" : string.Empty)}" : string.Empty),
            ("Sample rate", file.Info.SampleRate > 0 ? $"{file.Info.SampleRate} Hz" : string.Empty),
            ("Channels", file.Info.Channels > 0 ? $"{file.Info.Channels}{(file.Info.Mode.Length > 0 ? " · " + file.Info.Mode : string.Empty)}" : string.Empty),
            ("Bits per sample", file.Info.BitsPerSample > 0 ? file.Info.BitsPerSample.ToString() : string.Empty),
            ("Encoder", file.Info.Tool),
            ("Video", file.Info.VideoWidth > 0 ? $"{file.Info.VideoWidth}×{file.Info.VideoHeight} {file.Info.VideoCodec}" : string.Empty),
            ("Tags", file.TagTypes),
            ("Tag read", file.TagRead),
            ("Tag size", file.TagSize > 0 ? Format.Size(file.TagSize) : string.Empty),
            ("ID3v2 encoding", file.Id3v2Encoding),
            ("Pictures", file.Covers.Count.ToString()),
            ("Chapters", file.Chapters > 0 ? file.Chapters.ToString() : string.Empty),
            ("Problem", file.Error ?? string.Empty),
        };
        var grid = new Grid { ColumnSpacing = 18, RowSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var r = 0;
        foreach (var (label, value) in rows.Where(x => x.Item2.Length > 0))
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = Dialogs.Label(label);
            Grid.SetRow(l, r);
            grid.Children.Add(l);
            var v = new TextBlock { Text = value, Style = Dialogs.FindStyle("BodyText"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            Grid.SetRow(v, r);
            Grid.SetColumn(v, 1);
            grid.Children.Add(v);
            r++;
        }
        var open = new PillButton { Style = Dialogs.FindStyle("GhostButtonSmall"), Content = "Show in Explorer", HorizontalAlignment = HorizontalAlignment.Left };
        open.Click += (_, _) => Launcher.ShowInExplorer(file.Path);
        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(new ScrollViewer { Content = grid, MaxHeight = 520 });
        body.Children.Add(open);
        await Close(w, "PROPERTIES", file.FileName, body, 640);
    }

    private static readonly (string Keys, string What)[] Shortcuts =
    [
        ("Ctrl+D", "Change directory"),
        ("Ctrl+Shift+D", "Add directory"),
        ("F5", "Refresh"),
        ("Ctrl+S", "Save"),
        ("Ctrl+Z / Ctrl+Y", "Undo / Redo"),
        ("Ctrl+A / Ctrl+I", "Select all / Invert selection"),
        ("Ctrl+F", "Find"),
        ("F3", "Filter"),
        ("Ctrl+C / Ctrl+V", "Copy / paste tag"),
        ("Del", "Remove tag"),
        ("Ctrl+Del", "Delete files"),
        ("Ctrl+Shift+R", "Remove from list"),
        ("Alt+T", "Extended tags"),
        ("Alt+Enter", "File properties"),
        ("Enter / Ctrl+P", "Play"),
        ("F2", "Edit the cell"),
        ("Alt+Up / Alt+Down", "Move files up / down"),
        ("Alt+1 … Alt+5", "Tag - Filename, Filename - Tag, Filename - Filename, Text file - Tag, Tag - Tag"),
        ("Ctrl+K", "Auto-numbering wizard"),
        ("Alt+6 / Alt+7", "Actions / Actions (Quick)"),
        ("Ctrl+L", "freedb (local)"),
        ("Ctrl+E", "Export"),
        ("Ctrl+Shift+P", "Create playlist"),
        ("Ctrl+Shift+E", "Open containing folder"),
        ("Ctrl+Q", "Show or hide the Tag Panel"),
        ("Ctrl+1 … Ctrl+0", "Tools"),
        ("Ctrl+O", "Options"),
        ("Ctrl+Space", "Insert a field or function in a format string box"),
    ];

    public static async Task ShortcutsAsync(MainWindow w)
    {
        var grid = new Grid { ColumnSpacing = 18, RowSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < Shortcuts.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock { Text = Shortcuts[i].Keys, Style = Dialogs.FindStyle("MonoText"), Foreground = Dialogs.Find("FgBrush") };
            Grid.SetRow(k, i);
            grid.Children.Add(k);
            var t = new TextBlock { Text = Shortcuts[i].What, Style = Dialogs.FindStyle("BodyText"), TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(t, i);
            Grid.SetColumn(t, 1);
            grid.Children.Add(t);
        }
        await Close(w, "HELP", "Keyboard shortcuts", new ScrollViewer { Content = grid, MaxHeight = 560 }, 640);
    }

    public static async Task FunctionsAsync(MainWindow w)
    {
        var text = new TextBlock
        {
            Style = Dialogs.FindStyle("MonoText"),
            Foreground = Dialogs.Find("FgBrush"),
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.Wrap,
            Text = "Fields: %title%, %artist%, %album% … any field in the tag.\n"
                + "Placeholders: " + string.Join(", ", SheetParts.CommonPlaceholders.Select(p => $"%{p}%")) + "\n\n"
                + "[ … ] shows its contents only if a field inside has a value.\n"
                + "'text' is literal: '%' or '$' or '['.\n\n"
                + "Functions:\n" + string.Join("\n", Functions.Catalogue.Select(f => "  " + f.Usage)),
        };
        await Close(w, "HELP", "Format strings", new ScrollViewer { Content = text, MaxHeight = 560 }, 700);
    }

    public static async Task LogAsync(MainWindow w)
    {
        var text = new TextBlock
        {
            Style = Dialogs.FindStyle("MonoText"),
            Foreground = Dialogs.Find("FgBrush"),
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.Wrap,
            Text = AppLog.Lines.Count == 0 ? "Nothing logged yet." : string.Join("\n", AppLog.Lines),
        };
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(Dialogs.Hint("The log is kept in memory for this session only."));
        body.Children.Add(new ScrollViewer { Content = text, MaxHeight = 480 });
        await Close(w, "HELP", "Log", body, 760);
    }

    public static async Task AboutAsync(MainWindow w)
    {
        var body = new StackPanel { Spacing = 14 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        head.Children.Add(new Image { Width = 64, Height = 64, Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/app-256.png")) });
        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        lines.Children.Add(new TextBlock { Style = Dialogs.FindStyle("CardTitleText"), Text = "Ricochet MP3TAG" });
        lines.Children.Add(new TextBlock { Style = Dialogs.FindStyle("MutedText"), Text = $"Version {MainViewModel.Version}" });
        head.Children.Add(lines);
        body.Children.Add(head);
        body.Children.Add(Dialogs.Body("A tag editor for audio files: MP3, FLAC, Ogg, Opus, M4A, WMA, WAV, AIFF, APE, WavPack, Musepack, TAK, TTA, OptimFROG, DSF and Matroska. Open source, no account, no telemetry."));
        body.Children.Add(Dialogs.Hint("Tags are read and written with TagLibSharp (LGPL-2.1). Online lookups use MusicBrainz, the Cover Art Archive, Discogs and GnuDB only when you start them. Fonts: Archivo, Geist and Geist Mono (OFL)."));
        body.Children.Add(Dialogs.Hint("Data folder: " + AppPaths.Folder));
        await Close(w, "ABOUT", "About", body, 560);
    }
}
