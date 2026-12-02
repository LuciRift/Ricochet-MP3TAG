using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Shapes;
using Ricochet.Mp3Tag.Design;
using Ricochet.Mp3Tag.Views.Controls;
using Ricochet.Mp3Tag.Views.Sheets;

namespace Ricochet.Mp3Tag.Views.Shell;

/// <summary>
/// The left rail: where the files come from and what to run on them.
/// </summary>
/// <remarks>
/// <para>
/// Expanded, it lists the open folder, recent and favourite folders, the
/// action groups and the tag sources, each one click away. Compact, it is a
/// column of icons whose menus hold the same lists, for a narrow window.
/// </para>
/// <para>
/// It is rebuilt rather than updated: the lists are short, and rebuilding
/// whenever the folder, the favourites or the action groups change keeps it
/// honest without tracking each one.
/// </para>
/// </remarks>
public sealed partial class Rail : Grid
{
    private const int RecentShown = 6;
    private const int ActionsShown = 8;

    private readonly MainWindow _w;
    private readonly StackPanel _list = new();
    private readonly ScrollViewer _scroller;
    private readonly PillButton _toggle;
    private bool _compact;

    public Rail(MainWindow w)
    {
        _w = w;
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _scroller = new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Children.Add(_scroller);

        _toggle = new PillButton { Style = Dialogs.FindStyle("IconButtonSmall"), Margin = new Thickness(0, Tokens.Size("SpaceSm"), 0, 0) };
        _toggle.Click += (_, _) => CompactRequested?.Invoke(this, !_compact);
        SetRow(_toggle, 1);
        Children.Add(_toggle);
        AutomationProperties.SetName(this, "Library");
    }

    /// <summary>Raised when the user asks for the rail to fold or unfold.</summary>
    public event EventHandler<bool>? CompactRequested;

    public bool IsCompact
    {
        get => _compact;
        set
        {
            if (_compact == value && _list.Children.Count > 0) return;
            _compact = value;
            Refresh();
        }
    }

    public void Refresh()
    {
        _list.Children.Clear();
        _list.Spacing = _compact ? Tokens.Size("SpaceXs") : 2;
        _list.HorizontalAlignment = _compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        if (_compact) BuildCompact();
        else BuildFull();

        var tip = (_compact ? "Show the library" : "Fold the library") + " (Ctrl+Shift+L)";
        _toggle.Content = new FontIcon { Glyph = _compact ? "" : "", FontSize = 11 };
        _toggle.HorizontalAlignment = _compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        ToolTipService.SetToolTip(_toggle, tip);
        AutomationProperties.SetName(_toggle, tip);
    }

    // ------------------------------------------------------------ expanded

    private void BuildFull()
    {
        var s = _w.Vm.Settings;
        var current = Normal(_w.Vm.Directory);

        var open = new PillButton { Style = Dialogs.FindStyle("SecondaryButton"), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, Tokens.Size("SpaceLg")) };
        open.Content = Line("", "Open folder");
        ToolTipService.SetToolTip(open, "Change directory (Ctrl+D)");
        open.Click += async (_, _) => await _w.OpenFolderAsync();
        _list.Children.Add(open);

        Section("Folder", null, null, current.Length == 0
            ? new UIElement[] { Note("No folder open. Drop folders or files on the window.") }
            : new UIElement[] { Row("", Leaf(current), current, () => _w.Vm.ReloadAsync(), current: true) });

        var recent = s.History.Where(d => Normal(d) != current).Take(RecentShown).ToList();
        if (recent.Count > 0)
        {
            Section("Recent", null, null, recent.Select(d => (UIElement)Row("", Leaf(d), d, () => Load(d))).ToArray());
        }

        var addFavourite = new PillButton { Style = Dialogs.FindStyle("IconButtonSmall"), Width = 24, Height = 24, Content = new FontIcon { Glyph = "", FontSize = 10 }, IsEnabled = current.Length > 0 };
        ToolTipService.SetToolTip(addFavourite, "Add the open folder to favourites");
        AutomationProperties.SetName(addFavourite, "Add the open folder to favourites");
        addFavourite.Click += (_, _) => AddFavourite();
        Section("Favourites", null, addFavourite, s.Favorites.Count == 0
            ? new UIElement[] { Note("Folders you add with + stay here.") }
            : s.Favorites.Select(d => (UIElement)Row("", Leaf(d), d, () => Load(d))).ToArray());

        var groups = Commands.ActionGroups();
        var actionRows = groups.Take(ActionsShown).Select(g => (UIElement)Row("", g.DisplayName, g.Name.Replace('#', ' '), () => ActionSheets.RunGroupAsync(_w, g))).ToList();
        actionRows.Add(Row("", groups.Count > ActionsShown ? $"All {groups.Count} groups…" : "Manage actions…", "Actions (Alt+6)", () => ActionSheets.ManageAsync(_w), quiet: true));
        Section("Actions", groups.Count > 0 ? groups.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : null, null, actionRows.ToArray());

        Section("Tag sources", null, null,
        [
            Row("", "MusicBrainz", "Look up the album on MusicBrainz", () => SourceSheets.RunAsync(_w, SourceSheets.MusicBrainz())),
            Row("", "Discogs", "Look up the album on Discogs", () => SourceSheets.RunAsync(_w, SourceSheets.Discogs(_w))),
            Row("", "freedb (GnuDB)", "Look up the disc on GnuDB", () => SourceSheets.RunAsync(_w, SourceSheets.Freedb(_w, local: false))),
            Row("", "freedb (local)", "Look up the disc in a local freedb folder (Ctrl+L)", () => SourceSheets.RunAsync(_w, SourceSheets.Freedb(_w, local: true))),
        ]);
    }

    private void Section(string title, string? detail, UIElement? action, UIElement[] rows)
    {
        var body = new StackPanel { Spacing = 2 };
        foreach (var row in rows) body.Children.Add(row);
        var header = new SectionHeader(title) { Collapsible = true, Body = body, Action = action, Padding = new Thickness(Tokens.Size("SpaceMd"), 0, 0, 0) };
        if (detail is not null) header.Detail = detail;
        var group = new StackPanel { Spacing = Tokens.Size("SpaceXs"), Margin = new Thickness(0, 0, 0, Tokens.Size("SpaceLg")) };
        group.Children.Add(header);
        group.Children.Add(body);
        _list.Children.Add(group);
    }

    private Button Row(string glyph, string text, string tip, Func<Task> run, bool current = false, bool quiet = false)
    {
        var button = new Button { Style = (Style)Application.Current.Resources["RailButton"], Content = Line(glyph, text, current) };
        if (quiet) button.Foreground = Dialogs.Find("Fg3Brush");
        ToolTipService.SetToolTip(button, tip);
        AutomationProperties.SetName(button, text);
        button.Click += async (_, _) => await run();
        return button;
    }

    private static Grid Line(string glyph, string text, bool current = false)
    {
        var line = new Grid { ColumnSpacing = Tokens.Size("SpaceMd") };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.Children.Add(new FontIcon { Glyph = glyph, FontSize = 14, Foreground = Dialogs.Find(current ? "AccentStrongBrush" : "Fg3Brush"), VerticalAlignment = VerticalAlignment.Center });
        var label = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center };
        if (current) label.Foreground = Dialogs.Find("FgBrush");
        SetColumn(label, 1);
        line.Children.Add(label);
        if (current)
        {
            var dot = new Ellipse { Width = 6, Height = 6, Fill = Dialogs.Find("AccentBrush"), VerticalAlignment = VerticalAlignment.Center };
            SetColumn(dot, 2);
            line.Children.Add(dot);
        }
        return line;
    }

    private static TextBlock Note(string text) => new()
    {
        Style = Dialogs.FindStyle("MutedText"),
        Text = text,
        Margin = new Thickness(Tokens.Size("SpaceMd"), 2, Tokens.Size("SpaceSm"), 2),
    };

    // ------------------------------------------------------------ compact

    private void BuildCompact()
    {
        var s = _w.Vm.Settings;
        Icon("", "Open folder (Ctrl+D)", () => _ = _w.OpenFolderAsync());
        Icon("", "Recent folders", null, menu =>
        {
            foreach (var d in s.History.Take(12)) menu.Items.Add(Commands.ItemAsync(d, () => Load(d)));
            if (menu.Items.Count == 0) menu.Items.Add(new MenuFlyoutItem { Text = "None yet", IsEnabled = false });
        });
        Icon("", "Favourite folders", null, menu =>
        {
            foreach (var d in s.Favorites) menu.Items.Add(Commands.ItemAsync(d, () => Load(d)));
            if (s.Favorites.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(new MenuFlyoutItem { Text = "Add the open folder", IsEnabled = Normal(_w.Vm.Directory).Length > 0 });
            ((MenuFlyoutItem)menu.Items[^1]).Click += (_, _) => AddFavourite();
        });
        Icon("", "Actions", null, menu => Commands.FillActions(menu.Items, _w, keys: false));
        Icon("", "Tag sources", null, menu => Commands.FillSources(menu.Items, _w, keys: false));
    }

    private void Icon(string glyph, string tip, Action? run, Action<MenuFlyout>? fill = null)
    {
        var button = new PillButton { Style = Dialogs.FindStyle("IconButton"), Content = new FontIcon { Glyph = glyph, FontSize = 15 } };
        ToolTipService.SetToolTip(button, tip);
        AutomationProperties.SetName(button, tip);
        if (fill is not null)
        {
            button.Click += (_, _) =>
            {
                var menu = new MenuFlyout { Placement = FlyoutPlacementMode.RightEdgeAlignedTop };
                fill(menu);
                menu.ShowAt(button);
            };
        }
        else if (run is not null)
        {
            button.Click += (_, _) => run();
        }
        _list.Children.Add(button);
    }

    // ------------------------------------------------------------ helpers

    private Task Load(string folder) => _w.Vm.LoadAsync([folder], add: false);

    private void AddFavourite()
    {
        var dir = _w.Vm.Directory;
        if (!System.IO.Directory.Exists(dir) || _w.Vm.Settings.Favorites.Contains(dir, StringComparer.OrdinalIgnoreCase)) return;
        _w.Vm.Settings.Favorites.Add(dir);
        _w.Vm.SaveSettings();
        _w.Vm.Message = "Added to favourites: " + dir;
        Refresh();
    }

    private static string Normal(string? path) =>
        string.IsNullOrWhiteSpace(path) ? string.Empty : path.TrimEnd('\\', '/');

    private static string Leaf(string path)
    {
        var name = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? path : name;
    }
}
