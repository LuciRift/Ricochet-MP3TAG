using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Ricochet.Mp3Tag.Core.Converters;
using Ricochet.Mp3Tag.Core.Scripting;
using Ricochet.Mp3Tag.Views.Controls;

namespace Ricochet.Mp3Tag.Views.Sheets;

/// <summary>Pieces the sheets share: the format string helper menu and the
/// before and after preview.</summary>
internal static class SheetParts
{
    public static readonly string[] CommonFields =
    [
        "title", "artist", "album", "albumartist", "track", "discnumber", "year", "genre", "comment", "composer",
        "conductor", "publisher", "bpm", "isrc", "copyright", "encodedby", "lyricist", "originalartist", "mood",
    ];

    public static readonly string[] CommonPlaceholders =
    [
        "_filename", "_filename_ext", "_directory", "_parent_directory", "_folderpath", "_path", "_extension",
        "_counter", "_length", "_bitrate", "_codec", "_samplerate", "_file_size", "_file_mod_date", "_tag", "_covers",
    ];

    /// <summary>
    /// The {} button beside a format string box: fields, placeholders and
    /// functions, inserted at the end of the box. Ctrl+Space in the box opens
    /// it too.
    /// </summary>
    public static PillButton Helper(ComboBox box, bool matching)
    {
        var button = new PillButton { Style = Dialogs.FindStyle("IconButtonSmall"), Content = new TextBlock { Text = "{ }", FontSize = 12 } };
        ToolTipService.SetToolTip(button, "Insert a field or function (Ctrl+Space)");
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        void Insert(string text)
        {
            box.Text += text;
            box.Focus(FocusState.Programmatic);
        }
        var fields = new MenuFlyoutSubItem { Text = "Fields" };
        foreach (var f in CommonFields) fields.Items.Add(MenuItem($"%{f}%", () => Insert($"%{f}%")));
        menu.Items.Add(fields);
        if (matching)
        {
            menu.Items.Add(MenuItem("%dummy% (skip a part)", () => Insert("%dummy%")));
            menu.Items.Add(MenuItem("\\ (a folder level)", () => Insert("\\")));
        }
        else
        {
            var placeholders = new MenuFlyoutSubItem { Text = "Placeholders" };
            foreach (var p in CommonPlaceholders) placeholders.Items.Add(MenuItem($"%{p}%", () => Insert($"%{p}%")));
            menu.Items.Add(placeholders);
            var functions = new MenuFlyoutSubItem { Text = "Functions" };
            foreach (var group in Functions.Catalogue.GroupBy(f => char.ToUpperInvariant(f.Name[0])))
            {
                var sub = new MenuFlyoutSubItem { Text = group.Key.ToString() };
                foreach (var (_, usage) in group) sub.Items.Add(MenuItem(usage, () => Insert(usage)));
                functions.Items.Add(sub);
            }
            menu.Items.Add(functions);
            menu.Items.Add(MenuItem("[ ] (only if a field inside has a value)", () => Insert("[ ]")));
        }
        button.Flyout = menu;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Space && Keys.Ctrl)
            {
                e.Handled = true;
                menu.ShowAt(button);
            }
        };
        return button;
    }

    private static MenuFlyoutItem MenuItem(string text, Action run)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => run();
        return item;
    }

    /// <summary>A box and its helper button side by side.</summary>
    public static Grid WithHelper(ComboBox box, bool matching)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(box);
        var helper = Helper(box, matching);
        Grid.SetColumn(helper, 1);
        grid.Children.Add(helper);
        return grid;
    }

    /// <summary>The before and after list under a converter's box.</summary>
    public sealed class Preview
    {
        private readonly StackPanel _rows = new() { Spacing = 2 };
        private readonly TextBlock _summary = new();

        public Preview(string beforeLabel, string afterLabel)
        {
            _summary.Style = Dialogs.FindStyle("HintText");
            var head = new Grid { ColumnSpacing = 12, Padding = new Thickness(12, 0, 12, 4) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.Children.Add(Dialogs.Label(beforeLabel));
            var after = Dialogs.Label(afterLabel);
            Grid.SetColumn(after, 1);
            head.Children.Add(after);

            var panel = new GlassPanel { Style = Dialogs.FindStyle("InsetPanel"), Padding = new Thickness(0, 10, 0, 10) };
            var inner = new StackPanel { Spacing = 4 };
            inner.Children.Add(head);
            inner.Children.Add(new ScrollViewer { Content = _rows, Height = 240, Padding = new Thickness(12, 0, 12, 0) });
            panel.Content = inner;

            Element = new StackPanel { Spacing = 8 };
            ((StackPanel)Element).Children.Add(panel);
            ((StackPanel)Element).Children.Add(_summary);
        }

        public FrameworkElement Element { get; }

        public void Show(IReadOnlyList<PreviewRow> rows)
        {
            _rows.Children.Clear();
            foreach (var row in rows.Take(200))
            {
                var line = new Grid { ColumnSpacing = 12 };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.Children.Add(Cell(row.Before, "Fg2Brush"));
                var changed = row.Before != row.After;
                var after = Cell(row.After, !row.Ok ? "BadBrush" : changed ? "FgBrush" : "Fg3Brush");
                Grid.SetColumn(after, 1);
                line.Children.Add(after);
                _rows.Children.Add(line);
            }
            var changes = rows.Count(r => r.Ok && r.Before != r.After);
            var problems = rows.Count(r => !r.Ok);
            _summary.Text = $"{changes} of {rows.Count} will change" + (problems > 0 ? $", {problems} cannot be matched" : string.Empty)
                + (rows.Count > 200 ? " (first 200 shown)" : string.Empty);
        }

        public void Error(string message)
        {
            _rows.Children.Clear();
            _summary.Text = message;
        }

        private static TextBlock Cell(string text, string brush) => new()
        {
            Text = text,
            FontSize = 12.5,
            Foreground = Dialogs.Find(brush),
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontFamily = (FontFamily)Application.Current.Resources["MonoFont"],
        };
    }

    /// <summary>Runs an update a moment after the last keystroke.</summary>
    public static Action Debounce(DependencyObject owner, Action update)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            update();
        };
        return () =>
        {
            timer.Stop();
            timer.Start();
        };
    }

    public static string BoxText(ComboBox box) => box.Text ?? string.Empty;

    /// <summary>An editable combo box's text changes either by typing or by
    /// picking from its list.</summary>
    public static void OnChange(ComboBox box, Action changed)
    {
        box.TextSubmitted += (_, _) => changed();
        box.SelectionChanged += (s, _) =>
        {
            if (box.SelectedItem is string value) box.Text = value;
            changed();
        };
        box.KeyUp += (_, _) => changed();
    }
}
