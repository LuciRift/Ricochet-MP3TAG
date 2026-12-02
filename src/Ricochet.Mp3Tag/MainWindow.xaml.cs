using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Scripting;
using Ricochet.Mp3Tag.Services;
using Ricochet.Mp3Tag.ViewModels;
using Ricochet.Mp3Tag.Views;
using Ricochet.Mp3Tag.Views.Controls;
using Ricochet.Mp3Tag.Views.Sheets;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI;
using Launcher = Ricochet.Mp3Tag.Services.Launcher;
using Path = System.IO.Path;

namespace Ricochet.Mp3Tag;

/// <summary>
/// The window: a drawn title bar with the menu, the toolbar, the Tag Panel,
/// the file list and the status bar.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly ListHeader _header;
    private bool _syncingSelection;
    private int _editColumn = -1;
    private List<TagState>? _tagClipboard;

    public MainWindow(IReadOnlyList<string> startupItems)
    {
        InitializeComponent();

        AppLog.OnUi = RunOnUi;
        Dialogs = new Dialogs(() => Content?.XamlRoot, DispatcherQueue);
        Vm = new MainViewModel(RunOnUi, Dialogs);
        Vm.ErrorSheet = (title, lines) => Dialogs.ErrorsAsync(title, lines);
        Pickers = new Pickers(this);
        AppPaths.SeedTemplates();

        Title = "Ricochet MP3TAG";
        AppWindow.SetIcon("Assets\\app.ico");
        Design.ThemeBrushes.Apply(Design.AccentPalette.Derive(string.IsNullOrEmpty(Vm.Settings.Accent) ? null : Vm.Settings.Accent));

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonForegroundColor = Design.Tokens.Color("Fg2Color");
        AppWindow.TitleBar.ButtonInactiveForegroundColor = Design.Tokens.Color("Fg3Color");
        AppWindow.TitleBar.ButtonHoverBackgroundColor = Design.Tokens.Color("Film3Color");
        AppWindow.TitleBar.ButtonHoverForegroundColor = Design.Tokens.Color("FgColor");
        AppWindow.TitleBar.ButtonPressedBackgroundColor = Design.Tokens.Color("Film4Color");
        AppWindow.TitleBar.ButtonPressedForegroundColor = Design.Tokens.Color("FgColor");

        AppWindow.Resize(new Windows.Graphics.SizeInt32(Math.Max(1000, Vm.Settings.WindowWidth), Math.Max(640, Vm.Settings.WindowHeight)));
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 960;
            presenter.PreferredMinimumHeight = 600;
        }

        Root.SizeChanged += (_, args) =>
        {
            Canvas.SetLeft(AuroraCompanion, args.NewSize.Width - 820);
            DrawGrid(args.NewSize.Width, args.NewSize.Height);
            UpdateListWidth();
        };
        TitleBar.SizeChanged += (_, _) => UpdatePassthrough();
        Menu.SizeChanged += (_, _) => UpdatePassthrough();

        // List and header.
        _header = new ListHeader(Header, Vm);
        _header.ContextRequested += (cell, e) => ColumnMenu().ShowAt((FrameworkElement)cell!, e.GetPosition((UIElement)cell!));
        Vm.ColumnsChanged += (_, _) => ColumnsChanged();
        ColumnsChanged();
        List.ItemsSource = Vm.Rows;
        List.SelectionChanged += (_, _) => OnListSelection();
        List.DoubleTapped += OnListDoubleTapped;
        List.PointerPressed += (_, e) => RememberColumn(e.GetCurrentPoint(List).Position.X);
        List.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => RememberColumn(e.GetCurrentPoint(List).Position.X)), true);
        Root.KeyDown += OnWindowKeyDown;
        List.ContextFlyout = ListMenu();
        List.DragItemsStarting += OnDragItemsStarting;
        ListScroller.SizeChanged += (_, _) => UpdateListWidth();
        Vm.RowsRebuilt += (_, _) => RestoreSelection();
        Vm.Rows.CollectionChanged += (_, _) => Empty.Visibility = Vm.Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Tag Panel.
        Panel.Attach(Vm);
        Panel.PickImage = () => Pickers.OpenFileAsync([".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp"]);
        Panel.PickSave = (name, folder) => Pickers.SaveFileAsync(name, folder);
        Panel.CoverPreviewRequested += async (_, cover) =>
        {
            if (cover is not null) await InfoSheets.CoverPreviewAsync(this, cover);
        };
        PanelColumn.Width = new GridLength(Math.Clamp(Vm.Settings.TagPanelWidth, 220, 720));
        PanelSplitter.Target = PanelColumn;
        PanelSplitter.Resized += (_, width) =>
        {
            Vm.Settings.TagPanelWidth = width;
            Vm.SaveSettings();
        };
        Vm.FilesChanged += (_, _) => Panel.Load(Vm.Selected);

        // Filter.
        FilterBox.TextChanged += (_, _) => Vm.Filter = FilterBox.Text;
        FilterBox.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape) ToggleFilter(false);
            if (e.Key == VirtualKey.Down || e.Key == VirtualKey.Enter) List.Focus(FocusState.Keyboard);
        };
        FilterClose.Click += (_, _) => ToggleFilter(false);

        // Status.
        CancelButton.Click += (_, _) => Vm.Cancel();
        Vm.PropertyChanged += (_, e) => Sync(e.PropertyName);
        Sync(null);

        // Drop folders and files on the window to add them.
        Root.DragOver += (_, e) =>
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems)) e.AcceptedOperation = DataPackageOperation.Link;
        };
        Root.Drop += async (_, e) =>
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var items = (await e.DataView.GetStorageItemsAsync()).Select(i => i.Path).ToList();
            var add = Vm.AllFiles.Count > 0 && (e.Modifiers & Windows.ApplicationModel.DataTransfer.DragDrop.DragDropModifiers.Control) == 0;
            await Vm.LoadAsync(items, add);
        };

        BuildMenu();
        BuildToolbar();
        ApplyViewSettings();

        Closed += OnClosed;
        AppWindow.Closing += OnClosing;

        AppLog.Write($"Ricochet MP3TAG {MainViewModel.Version} started. Data in {AppPaths.Folder}");

        DispatcherQueue.TryEnqueue(async () =>
        {
            if (startupItems.Count > 0) await Vm.LoadAsync(startupItems, add: false);
            else
            {
                var start = Vm.Settings.StartInLastDirectory ? Vm.Settings.LastDirectory : Vm.Settings.StartDirectory;
                if (!string.IsNullOrWhiteSpace(start) && Directory.Exists(start)) await Vm.LoadAsync([start], add: false);
            }
            List.Focus(FocusState.Programmatic);
        });
    }

    public MainViewModel Vm { get; }

    public Dialogs Dialogs { get; }

    public Pickers Pickers { get; }

    public TagPanel TagPanel => Panel;

    private void RunOnUi(Action work)
    {
        if (DispatcherQueue.HasThreadAccess) work();
        else DispatcherQueue.TryEnqueue(() => work());
    }

    // ------------------------------------------------------------ chrome

    /// <summary>The menu bar sits inside the drag area, so its rectangle is
    /// cut out as a passthrough region or it could not be clicked.</summary>
    private void UpdatePassthrough()
    {
        if (Content?.XamlRoot is null || Menu.ActualWidth == 0) return;
        var scale = Content.XamlRoot.RasterizationScale;
        var bounds = Menu.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, Menu.ActualWidth, Menu.ActualHeight));
        var pill = StatePill.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, StatePill.ActualWidth, StatePill.ActualHeight));
        static Windows.Graphics.RectInt32 Px(Windows.Foundation.Rect r, double s) =>
            new((int)Math.Round(r.X * s), (int)Math.Round(r.Y * s), (int)Math.Round(r.Width * s), (int)Math.Round(r.Height * s));
        var source = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        source.SetRegionRects(NonClientRegionKind.Passthrough, [Px(bounds, scale), Px(pill, scale)]);
    }

    private void DrawGrid(double width, double height)
    {
        const double step = 72;
        GridLines.Children.Clear();
        var grid = Design.Tokens.Color("GridLineColor");
        Color Faded(double strength) => Color.FromArgb((byte)Math.Round(grid.A * strength), grid.R, grid.G, grid.B);
        var fade = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
        fade.GradientStops.Add(new GradientStop { Color = Faded(1), Offset = 0 });
        fade.GradientStops.Add(new GradientStop { Color = Faded(5 / 12d), Offset = 0.45 });
        fade.GradientStops.Add(new GradientStop { Color = Faded(0), Offset = 0.8 });
        for (var x = step; x < width; x += step)
        {
            var line = new Rectangle { Width = 1, Height = height, Fill = fade };
            Canvas.SetLeft(line, Math.Round(x));
            GridLines.Children.Add(line);
        }
        for (var y = step; y < height * 0.8; y += step)
        {
            var strength = 1 - y / (height * 0.8);
            var line = new Rectangle
            {
                Width = width,
                Height = 1,
                Fill = new SolidColorBrush(Faded(strength)),
            };
            Canvas.SetTop(line, Math.Round(y));
            GridLines.Children.Add(line);
        }
    }

    private void Sync(string? property)
    {
        if (property is null or nameof(MainViewModel.Subtitle))
        {
            SubtitleText.Text = Vm.Subtitle;
            Title = string.IsNullOrEmpty(Vm.Directory) ? "Ricochet MP3TAG" : $"{Path.GetFileName(Vm.Directory.TrimEnd('\\'))} - Ricochet MP3TAG";
        }
        if (property is null or nameof(MainViewModel.SelectionStatus)) SelectionText.Text = Vm.SelectionStatus;
        if (property is null or nameof(MainViewModel.TotalStatus)) TotalText.Text = Vm.TotalStatus;
        if (property is null or nameof(MainViewModel.Message)) MessageText.Text = Vm.Message;
        if (property is null or nameof(MainViewModel.Busy) or nameof(MainViewModel.UnsavedCount)) SyncState();
        if (property is null or nameof(MainViewModel.BusyText)) BusyText.Text = Vm.BusyText;
        if (property is null or nameof(MainViewModel.Progress)) BusyBar.Value = Vm.Progress;
        if (property is null or nameof(MainViewModel.FilterError))
        {
            ToolTipService.SetToolTip(FilterBox, Vm.FilterError is null ? null : "Read as plain words: " + Vm.FilterError);
        }
    }

    private void SyncState()
    {
        BusyArea.Visibility = Vm.Busy ? Visibility.Visible : Visibility.Collapsed;
        var unsaved = Vm.UnsavedCount;
        StatePill.Label = Vm.Busy ? "Working" : unsaved > 0 ? $"{unsaved} unsaved" : "Saved";
        StatePill.IsGood = !Vm.Busy && unsaved == 0;
    }

    private void ApplyViewSettings()
    {
        var s = Vm.Settings;
        TagPanelHost.Visibility = s.TagPanelVisible ? Visibility.Visible : Visibility.Collapsed;
        PanelSplitter.Visibility = TagPanelHost.Visibility;
        PanelColumn.Width = s.TagPanelVisible ? new GridLength(Math.Clamp(s.TagPanelWidth, 220, 720)) : new GridLength(0);
        SplitterColumn.Width = new GridLength(s.TagPanelVisible ? 12 : 0);
        Toolbar.Visibility = s.ToolbarVisible || FilterBar.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        ToolButtons.Visibility = s.ToolbarVisible ? Visibility.Visible : Visibility.Collapsed;
        StatusBar.Visibility = s.StatusVisible ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ToggleFilter(bool? show = null)
    {
        var visible = show ?? FilterBar.Visibility != Visibility.Visible;
        FilterBar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        ApplyViewSettings();
        if (visible) FilterBox.Focus(FocusState.Programmatic);
        else
        {
            FilterBox.Text = string.Empty;
            List.Focus(FocusState.Programmatic);
        }
    }

    // ------------------------------------------------------------ list

    private void ColumnsChanged()
    {
        ColumnLayout.Set(Vm.Columns);
        _header.Build();
        UpdateListWidth();
    }

    private void UpdateListWidth()
    {
        var viewport = ListScroller.ActualWidth;
        if (viewport <= 0) return;
        ListGrid.Width = Math.Max(ColumnLayout.TotalWidth, viewport);
        ListGrid.Height = ListScroller.ActualHeight;
    }

    private void OnListSelection()
    {
        if (_syncingSelection) return;
        // Edits in the panel go with the files they were made on.
        if (Panel.HasEdits) Panel.Apply();
        Vm.SetSelection(List.SelectedItems.OfType<FileRow>());
        Panel.Load(Vm.Selected);
    }

    private void RestoreSelection()
    {
        _syncingSelection = true;
        try
        {
            List.SelectedItems.Clear();
            foreach (var row in Vm.SelectedRows) List.SelectedItems.Add(row);
        }
        finally
        {
            _syncingSelection = false;
        }
        Vm.SetSelection(List.SelectedItems.OfType<FileRow>());
        Panel.Load(Vm.Selected);
    }

    public void SelectFiles(IEnumerable<AudioFile> files)
    {
        var set = files.ToHashSet();
        _syncingSelection = true;
        try
        {
            List.SelectedItems.Clear();
            foreach (var row in Vm.Rows.Where(r => set.Contains(r.File))) List.SelectedItems.Add(row);
        }
        finally
        {
            _syncingSelection = false;
        }
        OnListSelection();
        if (List.SelectedItems.Count > 0) List.ScrollIntoView(List.SelectedItems[0]);
    }

    private void RememberColumn(double x)
    {
        var scrolled = x;
        _editColumn = ColumnLayout.At(scrolled);
    }

    private async void OnListDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not FileRow row) return;
        var column = ColumnLayout.At(e.GetPosition(List).X);
        if (Vm.Settings.ActionOnDoubleClick == "play")
        {
            Launcher.Play([row.File]);
            return;
        }
        await EditCellAsync(row, column, e.OriginalSource as FrameworkElement);
    }

    /// <summary>Edits one cell in place, in a small flyout over it. The edit
    /// is written at once, as Mp3tag does for edits in the list.</summary>
    private async Task EditCellAsync(FileRow row, int columnIndex, FrameworkElement? anchor)
    {
        if (columnIndex < 0 || columnIndex >= ColumnLayout.Columns.Count) return;
        var column = ColumnLayout.Columns[columnIndex];
        if (string.IsNullOrEmpty(column.Field))
        {
            Vm.Message = $"The {column.Name} column cannot be edited. Set a field for it in Options, Columns.";
            return;
        }
        var targets = Vm.SelectedRows.Contains(row) ? Vm.Selected : [row.File];
        var field = column.Field.ToUpperInvariant();
        string Current(AudioFile f) => field == "_FILENAME" ? f.FileNameWithoutExtension : f.Fields.Joined(field);
        var values = targets.Select(Current).Distinct().ToList();
        var box = new TextBox { Style = Dialogs.FindStyle("FieldBox"), Text = values.Count == 1 ? values[0] : string.Empty, Width = Math.Max(220, column.Width), PlaceholderText = values.Count > 1 ? TagPanel.Keep : string.Empty };
        var done = new TaskCompletionSource<bool>();
        var flyout = new Flyout { Content = box, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        box.KeyDown += (_, k) =>
        {
            if (k.Key == VirtualKey.Enter)
            {
                done.TrySetResult(true);
                flyout.Hide();
            }
        };
        flyout.Closed += (_, _) => done.TrySetResult(false);
        flyout.Opened += (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            box.SelectAll();
        };
        var container = List.ContainerFromItem(row) as FrameworkElement ?? anchor ?? List;
        flyout.ShowAt(container, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
        {
            Position = new Windows.Foundation.Point(ColumnLayout.Left(columnIndex), container.ActualHeight),
        });
        if (!await done.Task) return;
        var text = box.Text;
        if (values.Count > 1 && text.Length == 0) return;
        await Vm.EditAsync("Edit " + column.Name.ToLowerInvariant(), targets, f =>
        {
            if (field == "_FILENAME") f.Fields.Set("_FILENAME", text);
            else if (text.Length == 0) f.Fields.Remove(field);
            else f.Fields.SetJoined(field, text);
            return true;
        });
        Panel.Load(Vm.Selected);
    }

    /// <summary>Whether the keyboard is in a text box, where Ctrl+A, Del
    /// and the clipboard keys belong to the text and not to the file list.</summary>
    private bool IsTyping() =>
        FocusManager.GetFocusedElement(Content.XamlRoot) is TextBox or PasswordBox or RichEditBox or AutoSuggestBox
        || (FocusManager.GetFocusedElement(Content.XamlRoot) is ComboBox { IsEditable: true });

    /// <summary>The file list's keys, wherever the focus is in the window
    /// (except in a text box), so they work right after a folder opens.</summary>
    private async void OnWindowKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled || Dialogs.IsOpen || IsTyping()) return;
        var ctrl = Keys.Ctrl;
        var shift = Keys.Shift;
        var alt = Keys.Alt;
        switch (e.Key)
        {
            case VirtualKey.A when ctrl:
                e.Handled = true;
                List.SelectAll();
                List.Focus(FocusState.Programmatic);
                break;
            case VirtualKey.Delete when ctrl:
                e.Handled = true;
                await Vm.DeleteFilesAsync();
                break;
            case VirtualKey.Delete:
                e.Handled = true;
                await Vm.RemoveTagsAsync();
                break;
            case VirtualKey.C when ctrl:
                e.Handled = true;
                CopyTags();
                break;
            case VirtualKey.V when ctrl:
                e.Handled = true;
                await PasteTagsAsync();
                break;
            case VirtualKey.I when ctrl:
                e.Handled = true;
                InvertSelection();
                break;
            case VirtualKey.Enter when alt:
                e.Handled = true;
                await InfoSheets.PropertiesAsync(this);
                break;
            case VirtualKey.Enter:
                e.Handled = true;
                Launcher.Play(Vm.Selected);
                break;
            case VirtualKey.F2:
                e.Handled = true;
                if (Vm.SelectedRows.FirstOrDefault() is { } row)
                {
                    var col = _editColumn >= 0 ? _editColumn : ColumnLayout.Columns.FindIndex(c => c.Field == "_FILENAME");
                    await EditCellAsync(row, col, null);
                }
                break;
            case VirtualKey.Up when alt:
                e.Handled = true;
                Vm.MoveSelection(-1);
                break;
            case VirtualKey.Down when alt:
                e.Handled = true;
                Vm.MoveSelection(1);
                break;
        }
    }

    private void InvertSelection()
    {
        var chosen = Vm.SelectedRows.ToHashSet();
        SelectFiles(Vm.Rows.Where(r => !chosen.Contains(r)).Select(r => r.File));
    }

    /// <summary>Selects every file whose value in a column equals the
    /// current file's.</summary>
    private void SelectSimilar(ColumnDef column)
    {
        var first = Vm.SelectedRows.FirstOrDefault();
        if (first is null) return;
        var value = Script.Run(column.Value, new ScriptContext(first.File));
        SelectFiles(Vm.Rows.Where(r => Script.Run(column.Value, new ScriptContext(r.File)) == value).Select(r => r.File));
        Vm.Message = $"Selected files with {column.Name} \"{value}\"";
    }

    private void CopyTags()
    {
        var files = Vm.Selected;
        if (files.Count == 0) return;
        _tagClipboard = files.Select(f => f.Snapshot()).ToList();
        var package = new DataPackage();
        package.SetText(string.Join("\r\n", files.Select(f => string.Join("\t", f.Fields.Flatten().Select(x => $"{x.Name}={x.Value}")))));
        Clipboard.SetContent(package);
        Vm.Message = $"Copied the tags of {MainViewModel.Plural(files.Count, "file")}";
    }

    private async Task PasteTagsAsync()
    {
        var files = Vm.Selected;
        if (_tagClipboard is null || files.Count == 0) return;
        var source = _tagClipboard;
        if (source.Count != 1 && source.Count != files.Count)
        {
            await Dialogs.MessageAsync("PASTE", "The counts do not match", $"{source.Count} tags were copied and {files.Count} files are selected. Select one file per copied tag, or copy a single tag to paste it onto many.");
            return;
        }
        var index = 0;
        var map = files.ToDictionary(f => f, _ => source.Count == 1 ? source[0] : source[index++]);
        await Vm.EditAsync("Paste tag", files, f =>
        {
            var state = map[f];
            f.Restore(new TagState(new TagFields(state.Fields), state.Covers.Select(c => c.Clone()).ToList()));
            return true;
        });
    }

    private void OnDragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        // Dragging files out of the list hands Explorer (or a player) the paths.
        var paths = e.Items.OfType<FileRow>().Select(r => r.File.Path).ToList();
        if (paths.Count == 0)
        {
            e.Cancel = true;
            return;
        }
        e.Data.RequestedOperation = DataPackageOperation.Copy;
        e.Data.SetDataProvider(StandardDataFormats.StorageItems, async request =>
        {
            var deferral = request.GetDeferral();
            try
            {
                var items = new List<Windows.Storage.IStorageItem>();
                foreach (var p in paths) items.Add(await Windows.Storage.StorageFile.GetFileFromPathAsync(p));
                request.SetData(items);
            }
            finally
            {
                deferral.Complete();
            }
        });
    }

    // ------------------------------------------------------------ menus

    private static KeyboardAccelerator Key(VirtualKey key, VirtualKeyModifiers modifiers = VirtualKeyModifiers.None) =>
        new() { Key = key, Modifiers = modifiers };

    private static MenuFlyoutItem Item(string text, Action run, KeyboardAccelerator? accelerator = null, string? keyText = null, string? glyph = null)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => run();
        if (accelerator is not null) item.KeyboardAccelerators.Add(accelerator);
        if (keyText is not null) item.KeyboardAcceleratorTextOverride = keyText;
        if (glyph is not null) item.Icon = new FontIcon { Glyph = glyph };
        return item;
    }

    private static MenuFlyoutItem ItemAsync(string text, Func<Task> run, KeyboardAccelerator? accelerator = null, string? keyText = null, string? glyph = null) =>
        Item(text, () => _ = run(), accelerator, keyText, glyph);

    private void BuildMenu()
    {
        Menu.Items.Clear();
        const VirtualKeyModifiers C = VirtualKeyModifiers.Control;
        const VirtualKeyModifiers S = VirtualKeyModifiers.Shift;
        const VirtualKeyModifiers A = VirtualKeyModifiers.Menu;

        var file = new MenuBarItem { Title = "File" };
        file.Items.Add(ItemAsync("Change directory…", OpenFolderAsync, Key(VirtualKey.D, C), glyph: ""));
        file.Items.Add(ItemAsync("Add directory…", AddFolderAsync, Key(VirtualKey.D, C | S)));
        file.Items.Add(ItemAsync("Add files…", AddFilesAsync));
        var recent = new MenuFlyoutSubItem { Text = "Recent directories" };
        var favorites = new MenuFlyoutSubItem { Text = "Favourite directories" };
        file.Items.Add(recent);
        file.Items.Add(favorites);
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(ItemAsync("Refresh", () => Vm.ReloadAsync(), Key(VirtualKey.F5)));
        file.Items.Add(ItemAsync("Save", () => Panel.SaveAsync(), Key(VirtualKey.S, C), glyph: ""));
        file.Items.Add(Item("Remove from list", () => Vm.RemoveFromList(Vm.Selected.ToList()), Key(VirtualKey.R, C | S)));
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(ItemAsync("Export…", () => ExportSheets.ExportAsync(this), Key(VirtualKey.E, C)));
        file.Items.Add(ItemAsync("Create playlist…", () => ExportSheets.PlaylistAsync(this), Key(VirtualKey.P, C | S)));
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(ItemAsync("Options…", () => OptionsSheet.ShowAsync(this), Key(VirtualKey.O, C), glyph: ""));
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(Item("Exit", Close, keyText: "Alt+F4"));
        // The two directory lists are filled each time the menu opens.
        recent.Loaded += (_, _) => FillRecent(recent);
        favorites.Loaded += (_, _) => FillFavorites(favorites);
        Menu.Items.Add(file);

        var edit = new MenuBarItem { Title = "Edit" };
        edit.Items.Add(ItemAsync("Undo", () => Vm.UndoAsync(), Key(VirtualKey.Z, C), glyph: ""));
        edit.Items.Add(ItemAsync("Redo", () => Vm.RedoAsync(), Key(VirtualKey.Y, C), glyph: ""));
        edit.Items.Add(new MenuFlyoutSeparator());
        edit.Items.Add(Item("Select all", () => List.SelectAll(), keyText: "Ctrl+A"));
        edit.Items.Add(Item("Invert selection", InvertSelection, keyText: "Ctrl+I"));
        var similar = new MenuFlyoutSubItem { Text = "Select similar" };
        similar.Loaded += (_, _) =>
        {
            similar.Items.Clear();
            foreach (var c in Vm.Columns) similar.Items.Add(Item(c.Name, () => SelectSimilar(c)));
        };
        edit.Items.Add(similar);
        edit.Items.Add(ItemAsync("Find…", () => ToolSheets.FindAsync(this), Key(VirtualKey.F, C), glyph: ""));
        edit.Items.Add(Item("Filter", () => ToggleFilter(), Key(VirtualKey.F3), glyph: ""));
        edit.Items.Add(new MenuFlyoutSeparator());
        edit.Items.Add(Item("Copy tag", CopyTags, keyText: "Ctrl+C"));
        edit.Items.Add(ItemAsync("Paste tag", PasteTagsAsync, keyText: "Ctrl+V"));
        edit.Items.Add(ItemAsync("Remove tag", () => Vm.RemoveTagsAsync(), keyText: "Del", glyph: ""));
        edit.Items.Add(ItemAsync("Extended tags…", () => ToolSheets.ExtendedTagsAsync(this), Key(VirtualKey.T, A)));
        edit.Items.Add(new MenuFlyoutSeparator());
        edit.Items.Add(Item("Play", () => Launcher.Play(Vm.Selected), Key(VirtualKey.P, C), glyph: ""));
        edit.Items.Add(ItemAsync("Copy files to…", () => CopyOrMoveAsync(false)));
        edit.Items.Add(ItemAsync("Move files to…", () => CopyOrMoveAsync(true)));
        edit.Items.Add(ItemAsync("Delete files", () => Vm.DeleteFilesAsync(), keyText: "Ctrl+Del"));
        edit.Items.Add(Item("Open containing folder", () =>
        {
            if (Vm.Selected.FirstOrDefault() is { } f) Launcher.ShowInExplorer(f.Path);
        }, Key(VirtualKey.E, C | S)));
        edit.Items.Add(ItemAsync("File properties…", () => InfoSheets.PropertiesAsync(this), keyText: "Alt+Enter"));
        Menu.Items.Add(edit);

        var view = new MenuBarItem { Title = "View" };
        view.Items.Add(Toggle("Tag Panel", () => Vm.Settings.TagPanelVisible, v => Vm.Settings.TagPanelVisible = v, Key(VirtualKey.Q, C)));
        view.Items.Add(Toggle("Toolbar", () => Vm.Settings.ToolbarVisible, v => Vm.Settings.ToolbarVisible = v));
        view.Items.Add(Toggle("Status bar", () => Vm.Settings.StatusVisible, v => Vm.Settings.StatusVisible = v));
        view.Items.Add(new MenuFlyoutSeparator());
        var columns = new MenuFlyoutSubItem { Text = "Columns" };
        columns.Loaded += (_, _) => FillColumnToggles(columns.Items);
        view.Items.Add(columns);
        view.Items.Add(Item("Original order", () => Vm.ClearSort()));
        view.Items.Add(Item("Random order", () => Vm.Shuffle()));
        view.Items.Add(new MenuFlyoutSeparator());
        view.Items.Add(ItemAsync("Customize columns…", () => OptionsSheet.ShowAsync(this, "Columns")));
        view.Items.Add(ItemAsync("Customize Tag Panel…", () => OptionsSheet.ShowAsync(this, "Tag Panel")));
        Menu.Items.Add(view);

        var convert = new MenuBarItem { Title = "Convert" };
        convert.Items.Add(ItemAsync("Tag - Filename…", () => ConverterSheets.TagToFilenameAsync(this), Key(VirtualKey.Number1, A)));
        convert.Items.Add(ItemAsync("Filename - Tag…", () => ConverterSheets.FilenameToTagAsync(this), Key(VirtualKey.Number2, A)));
        convert.Items.Add(ItemAsync("Filename - Filename…", () => ConverterSheets.FilenameToFilenameAsync(this), Key(VirtualKey.Number3, A)));
        convert.Items.Add(ItemAsync("Text file - Tag…", () => ConverterSheets.TextToTagAsync(this), Key(VirtualKey.Number4, A)));
        convert.Items.Add(ItemAsync("Tag - Tag…", () => ConverterSheets.TagToTagAsync(this), Key(VirtualKey.Number5, A)));
        convert.Items.Add(new MenuFlyoutSeparator());
        convert.Items.Add(ItemAsync("Auto-numbering wizard…", () => ConverterSheets.AutoNumberAsync(this), Key(VirtualKey.K, C)));
        Menu.Items.Add(convert);

        var actions = new MenuBarItem { Title = "Actions" };
        actions.Items.Add(ItemAsync("Actions…", () => ActionSheets.ManageAsync(this), Key(VirtualKey.Number6, A)));
        actions.Items.Add(ItemAsync("Actions (Quick)…", () => ActionSheets.QuickAsync(this), Key(VirtualKey.Number7, A)));
        actions.Items.Add(new MenuFlyoutSeparator());
        ActionsMenu = actions;
        Menu.Items.Add(actions);
        FillActionsMenu();

        var sources = new MenuBarItem { Title = "Tag Sources" };
        SourcesMenu = sources;
        Menu.Items.Add(sources);
        FillSourcesMenu();

        var tools = new MenuBarItem { Title = "Tools" };
        ToolsMenu = tools;
        Menu.Items.Add(tools);
        FillToolsMenu();

        var help = new MenuBarItem { Title = "Help" };
        help.Items.Add(ItemAsync("Keyboard shortcuts", () => InfoSheets.ShortcutsAsync(this), Key(VirtualKey.F1)));
        help.Items.Add(ItemAsync("Format string reference", () => InfoSheets.FunctionsAsync(this)));
        help.Items.Add(Item("Open the data folder", () => Launcher.Open(AppPaths.Folder)));
        help.Items.Add(ItemAsync("Log", () => InfoSheets.LogAsync(this)));
        help.Items.Add(new MenuFlyoutSeparator());
        help.Items.Add(ItemAsync("About Ricochet MP3TAG", () => InfoSheets.AboutAsync(this)));
        Menu.Items.Add(help);
    }

    public MenuBarItem? ActionsMenu { get; private set; }

    public MenuBarItem? SourcesMenu { get; private set; }

    public MenuBarItem? ToolsMenu { get; private set; }

    private ToggleMenuFlyoutItem Toggle(string text, Func<bool> get, Action<bool> set, KeyboardAccelerator? accelerator = null)
    {
        var item = new ToggleMenuFlyoutItem { Text = text, IsChecked = get() };
        item.Click += (_, _) =>
        {
            set(item.IsChecked);
            Vm.SaveSettings();
            ApplyViewSettings();
        };
        if (accelerator is not null)
        {
            // An accelerator on a toggle does not flip IsChecked by itself.
            accelerator.Invoked += (_, args) =>
            {
                args.Handled = true;
                item.IsChecked = !item.IsChecked;
                set(item.IsChecked);
                Vm.SaveSettings();
                ApplyViewSettings();
            };
            item.KeyboardAccelerators.Add(accelerator);
        }
        return item;
    }

    private void FillColumnToggles(IList<MenuFlyoutItemBase> items)
    {
        items.Clear();
        foreach (var c in Vm.Settings.Columns)
        {
            var item = new ToggleMenuFlyoutItem { Text = c.Name, IsChecked = c.Visible };
            item.Click += (_, _) =>
            {
                c.Visible = item.IsChecked;
                Vm.UpdateColumns();
                Vm.SaveSettings();
            };
            items.Add(item);
        }
    }

    private MenuFlyout ColumnMenu()
    {
        var menu = new MenuFlyout();
        FillColumnToggles(menu.Items);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(ItemAsync("Customize columns…", () => OptionsSheet.ShowAsync(this, "Columns")));
        return menu;
    }

    private MenuFlyout ListMenu()
    {
        var menu = new MenuFlyout();
        menu.Items.Add(Item("Play", () => Launcher.Play(Vm.Selected), keyText: "Enter", glyph: ""));
        menu.Items.Add(ItemAsync("Extended tags…", () => ToolSheets.ExtendedTagsAsync(this), keyText: "Alt+T"));
        menu.Items.Add(new MenuFlyoutSeparator());
        var convert = new MenuFlyoutSubItem { Text = "Convert" };
        convert.Items.Add(ItemAsync("Tag - Filename…", () => ConverterSheets.TagToFilenameAsync(this), keyText: "Alt+1"));
        convert.Items.Add(ItemAsync("Filename - Tag…", () => ConverterSheets.FilenameToTagAsync(this), keyText: "Alt+2"));
        convert.Items.Add(ItemAsync("Filename - Filename…", () => ConverterSheets.FilenameToFilenameAsync(this), keyText: "Alt+3"));
        convert.Items.Add(ItemAsync("Text file - Tag…", () => ConverterSheets.TextToTagAsync(this), keyText: "Alt+4"));
        convert.Items.Add(ItemAsync("Tag - Tag…", () => ConverterSheets.TagToTagAsync(this), keyText: "Alt+5"));
        menu.Items.Add(convert);
        menu.Items.Add(ItemAsync("Actions…", () => ActionSheets.ManageAsync(this), keyText: "Alt+6"));
        menu.Items.Add(ItemAsync("Actions (Quick)…", () => ActionSheets.QuickAsync(this), keyText: "Alt+7"));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Copy tag", CopyTags, keyText: "Ctrl+C"));
        menu.Items.Add(ItemAsync("Paste tag", PasteTagsAsync, keyText: "Ctrl+V"));
        menu.Items.Add(ItemAsync("Remove tag", () => Vm.RemoveTagsAsync(), keyText: "Del"));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(ItemAsync("Copy files to…", () => CopyOrMoveAsync(false)));
        menu.Items.Add(ItemAsync("Move files to…", () => CopyOrMoveAsync(true)));
        menu.Items.Add(ItemAsync("Delete files", () => Vm.DeleteFilesAsync(), keyText: "Ctrl+Del"));
        menu.Items.Add(Item("Remove from list", () => Vm.RemoveFromList(Vm.Selected.ToList())));
        menu.Items.Add(Item("Open containing folder", () =>
        {
            if (Vm.Selected.FirstOrDefault() is { } f) Launcher.ShowInExplorer(f.Path);
        }));
        menu.Items.Add(ItemAsync("File properties…", () => InfoSheets.PropertiesAsync(this), keyText: "Alt+Enter"));
        return menu;
    }

    private void FillRecent(MenuFlyoutSubItem menu)
    {
        menu.Items.Clear();
        foreach (var dir in Vm.Settings.History)
        {
            menu.Items.Add(ItemAsync(dir, () => Vm.LoadAsync([dir], add: false)));
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuFlyoutItem { Text = "None yet", IsEnabled = false });
    }

    private void FillFavorites(MenuFlyoutSubItem menu)
    {
        menu.Items.Clear();
        foreach (var dir in Vm.Settings.Favorites)
        {
            menu.Items.Add(ItemAsync(dir, () => Vm.LoadAsync([dir], add: false)));
        }
        if (Vm.Settings.Favorites.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Add the current directory", () =>
        {
            if (Directory.Exists(Vm.Directory) && !Vm.Settings.Favorites.Contains(Vm.Directory))
            {
                Vm.Settings.Favorites.Add(Vm.Directory);
                Vm.SaveSettings();
                Vm.Message = "Added to favourites: " + Vm.Directory;
            }
        }));
        menu.Items.Add(ItemAsync("Edit favourites…", () => OptionsSheet.ShowAsync(this, "Directories")));
    }

    /// <summary>Lists the action groups under the Actions menu, nested by
    /// the '#' in their names.</summary>
    public void FillActionsMenu()
    {
        if (ActionsMenu is null) return;
        while (ActionsMenu.Items.Count > 3) ActionsMenu.Items.RemoveAt(3);
        var groups = Core.Actions.ActionStore.Load(AppPaths.Actions).Where(g => g.Enabled).ToList();
        foreach (var group in groups)
        {
            IList<MenuFlyoutItemBase> target = ActionsMenu.Items;
            foreach (var part in group.MenuPath)
            {
                var name = part.Replace("&", string.Empty);
                var sub = target.OfType<MenuFlyoutSubItem>().FirstOrDefault(s => s.Text == name);
                if (sub is null)
                {
                    sub = new MenuFlyoutSubItem { Text = name };
                    target.Add(sub);
                }
                target = sub.Items;
            }
            var g = group;
            target.Add(ItemAsync(group.DisplayName, () => ActionSheets.RunGroupAsync(this, g)));
        }
        if (groups.Count == 0) ActionsMenu.Items.Add(new MenuFlyoutItem { Text = "No action groups yet", IsEnabled = false });
    }

    public void FillSourcesMenu()
    {
        if (SourcesMenu is null) return;
        SourcesMenu.Items.Clear();
        SourcesMenu.Items.Add(ItemAsync("MusicBrainz", () => SourceSheets.RunAsync(this, SourceSheets.MusicBrainz())));
        SourcesMenu.Items.Add(ItemAsync("Discogs", () => SourceSheets.RunAsync(this, SourceSheets.Discogs(this))));
        SourcesMenu.Items.Add(ItemAsync("freedb (GnuDB)", () => SourceSheets.RunAsync(this, SourceSheets.Freedb(this, local: false))));
        SourcesMenu.Items.Add(ItemAsync("freedb (local)", () => SourceSheets.RunAsync(this, SourceSheets.Freedb(this, local: true)), Key(VirtualKey.L, VirtualKeyModifiers.Control)));
        var scripts = SourceSheets.LoadScripts();
        if (scripts.Count > 0) SourcesMenu.Items.Add(new MenuFlyoutSeparator());
        foreach (var def in scripts)
        {
            IList<MenuFlyoutItemBase> target = SourcesMenu.Items;
            var parts = def.Name.Split('#');
            foreach (var part in parts[..^1])
            {
                var sub = target.OfType<MenuFlyoutSubItem>().FirstOrDefault(s => s.Text == part);
                if (sub is null)
                {
                    sub = new MenuFlyoutSubItem { Text = part };
                    target.Add(sub);
                }
                target = sub.Items;
            }
            var d = def;
            target.Add(ItemAsync(parts[^1], () => SourceSheets.RunAsync(this, SourceSheets.Script(d))));
        }
        SourcesMenu.Items.Add(new MenuFlyoutSeparator());
        SourcesMenu.Items.Add(Item("Open the sources folder", () => Launcher.Open(AppPaths.Sources)));
        SourcesMenu.Items.Add(Item("Reload sources", FillSourcesMenu));
    }

    public void FillToolsMenu()
    {
        if (ToolsMenu is null) return;
        ToolsMenu.Items.Clear();
        var keys = new[] { VirtualKey.Number1, VirtualKey.Number2, VirtualKey.Number3, VirtualKey.Number4, VirtualKey.Number5, VirtualKey.Number6, VirtualKey.Number7, VirtualKey.Number8, VirtualKey.Number9, VirtualKey.Number0 };
        for (var i = 0; i < Vm.Settings.Tools.Count; i++)
        {
            var tool = Vm.Settings.Tools[i];
            ToolsMenu.Items.Add(Item(tool.Name, () =>
            {
                var runs = Launcher.RunTool(tool, Vm.Selected);
                Vm.Message = runs == 0 ? "Select files first" : $"Started {tool.Name}";
            }, i < keys.Length ? Key(keys[i], VirtualKeyModifiers.Control) : null));
        }
        if (Vm.Settings.Tools.Count == 0) ToolsMenu.Items.Add(new MenuFlyoutItem { Text = "No tools yet", IsEnabled = false });
        ToolsMenu.Items.Add(new MenuFlyoutSeparator());
        ToolsMenu.Items.Add(ItemAsync("Manage tools…", () => OptionsSheet.ShowAsync(this, "Tools")));
    }

    private void BuildToolbar()
    {
        ToolButtons.Children.Clear();
        void Button(string glyph, string tip, Func<Task> run, string style = "IconButton")
        {
            var button = new PillButton { Style = Dialogs.FindStyle(style), Content = new FontIcon { Glyph = glyph, FontSize = 15 } };
            ToolTipService.SetToolTip(button, tip);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, tip);
            button.Click += async (_, _) => await run();
            ToolButtons.Children.Add(button);
        }
        void Gap() => ToolButtons.Children.Add(new Border { Width = 1, Height = 24, Margin = new Thickness(6, 0, 6, 0), Background = Dialogs.Find("LineSoftBrush"), VerticalAlignment = VerticalAlignment.Center });

        Button("", "Change directory (Ctrl+D)", OpenFolderAsync);
        Button("", "Add directory (Ctrl+Shift+D)", AddFolderAsync);
        Button("", "Refresh (F5)", () => Vm.ReloadAsync());
        Button("", "Save (Ctrl+S)", () => Panel.SaveAsync());
        Button("", "Undo (Ctrl+Z)", () => Vm.UndoAsync());
        Button("", "Redo (Ctrl+Y)", () => Vm.RedoAsync());
        Button("", "Remove tag (Del)", () => Vm.RemoveTagsAsync());
        Gap();
        Button("", "Tag - Filename (Alt+1)", () => ConverterSheets.TagToFilenameAsync(this));
        Button("", "Filename - Tag (Alt+2)", () => ConverterSheets.FilenameToTagAsync(this));
        Button("", "Filename - Filename (Alt+3)", () => ConverterSheets.FilenameToFilenameAsync(this));
        Button("", "Text file - Tag (Alt+4)", () => ConverterSheets.TextToTagAsync(this));
        Button("", "Tag - Tag (Alt+5)", () => ConverterSheets.TagToTagAsync(this));
        Button("", "Auto-numbering wizard (Ctrl+K)", () => ConverterSheets.AutoNumberAsync(this));
        Gap();
        Button("", "Actions (Alt+6)", () => ActionSheets.ManageAsync(this));
        Button("", "Actions (Quick) (Alt+7)", () => ActionSheets.QuickAsync(this));
        Gap();
        Button("", "Tag sources: MusicBrainz", () => SourceSheets.RunAsync(this, SourceSheets.MusicBrainz()));
        Button("", "Tag sources: Discogs", () => SourceSheets.RunAsync(this, SourceSheets.Discogs(this)));
        Gap();
        Button("", "Export (Ctrl+E)", () => ExportSheets.ExportAsync(this));
        Button("", "Create playlist (Ctrl+Shift+P)", () => ExportSheets.PlaylistAsync(this));
        Button("", "Filter (F3)", () =>
        {
            ToggleFilter();
            return Task.CompletedTask;
        });
        Button("", "Options (Ctrl+O)", () => OptionsSheet.ShowAsync(this));
    }

    // ------------------------------------------------------------ commands

    public async Task OpenFolderAsync()
    {
        var folder = await Pickers.FolderAsync();
        if (folder is not null) await Vm.LoadAsync([folder], add: false);
    }

    private async Task AddFolderAsync()
    {
        var folder = await Pickers.FolderAsync();
        if (folder is not null) await Vm.LoadAsync([folder], add: true);
    }

    private async Task AddFilesAsync()
    {
        var files = await Pickers.OpenFilesAsync(Core.Tags.Formats.Extensions.Select(e => "." + e).Append(".m3u").Append(".m3u8").ToArray());
        if (files.Count > 0) await Vm.LoadAsync(files, add: Vm.AllFiles.Count > 0);
    }

    private async Task CopyOrMoveAsync(bool move)
    {
        if (Vm.Selected.Count == 0) return;
        var folder = await Pickers.FolderAsync();
        if (folder is not null) await Vm.CopyOrMoveAsync(folder, move);
    }

    private async void OnClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (Panel.HasEdits) Panel.Apply();
        if (Vm.UnsavedCount == 0 || !Vm.Settings.AskSaveOnLeave) return;
        args.Cancel = true;
        if (await Vm.ConfirmLeaveAsync())
        {
            Vm.PendingMoves.Clear();
            foreach (var f in Vm.AllFiles) f.IsDirty = false;
            Close();
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        var size = AppWindow.Size;
        Vm.Settings.WindowWidth = size.Width;
        Vm.Settings.WindowHeight = size.Height;
        Vm.SaveSettings();
    }
}

/// <summary>The modifier keys held right now.</summary>
internal static class Keys
{
    private static bool Down(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;

    public static bool Ctrl => Down(VirtualKey.Control);

    public static bool Shift => Down(VirtualKey.Shift);

    public static bool Alt => Down(VirtualKey.Menu);
}
