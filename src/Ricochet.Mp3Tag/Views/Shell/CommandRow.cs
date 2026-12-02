using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Ricochet.Mp3Tag.Design;
using Ricochet.Mp3Tag.Views.Controls;
using Ricochet.Mp3Tag.Views.Sheets;

namespace Ricochet.Mp3Tag.Views.Shell;

/// <summary>
/// The command bar over the file list: labelled commands in groups on the
/// left, the filter on the right.
/// </summary>
/// <remarks>
/// <para>
/// It folds in steps as the window narrows rather than scrolling commands
/// out of sight: first the labels go (the tooltips keep them), then the
/// less used groups move into a More menu, then the filter field shrinks.
/// </para>
/// <para>
/// Commands that need files are disabled while nothing is selected, so a
/// click never ends in "Select files first".
/// </para>
/// </remarks>
public sealed partial class CommandRow : Grid
{
    private readonly MainWindow _w;
    private readonly StackPanel _commands = new() { Orientation = Orientation.Horizontal, Spacing = Tokens.Size("SpaceXs"), VerticalAlignment = VerticalAlignment.Center };
    private readonly CommandButton _save;
    private readonly CommandButton _undo;
    private readonly CommandButton _redo;
    private readonly CommandButton _convert;
    private readonly CommandButton _actions;
    private readonly CommandButton _sources;
    private readonly CommandButton _export;
    private readonly CommandButton _tags;
    private readonly CommandButton _more;
    private readonly Border _divider2;
    private readonly FrameworkElement _filter;
    private int _level = -1;

    public CommandRow(MainWindow w, FrameworkElement filter)
    {
        _w = w;
        _filter = filter;
        ColumnSpacing = Tokens.Size("SpaceMd");
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        AutomationProperties.SetName(this, "Commands");

        _save = Command("", "Save", "Save (Ctrl+S)", () => w.TagPanel.SaveAsync());
        _undo = Command("", "Undo", "Undo (Ctrl+Z)", () => w.Vm.UndoAsync());
        _redo = Command("", "Redo", "Redo (Ctrl+Y)", () => w.Vm.RedoAsync());
        _undo.IsCompact = true;
        _redo.IsCompact = true;
        _convert = Menu("", "Convert", m => Commands.FillConvert(m.Items, w, keys: false));
        _actions = Menu("", "Actions", m => Commands.FillActions(m.Items, w, keys: false));
        _sources = Menu("", "Tag sources", m => Commands.FillSources(m.Items, w, keys: false));
        _tags = Menu("", "Tags", FillTags);
        _export = Menu("", "Export", m => Commands.FillExport(m.Items, w));
        _more = Menu("", "More", FillMore);
        _divider2 = Divider();

        _commands.Children.Add(_save);
        _commands.Children.Add(_undo);
        _commands.Children.Add(_redo);
        _commands.Children.Add(Divider());
        _commands.Children.Add(_convert);
        _commands.Children.Add(_actions);
        _commands.Children.Add(_sources);
        _commands.Children.Add(_divider2);
        _commands.Children.Add(_tags);
        _commands.Children.Add(_export);
        _commands.Children.Add(_more);
        Children.Add(_commands);

        SetColumn(filter, 1);
        Children.Add(filter);

        SizeChanged += (_, e) => Fold(e.NewSize.Width);
        w.Vm.SelectionChanged += (_, _) => SyncEnabled();
        w.Vm.FilesChanged += (_, _) => SyncEnabled();
        w.Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ViewModels.MainViewModel.UndoText) or nameof(ViewModels.MainViewModel.UnsavedCount)) SyncEnabled();
        };
        SyncEnabled();
    }

    // ------------------------------------------------------------ building

    private static CommandButton Command(string glyph, string label, string tip, Func<Task> run)
    {
        var button = new CommandButton(glyph, label);
        ToolTipService.SetToolTip(button, tip);
        button.Click += async (_, _) => await run();
        return button;
    }

    /// <summary>A command whose menu is filled each time it opens, so the
    /// action groups and web sources are always current.</summary>
    private static CommandButton Menu(string glyph, string label, Action<MenuFlyout> fill)
    {
        var menu = new MenuFlyout();
        menu.Opening += (_, _) => fill(menu);
        return new CommandButton(glyph, label) { Menu = menu };
    }

    private static Border Divider() => new()
    {
        Width = 1,
        Height = 20,
        Margin = new Thickness(Tokens.Size("SpaceSm"), 0, Tokens.Size("SpaceSm"), 0),
        Background = Dialogs.Find("LineSoftBrush"),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private void FillTags(MenuFlyout menu)
    {
        menu.Items.Clear();
        menu.Items.Add(Commands.ItemAsync("Extended tags…", () => ToolSheets.ExtendedTagsAsync(_w), keyText: "Alt+T"));
        menu.Items.Add(Commands.ItemAsync("Find…", () => ToolSheets.FindAsync(_w), keyText: "Ctrl+F"));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Commands.Item("Copy tag", _w.CopyTags, keyText: "Ctrl+C"));
        menu.Items.Add(Commands.ItemAsync("Paste tag", _w.PasteTagsAsync, keyText: "Ctrl+V"));
        menu.Items.Add(Commands.ItemAsync("Remove tag", () => _w.Vm.RemoveTagsAsync(), keyText: "Del"));
    }

    /// <summary>What did not fit, then the things that always live here.</summary>
    private void FillMore(MenuFlyout menu)
    {
        menu.Items.Clear();
        if (_level >= 2)
        {
            var sources = new MenuFlyoutSubItem { Text = "Tag sources" };
            Commands.FillSources(sources.Items, _w, keys: false);
            var tags = new MenuFlyoutSubItem { Text = "Tags" };
            var tagMenu = new MenuFlyout();
            FillTags(tagMenu);
            foreach (var item in tagMenu.Items.ToList())
            {
                tagMenu.Items.Remove(item);
                tags.Items.Add(item);
            }
            var export = new MenuFlyoutSubItem { Text = "Export" };
            Commands.FillExport(export.Items, _w);
            sources.IsEnabled = tags.IsEnabled = _w.Vm.Selected.Count > 0;
            menu.Items.Add(sources);
            menu.Items.Add(tags);
            menu.Items.Add(export);
            menu.Items.Add(new MenuFlyoutSeparator());
        }
        menu.Items.Add(Commands.ItemAsync("Refresh", () => _w.Vm.ReloadAsync(), keyText: "F5"));
        menu.Items.Add(Commands.Item("Filter", () => _w.ToggleFilter(true), keyText: "F3"));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Commands.ItemAsync("Options…", () => OptionsSheet.ShowAsync(_w), keyText: "Ctrl+O"));
    }

    /// <summary>View > Command bar. Off hides the commands and keeps the
    /// filter, which F3 still needs.</summary>
    public bool CommandsVisible
    {
        get => _commands.Visibility == Visibility.Visible;
        set
        {
            _commands.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            _level = -1;
            if (ActualWidth > 0) Fold(ActualWidth);
        }
    }

    // ------------------------------------------------------------ state

    private void SyncEnabled()
    {
        var any = _w.Vm.Selected.Count > 0;
        _convert.IsEnabled = any;
        _actions.IsEnabled = any;
        _sources.IsEnabled = any;
        _tags.IsEnabled = any;
        _export.IsEnabled = _w.Vm.AllFiles.Count > 0;
        // Always on with files open: edits still in the Tag Panel raise no
        // change, and Save is what commits them.
        _save.IsEnabled = _w.Vm.AllFiles.Count > 0;
        _undo.IsEnabled = _w.Vm.Session.Undo.CanUndo;
        _redo.IsEnabled = _w.Vm.Session.Undo.CanRedo;
        ToolTipService.SetToolTip(_undo, _w.Vm.UndoText + " (Ctrl+Z)");
    }

    /// <summary>
    /// Picks the widest arrangement that fits: 0 labels, 1 icons only,
    /// 2 icons with the minor groups in More, 3 the same with a narrow
    /// filter.
    /// </summary>
    private void Fold(double width)
    {
        for (var level = 0; level <= 3; level++)
        {
            Apply(level);
            _commands.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            _filter.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            if (_commands.DesiredSize.Width + _filter.DesiredSize.Width + ColumnSpacing <= width) return;
        }
    }

    private void Apply(int level)
    {
        if (_level == level) return;
        _level = level;
        foreach (var button in new[] { _save, _convert, _actions, _sources, _tags, _export, _more })
        {
            button.IsCompact = level >= 1;
        }
        var minor = level >= 2 ? Visibility.Collapsed : Visibility.Visible;
        _sources.Visibility = minor;
        _tags.Visibility = minor;
        _export.Visibility = minor;
        _divider2.Visibility = minor;
        _filter.Width = level >= 3 ? 170 : level >= 1 ? 220 : 280;
    }
}
