using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Scripting;
using Ricochet.Mp3Tag.Core.Tags;
using Ricochet.Mp3Tag.Services;
using Ricochet.Mp3Tag.ViewModels;
using Ricochet.Mp3Tag.Views.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;

namespace Ricochet.Mp3Tag.Views;

/// <summary>
/// The Tag Panel: the selected files' fields as editable lists, and their
/// cover. A field whose files disagree shows &lt; keep &gt;, which leaves
/// each file's value alone; &lt; blank &gt; empties it.
/// </summary>
/// <remarks>
/// Edits are not written straight away. They are applied to the files in
/// memory when the selection changes or Save is pressed, and Save (Ctrl+S)
/// writes every file with unsaved edits as one undoable step.
/// </remarks>
public sealed partial class TagPanel : UserControl
{
    public const string Keep = "< keep >";
    public const string Blank = "< blank >";

    private readonly StackPanel _fields = new() { Spacing = 10 };
    private readonly List<(PanelItem Item, ComboBox Box, string Initial)> _boxes = [];
    private readonly List<(PanelItem Item, TextBlock Text)> _infos = [];
    private readonly Image _cover = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _coverText = new();
    private readonly TextBlock _count = new();
    private readonly Border _coverFrame;
    private readonly PillButton _prev;
    private readonly PillButton _next;
    private MainViewModel? _vm;
    private IReadOnlyList<AudioFile> _files = [];
    private List<CoverArt> _covers = [];
    private int _coverIndex;
    private bool _coversDiffer;

    public TagPanel()
    {
        _count.Style = Dialogs.FindStyle("HintText");
        _coverText.Style = Dialogs.FindStyle("HintText");
        _coverText.TextWrapping = TextWrapping.Wrap;
        _coverText.TextAlignment = TextAlignment.Center;

        var header = new Grid { Margin = new Thickness(18, 16, 14, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel { Spacing = 2 };
        titles.Children.Add(new TextBlock { Style = Dialogs.FindStyle("RuleText"), Text = "TAG PANEL" });
        titles.Children.Add(_count);
        header.Children.Add(titles);
        var save = new PillButton { Style = Dialogs.FindStyle("SecondaryButtonSmall"), Content = "Save", VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(save, "Write the changes to the files (Ctrl+S)");
        save.Click += async (_, _) => await SaveAsync();
        Grid.SetColumn(save, 1);
        header.Children.Add(save);

        _coverFrame = new Border
        {
            Width = 200,
            Height = 200,
            CornerRadius = (CornerRadius)Application.Current.Resources["RadiusCover"],
            BorderThickness = new Thickness(1),
            BorderBrush = Dialogs.Find("LineSoftBrush"),
            Background = Dialogs.Find("FieldFillBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            AllowDrop = true,
            Child = _cover,
        };
        _coverFrame.DragOver += (_, e) =>
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems)) e.AcceptedOperation = DataPackageOperation.Copy;
        };
        _coverFrame.Drop += async (_, e) =>
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var items = await e.DataView.GetStorageItemsAsync();
            var file = items.OfType<Windows.Storage.StorageFile>().FirstOrDefault();
            if (file is not null) await AddCoverFromFileAsync(file.Path);
        };
        _coverFrame.DoubleTapped += (_, _) => CoverPreviewRequested?.Invoke(this, CurrentCover);
        _coverFrame.ContextFlyout = CoverMenu();

        _prev = SmallIcon("", "Previous cover");
        _next = SmallIcon("", "Next cover");
        _prev.Click += (_, _) => ShowCover(_coverIndex - 1);
        _next.Click += (_, _) => ShowCover(_coverIndex + 1);
        var add = SmallIcon("", "Add cover…");
        add.Click += async (_, _) => await AddCoverAsync();
        var extract = SmallIcon("", "Extract cover…");
        extract.Click += async (_, _) => await ExtractCoverAsync();
        var remove = SmallIcon("", "Remove cover");
        remove.Click += (_, _) => RemoveCover();
        var coverButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var b in new[] { _prev, _next, add, extract, remove }) coverButtons.Children.Add(b);

        var coverArea = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 4) };
        coverArea.Children.Add(_coverFrame);
        coverArea.Children.Add(_coverText);
        coverArea.Children.Add(coverButtons);

        var body = new StackPanel { Spacing = 14, Padding = new Thickness(18, 0, 18, 18) };
        body.Children.Add(_fields);
        body.Children.Add(coverArea);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(header);
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        Content = root;
    }

    /// <summary>Asks the window to show a cover full size.</summary>
    public event EventHandler<CoverArt?>? CoverPreviewRequested;

    public Func<Task<string?>>? PickImage { get; set; }

    public Func<string, string, Task<string?>>? PickSave { get; set; }

    public CoverArt? CurrentCover => _coverIndex >= 0 && _coverIndex < _covers.Count ? _covers[_coverIndex] : null;

    private static PillButton SmallIcon(string glyph, string tip)
    {
        var button = new PillButton { Style = Dialogs.FindStyle("IconButtonSmall"), Content = new FontIcon { Glyph = glyph, FontSize = 12 } };
        ToolTipService.SetToolTip(button, tip);
        AutomationPropertiesHelper.SetName(button, tip);
        return button;
    }

    private MenuFlyout CoverMenu()
    {
        var menu = new MenuFlyout();
        void Add(string text, Func<Task> run)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += async (_, _) => await run();
            menu.Items.Add(item);
        }
        Add("Add cover…", AddCoverAsync);
        Add("Extract cover…", ExtractCoverAsync);
        Add("Remove cover", () =>
        {
            RemoveCover();
            return Task.CompletedTask;
        });
        menu.Items.Add(new MenuFlyoutSeparator());
        Add("Copy cover", CopyCoverAsync);
        Add("Paste cover", PasteCoverAsync);
        menu.Items.Add(new MenuFlyoutSeparator());
        var type = new MenuFlyoutSubItem { Text = "Cover type" };
        foreach (var t in Enum.GetValues<CoverType>())
        {
            var item = new MenuFlyoutItem { Text = CoverArt.TypeName(t) };
            item.Click += (_, _) => SetCoverType(t);
            type.Items.Add(item);
        }
        menu.Items.Add(type);
        return menu;
    }

    public void Attach(MainViewModel vm)
    {
        _vm = vm;
        Build();
    }

    /// <summary>Rebuilds the fields after the panel layout changed in Options.</summary>
    public void Build()
    {
        if (_vm is null) return;
        _fields.Children.Clear();
        _boxes.Clear();
        _infos.Clear();
        Grid? pair = null;
        foreach (var item in _vm.Settings.TagPanel)
        {
            FrameworkElement element;
            switch (item.Kind)
            {
                case PanelItemKind.Heading:
                    pair = null;
                    _fields.Children.Add(new TextBlock { Style = Dialogs.FindStyle("RuleText"), Text = item.Label.ToUpperInvariant(), Margin = new Thickness(0, 8, 0, 0) });
                    continue;
                case PanelItemKind.Info:
                    {
                        var text = new TextBlock { Style = Dialogs.FindStyle("MutedText"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
                        _infos.Add((item, text));
                        element = Dialogs.Field(item.Label, text);
                        break;
                    }
                default:
                    {
                        var box = new ComboBox
                        {
                            IsEditable = true,
                            HorizontalAlignment = HorizontalAlignment.Stretch,
                            IsTextSearchEnabled = false,
                        };
                        AutomationPropertiesHelper.SetName(box, item.Label);
                        _boxes.Add((item, box, string.Empty));
                        var label = new TextBlock { Style = Dialogs.FindStyle("FieldLabel"), Text = item.Label.ToUpperInvariant() };
                        var stack = new StackPanel { Spacing = 5 };
                        stack.Children.Add(label);
                        stack.Children.Add(box);
                        element = stack;
                        break;
                    }
            }
            if (item.Half)
            {
                if (pair is null)
                {
                    pair = new Grid { ColumnSpacing = 10 };
                    pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    pair.Children.Add(element);
                    _fields.Children.Add(pair);
                }
                else
                {
                    Grid.SetColumn(element, 1);
                    pair.Children.Add(element);
                    pair = null;
                }
            }
            else
            {
                pair = null;
                _fields.Children.Add(element);
            }
        }
        Load(_files);
    }

    private static string FieldValue(AudioFile file, string field) => field.ToUpperInvariant() switch
    {
        "_FILENAME" => file.FileNameWithoutExtension,
        "_DIRECTORY" => file.Directory,
        _ => file.Fields.Joined(field),
    };

    /// <summary>Fills the panel from a selection.</summary>
    public void Load(IReadOnlyList<AudioFile> files)
    {
        _files = files;
        _count.Text = files.Count switch
        {
            0 => "Nothing selected",
            1 => files[0].FileName,
            _ => $"{files.Count} files selected",
        };
        for (var i = 0; i < _boxes.Count; i++)
        {
            var (item, box, _) = _boxes[i];
            var values = files.Select(f => FieldValue(f, item.Field)).Distinct(StringComparer.Ordinal).ToList();
            var initial = files.Count == 0 ? string.Empty : values.Count == 1 ? values[0] : Keep;
            box.Items.Clear();
            if (files.Count > 1)
            {
                box.Items.Add(Keep);
                box.Items.Add(Blank);
            }
            foreach (var v in values.Where(v => v.Length > 0).Take(50)) box.Items.Add(v);
            foreach (var v in Suggestions(item.Field).Where(v => !values.Contains(v))) box.Items.Add(v);
            box.Text = initial;
            box.IsEnabled = files.Count > 0;
            _boxes[i] = (item, box, initial);
        }
        foreach (var (item, text) in _infos)
        {
            text.Text = files.Count == 0 ? string.Empty
                : string.Join(" / ", files.Select(f => Script.Run(item.Field, new ScriptContext(f))).Distinct().Take(3)) + (files.Count > 1 && files.Select(f => Script.Run(item.Field, new ScriptContext(f))).Distinct().Skip(3).Any() ? " …" : string.Empty);
        }
        LoadCovers();
    }

    private IEnumerable<string> Suggestions(string field)
    {
        if (_vm is not null && _vm.Settings.FieldValues.TryGetValue(field, out var list)) return list;
        return field.Equals("GENRE", StringComparison.OrdinalIgnoreCase) ? Genres.All : [];
    }

    /// <summary>Whether any field was changed since the panel was filled.</summary>
    public bool HasEdits => _boxes.Any(b => b.Box.Text != b.Initial);

    /// <summary>
    /// Applies the edited fields to the files in memory and marks them
    /// unsaved. Returns the files it changed.
    /// </summary>
    public List<AudioFile> Apply()
    {
        var changed = new HashSet<AudioFile>();
        if (_vm is null) return [];
        for (var i = 0; i < _boxes.Count; i++)
        {
            var (item, box, initial) = _boxes[i];
            var text = box.Text ?? string.Empty;
            if (text == initial || text == Keep) continue;
            var field = item.Field.ToUpperInvariant();
            foreach (var file in _files)
            {
                if (field is "_FILENAME" or "_DIRECTORY")
                {
                    if (text == Blank || text.Length == 0) continue;
                    var pending = _vm.PendingMoves.TryGetValue(file, out var p) ? p : (null, null);
                    _vm.PendingMoves[file] = field == "_FILENAME" ? (text, pending.Dir) : (pending.Name, text);
                    changed.Add(file);
                    continue;
                }
                var value = text == Blank ? string.Empty : text;
                if (file.Fields.Joined(field) == value) continue;
                if (value.Length == 0) file.Fields.Remove(field);
                else file.Fields.SetJoined(field, value);
                file.IsDirty = true;
                changed.Add(file);
            }
            _boxes[i] = (item, box, text);
        }
        if (changed.Count > 0)
        {
            _vm.RefreshFiles(changed);
            _vm.UnsavedChanged();
        }
        return [.. changed];
    }

    public async Task SaveAsync()
    {
        if (_vm is null) return;
        Apply();
        await _vm.SaveDirtyAsync();
        Load(_files);
    }

    // ------------------------------------------------------------ covers

    private void LoadCovers()
    {
        var first = _files.FirstOrDefault();
        _covers = first?.Covers.ToList() ?? [];
        var hash = string.Join("|", _covers.Select(c => c.Hash));
        _coversDiffer = _files.Skip(1).Any(f => string.Join("|", f.Covers.Select(c => c.Hash)) != hash);
        ShowCover(0);
    }

    private void ShowCover(int index)
    {
        if (_coversDiffer)
        {
            _cover.Source = null;
            _coverText.Text = "The selected files have different covers";
            _prev.Visibility = _next.Visibility = Visibility.Collapsed;
            return;
        }
        if (_covers.Count == 0)
        {
            _coverIndex = 0;
            _cover.Source = null;
            _coverText.Text = _files.Count == 0 ? string.Empty : "No cover";
            _prev.Visibility = _next.Visibility = Visibility.Collapsed;
            return;
        }
        _coverIndex = Math.Clamp(index, 0, _covers.Count - 1);
        var cover = _covers[_coverIndex];
        _ = SetImageAsync(_cover, cover.Data);
        var size = cover.Width > 0 ? $"{cover.Width}×{cover.Height} · " : string.Empty;
        _coverText.Text = $"{CoverArt.TypeName(cover.Type)} · {size}{Format.Size(cover.Data.Length)}"
            + (_covers.Count > 1 ? $" · {_coverIndex + 1} of {_covers.Count}" : string.Empty);
        _prev.Visibility = _next.Visibility = _covers.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    public static async Task SetImageAsync(Image image, byte[] data, int decodeWidth = 400)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(data);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            var bitmap = new BitmapImage();
            if (decodeWidth > 0) bitmap.DecodePixelWidth = decodeWidth;
            await bitmap.SetSourceAsync(stream);
            image.Source = bitmap;
        }
        catch (Exception)
        {
            image.Source = null;
        }
    }

    private void ChangeCovers(string what, Action<AudioFile> change)
    {
        if (_vm is null || _files.Count == 0) return;
        foreach (var file in _files)
        {
            change(file);
            file.IsDirty = true;
        }
        _vm.RefreshFiles(_files);
        _vm.UnsavedChanged();
        _vm.Message = what + " (not saved yet)";
        LoadCovers();
    }

    public async Task AddCoverFromFileAsync(string path)
    {
        byte[] data;
        try
        {
            data = await File.ReadAllBytesAsync(path);
        }
        catch (IOException error)
        {
            if (_vm is not null) _vm.Message = "Could not read the image: " + error.Message;
            return;
        }
        AddCover(data);
    }

    private void AddCover(byte[] data)
    {
        var mime = CoverArt.Sniff(data);
        if (!mime.StartsWith("image/", StringComparison.Ordinal))
        {
            if (_vm is not null) _vm.Message = "That file is not an image.";
            return;
        }
        var cover = new CoverArt(data, mime);
        ChangeCovers("Cover added", file =>
        {
            file.Covers.RemoveAll(c => c.Type == CoverType.FrontCover);
            file.Covers.Insert(0, cover.Clone());
        });
    }

    private async Task AddCoverAsync()
    {
        if (_files.Count == 0 || PickImage is null) return;
        var path = await PickImage();
        if (path is not null) await AddCoverFromFileAsync(path);
    }

    private async Task ExtractCoverAsync()
    {
        var cover = CurrentCover;
        if (cover is null || PickSave is null || _files.Count == 0) return;
        var suggested = "folder." + cover.Extension;
        var path = await PickSave(suggested, _files[0].Directory);
        if (path is null) return;
        try
        {
            await File.WriteAllBytesAsync(path, cover.Data);
            if (_vm is not null) _vm.Message = "Cover saved to " + path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (_vm is not null) _vm.Message = "Could not save the cover: " + error.Message;
        }
    }

    private void RemoveCover()
    {
        if (_files.Count == 0) return;
        var cover = CurrentCover;
        ChangeCovers("Cover removed", file =>
        {
            if (_coversDiffer || cover is null) file.Covers.Clear();
            else file.Covers.RemoveAll(c => c.Hash == cover.Hash);
        });
    }

    private void SetCoverType(CoverType type)
    {
        var cover = CurrentCover;
        if (cover is null) return;
        ChangeCovers("Cover type changed", file =>
        {
            foreach (var c in file.Covers.Where(c => c.Hash == cover.Hash)) c.Type = type;
        });
    }

    private async Task CopyCoverAsync()
    {
        var cover = CurrentCover;
        if (cover is null) return;
        var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(cover.Data);
            await writer.StoreAsync();
            writer.DetachStream();
        }
        var package = new DataPackage();
        package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
        Clipboard.SetContent(package);
    }

    private async Task PasteCoverAsync()
    {
        var view = Clipboard.GetContent();
        if (view.Contains(StandardDataFormats.Bitmap))
        {
            var reference = await view.GetBitmapAsync();
            using var stream = await reference.OpenReadAsync();
            var bytes = new byte[stream.Size];
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)stream.Size);
            reader.ReadBytes(bytes);
            var data = bytes;
            if (!CoverArt.Sniff(bytes).StartsWith("image/", StringComparison.Ordinal))
            {
                // Clipboard bitmaps arrive as BMP; store them as PNG.
                data = CoverProcessor.Instance.Adjust(bytes, 0, "png", 90, true)?.Data ?? bytes;
            }
            AddCover(data);
        }
        else if (view.Contains(StandardDataFormats.StorageItems))
        {
            var items = await view.GetStorageItemsAsync();
            if (items.OfType<Windows.Storage.StorageFile>().FirstOrDefault() is { } file) await AddCoverFromFileAsync(file.Path);
        }
    }
}

/// <summary>Sets the accessible name on an element.</summary>
internal static class AutomationPropertiesHelper
{
    public static void SetName(DependencyObject element, string name) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(element, name);
}
