using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Sources;
using Ricochet.Mp3Tag.Services;
using Ricochet.Mp3Tag.Views.Controls;

namespace Ricochet.Mp3Tag.Views.Sheets;

/// <summary>
/// Tag sources: search, pick a release, match its tracks to the selected
/// files, choose the fields and the cover, then write. Each step is its own
/// sheet with a Back button.
/// </summary>
internal static class SourceSheets
{
    public static ITagSource MusicBrainz() => new MusicBrainzSource();

    public static ITagSource Discogs(MainWindow w) => new DiscogsSource(() => DiscogsToken(w));

    public static ITagSource Freedb(MainWindow w, bool local) =>
        new FreedbSource(() => w.Vm.Selected, () => w.Vm.Settings.FreedbFolder, () => w.Vm.Settings.FreedbUser, local);

    public static ITagSource Script(WebSourceDefinition definition) => new WebSource(definition, _ => null);

    public static string? DiscogsToken(MainWindow w)
    {
        var protectedToken = w.Vm.Settings.DiscogsTokenProtected;
        if (string.IsNullOrEmpty(protectedToken)) return null;
        try
        {
            return SecretProtector.Unprotect(Convert.FromBase64String(protectedToken));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static void SetDiscogsToken(MainWindow w, string? token)
    {
        var blob = string.IsNullOrWhiteSpace(token) ? null : SecretProtector.Protect(token.Trim());
        w.Vm.Settings.DiscogsTokenProtected = blob is null ? string.Empty : Convert.ToBase64String(blob);
        w.Vm.SaveSettings();
    }

    /// <summary>The .src files in the data folder's sources folder.</summary>
    public static List<WebSourceDefinition> LoadScripts()
    {
        var list = new List<WebSourceDefinition>();
        foreach (var path in Directory.EnumerateFiles(AppPaths.Sources, "*.src").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                list.Add(WebSourceDefinition.Load(path));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                AppLog.Write($"Could not read {Path.GetFileName(path)}: {error.Message}");
            }
        }
        return list;
    }

    public static async Task RunAsync(MainWindow w, ITagSource source)
    {
        if (w.TagPanel.HasEdits) w.TagPanel.Apply();
        var files = w.Vm.Selected.ToList();
        if (files.Count == 0)
        {
            await w.Dialogs.MessageAsync("TAG SOURCES", "Select files first", "Select the files of one album, in track order.");
            return;
        }
        if (source is DiscogsSource && string.IsNullOrEmpty(DiscogsToken(w)))
        {
            var token = await w.Dialogs.AskTextAsync("DISCOGS", "Discogs needs a personal access token",
                "Token (from discogs.com, Settings, Developers)", string.Empty);
            if (string.IsNullOrWhiteSpace(token)) return;
            SetDiscogsToken(w, token);
        }

        var first = files[0];
        var artist = first.Fields.First("ALBUMARTIST") is { Length: > 0 } aa ? aa : first.Fields.First("ARTIST");
        var query = new SourceQuery(artist, first.Fields.First("ALBUM"));
        while (true)
        {
            // 1. Search.
            if (source.SearchFields.Count > 0)
            {
                var asked = await AskQueryAsync(w, source, query);
                if (asked is null) return;
                query = asked;
            }
            var results = await Fetch(w, "Searching " + source.Name, c => source.SearchAsync(query, c));
            if (results is null) return;
            if (results.Count == 0)
            {
                await w.Dialogs.MessageAsync("TAG SOURCES", "Nothing found", $"{source.Name} has nothing for \"{query.Combined}\".");
                if (source.SearchFields.Count == 0) return;
                continue;
            }

            // 2. Pick a release.
            while (true)
            {
                var picked = await PickResultAsync(w, source, results);
                if (picked is null) return;
                if (picked.Value.Back)
                {
                    if (source.SearchFields.Count == 0) return;
                    break;
                }
                var release = await Fetch(w, "Reading the release", c => source.GetReleaseAsync(picked.Value.Result!, c));
                if (release is null) continue;

                // 3. Match and write.
                var outcome = await MatchAsync(w, source, release, files);
                if (outcome == Outcome.Back) continue;
                return;
            }
        }
    }

    private static async Task<T?> Fetch<T>(MainWindow w, string what, Func<CancellationToken, Task<T>> work) where T : class
    {
        try
        {
            return await w.Vm.RunAsync(what, (_, cancel) => work(cancel).GetAwaiter().GetResult());
        }
        catch (Exception error)
        {
            await w.Dialogs.MessageAsync("TAG SOURCES", what + " failed", error.Message);
            return null;
        }
    }

    private static async Task<SourceQuery?> AskQueryAsync(MainWindow w, ITagSource source, SourceQuery query)
    {
        var boxes = new List<TextBox>();
        var body = new StackPanel { Spacing = 12 };
        var initial = new[] { query.Artist, query.Album, query.Free };
        for (var i = 0; i < source.SearchFields.Count; i++)
        {
            var box = Dialogs.TextField(i < initial.Length ? initial[i] : string.Empty, source.SearchFields[i]);
            boxes.Add(box);
            body.Children.Add(Dialogs.Field(source.SearchFields[i], box));
        }
        var pick = await w.Dialogs.ShowAsync(new SheetSpec("TAG SOURCES", "Search " + source.Name, body, ("Cancel", "SecondaryButton"), ("Search", "PrimaryButton"))
        {
            Focus = boxes.FirstOrDefault(),
            Hook = finish =>
            {
                foreach (var b in boxes)
                {
                    b.KeyDown += (_, e) =>
                    {
                        if (e.Key == Windows.System.VirtualKey.Enter) finish(1);
                    };
                }
            },
        });
        if (pick != 1) return null;
        string Box(int i) => i < boxes.Count ? boxes[i].Text.Trim() : string.Empty;
        return new SourceQuery(Box(0), Box(1), Box(2));
    }

    private static async Task<(bool Back, SearchResult? Result)?> PickResultAsync(MainWindow w, ITagSource source, List<SearchResult> results)
    {
        var list = new ListView { SelectionMode = ListViewSelectionMode.Single, Height = 400 };
        foreach (var r in results)
        {
            var line = new StackPanel { Spacing = 1, Padding = new Thickness(4, 4, 4, 4) };
            line.Children.Add(new TextBlock { Text = r.Title, Style = Dialogs.FindStyle("BodyText"), Foreground = Dialogs.Find("FgBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            line.Children.Add(new TextBlock { Text = string.Join(" · ", new[] { r.Artist, r.Year, r.Details }.Where(s => !string.IsNullOrWhiteSpace(s))), Style = Dialogs.FindStyle("HintText"), TextTrimming = TextTrimming.CharacterEllipsis });
            list.Items.Add(line);
        }
        list.SelectedIndex = 0;
        var body = new GlassPanel { Style = Dialogs.FindStyle("InsetPanel"), Padding = new Thickness(4), Content = list };
        var pick = await w.Dialogs.ShowAsync(new SheetSpec("TAG SOURCES", $"{source.Name}: {results.Count} results", body,
            ("Cancel", "SecondaryButton"), ("Back", "SecondaryButton"), ("Next", "PrimaryButton"))
        {
            Width = 720,
            Hook = finish => list.DoubleTapped += (_, _) => finish(2),
        });
        return pick switch
        {
            1 => (true, null),
            2 when list.SelectedIndex >= 0 => (false, results[list.SelectedIndex]),
            _ => null,
        };
    }

    private enum Outcome
    {
        Done,
        Back,
    }

    private static async Task<Outcome> MatchAsync(MainWindow w, ITagSource source, Release release, List<AudioFile> selection)
    {
        var files = selection.ToList();
        var trackList = new StackPanel { Spacing = 2 };
        var fileList = new ListView { SelectionMode = ListViewSelectionMode.Single, Height = 360 };
        void FillFiles(int select)
        {
            fileList.Items.Clear();
            for (var i = 0; i < files.Count; i++)
            {
                fileList.Items.Add(new TextBlock
                {
                    Text = $"{i + 1}. {files[i].FileName}  ({Core.Scripting.Format.Duration(files[i].Info.Duration)})",
                    FontSize = 12.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = Dialogs.Find(i < release.Tracks.Count ? "FgBrush" : "Fg3Brush"),
                });
            }
            fileList.SelectedIndex = Math.Clamp(select, -1, files.Count - 1);
        }
        FillFiles(0);
        for (var i = 0; i < release.Tracks.Count; i++)
        {
            var t = release.Tracks[i];
            var number = t.First("TRACK") is { Length: > 0 } n ? n : (i + 1).ToString();
            trackList.Children.Add(new TextBlock
            {
                Text = $"{number}. {t.First("TITLE")}" + (t.First("_LENGTH") is { Length: > 0 } len ? $"  ({len})" : string.Empty),
                FontSize = 12.5,
                Padding = new Thickness(4, 6, 4, 6),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = Dialogs.Find(i < files.Count ? "FgBrush" : "Fg3Brush"),
            });
        }
        var up = new PillButton { Style = Dialogs.FindStyle("IconButtonSmall"), Content = new FontIcon { Glyph = "", FontSize = 12 } };
        var down = new PillButton { Style = Dialogs.FindStyle("IconButtonSmall"), Content = new FontIcon { Glyph = "", FontSize = 12 } };
        ToolTipService.SetToolTip(up, "Move the file up");
        ToolTipService.SetToolTip(down, "Move the file down");
        void Move(int delta)
        {
            var i = fileList.SelectedIndex;
            var j = i + delta;
            if (i < 0 || j < 0 || j >= files.Count) return;
            (files[i], files[j]) = (files[j], files[i]);
            FillFiles(j);
        }
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);
        var byName = new PillButton { Style = Dialogs.FindStyle("GhostButtonSmall"), Content = "Order by file name" };
        byName.Click += (_, _) =>
        {
            files.Sort((a, b) => Core.Export.NaturalComparer.Instance.Compare(a.FileName, b.FileName));
            FillFiles(0);
        };
        var moveRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        moveRow.Children.Add(up);
        moveRow.Children.Add(down);
        moveRow.Children.Add(byName);

        // Which fields to write.
        var names = ReleaseApplier.FieldNames(release).Where(n => !n.StartsWith('_')).ToList();
        var checks = new List<CheckBox>();
        var fieldsPanel = new StackPanel { Spacing = 2 };
        foreach (var name in names)
        {
            var sample = release.Album.First(name) is { Length: > 0 } a ? a : release.Tracks.Select(t => t.First(name)).FirstOrDefault(v => v.Length > 0) ?? string.Empty;
            var check = new CheckBox { Content = $"{name}: {sample}", IsChecked = true, Tag = name, FontSize = 12.5 };
            checks.Add(check);
            fieldsPanel.Children.Add(check);
        }

        // The cover.
        var useCover = new CheckBox { Content = "Use the cover", IsChecked = release.CoverUrls.Count > 0, IsEnabled = release.CoverUrls.Count > 0 };
        var coverImage = new Image { Width = 140, Height = 140, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };
        byte[]? coverData = null;
        if (release.CoverUrls.Count > 0)
        {
            _ = Task.Run(async () =>
            {
                var data = await Web.DownloadAsync(release.CoverUrls[0], CancellationToken.None);
                w.DispatcherQueue.TryEnqueue(async () =>
                {
                    coverData = data;
                    if (data is not null) await TagPanel.SetImageAsync(coverImage, data);
                    else useCover.Content = "The cover could not be downloaded";
                });
            });
        }

        var left = new StackPanel { Spacing = 8 };
        left.Children.Add(Dialogs.Label("Files (in this order)"));
        left.Children.Add(new GlassPanel { Style = Dialogs.FindStyle("InsetPanel"), Padding = new Thickness(4), Content = fileList });
        left.Children.Add(moveRow);
        var middle = new StackPanel { Spacing = 8 };
        middle.Children.Add(Dialogs.Label($"Tracks of the release ({release.Tracks.Count})"));
        middle.Children.Add(new GlassPanel { Style = Dialogs.FindStyle("InsetPanel"), Padding = new Thickness(8), Content = new ScrollViewer { Content = trackList, Height = 356 } });
        var right = new StackPanel { Spacing = 8 };
        right.Children.Add(Dialogs.Label("Fields to write"));
        right.Children.Add(new ScrollViewer { Content = fieldsPanel, Height = 210 });
        right.Children.Add(useCover);
        right.Children.Add(coverImage);

        var body = new Grid { ColumnSpacing = 18 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        body.Children.Add(left);
        Grid.SetColumn(middle, 1);
        body.Children.Add(middle);
        Grid.SetColumn(right, 2);
        body.Children.Add(right);

        var footer = Dialogs.Hint(files.Count == release.Tracks.Count
            ? $"{files.Count} files and {release.Tracks.Count} tracks."
            : $"{files.Count} files but {release.Tracks.Count} tracks: files past the last track get only the album fields.");
        var pick = await w.Dialogs.ShowAsync(new SheetSpec("TAG SOURCES", $"{source.Name}: {release.Album.First("ARTIST")} - {release.Album.First("ALBUM")}", body,
            ("Cancel", "SecondaryButton"), ("Back", "SecondaryButton"), ("Save", "PrimaryButton"))
        {
            Width = 1060,
            FooterLeft = footer,
        });
        if (pick == 1) return Outcome.Back;
        if (pick != 2) return Outcome.Done;

        var enabled = new HashSet<string>(checks.Where(c => c.IsChecked == true).Select(c => (string)c.Tag), StringComparer.OrdinalIgnoreCase);
        CoverArt? cover = null;
        if (useCover.IsChecked == true && coverData is not null)
        {
            var data = coverData;
            if (w.Vm.Settings.TagSourceAdjustCover && CoverProcessor.Instance.Adjust(data, w.Vm.Settings.TagSourceCoverMaxSize, "jpg", 90, true) is { } adjusted)
            {
                data = adjusted.Data;
            }
            cover = new CoverArt(data, CoverArt.Sniff(data));
        }
        var index = files.Select((f, i) => (f, i)).ToDictionary(p => p.f, p => p.i);
        await w.Vm.EditAsync(source.Name, files, f =>
        {
            ReleaseApplier.Apply(f, release, index[f], enabled, cover);
            return true;
        });
        return Outcome.Done;
    }
}
