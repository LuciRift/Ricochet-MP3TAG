using System.ComponentModel;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Ricochet.Mp3Tag.Services;
using Ricochet.Mp3Tag.ViewModels;
using Windows.Foundation;

namespace Ricochet.Mp3Tag.Views;

/// <summary>The file list's column widths, shared by the header and every
/// row so a resize moves them all.</summary>
public static class ColumnLayout
{
    public const double Inset = 12;

    public static List<ColumnDef> Columns { get; private set; } = [];

    public static event EventHandler? Changed;

    public static double TotalWidth => Inset + Columns.Sum(c => c.Width) + 12;

    public static void Set(List<ColumnDef> columns)
    {
        Columns = columns;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Resized() => Changed?.Invoke(null, EventArgs.Empty);

    /// <summary>The column under an x position in a row, or -1.</summary>
    public static int At(double x)
    {
        var left = Inset;
        for (var i = 0; i < Columns.Count; i++)
        {
            if (x >= left && x < left + Columns[i].Width) return i;
            left += Columns[i].Width;
        }
        return -1;
    }

    public static double Left(int index) => Inset + Columns.Take(index).Sum(c => c.Width);
}

/// <summary>
/// One row of the file list: a TextBlock per column, laid out at the shared
/// column widths. A Panel rather than a Grid so a resize is one arrange pass
/// and nothing is rebuilt.
/// </summary>
public sealed partial class RowCells : Panel
{
    private FileRow? _row;
    private static Brush? _fg;
    private static Brush? _bad;
    private static FontFamily? _mono;

    public RowCells()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        DataContextChanged += (_, args) => Bind(args.NewValue as FileRow);
        Loaded += (_, _) => ColumnLayout.Changed += OnLayout;
        Unloaded += (_, _) => ColumnLayout.Changed -= OnLayout;
    }

    private void OnLayout(object? sender, EventArgs e)
    {
        Fill();
        InvalidateMeasure();
    }

    private void Bind(FileRow? row)
    {
        if (_row is not null) _row.PropertyChanged -= OnRow;
        _row = row;
        if (_row is not null) _row.PropertyChanged += OnRow;
        Fill();
    }

    private void OnRow(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FileRow.Cells) or nameof(FileRow.HasError)) Fill();
    }

    private void Fill()
    {
        _fg ??= Dialogs.Find("FgBrush");
        _bad ??= Dialogs.Find("BadBrush");
        _mono ??= (FontFamily)Application.Current.Resources["MonoFont"];
        var cells = _row?.Cells ?? [];
        var columns = ColumnLayout.Columns;
        while (Children.Count < columns.Count)
        {
            Children.Add(new TextBlock
            {
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                Padding = new Thickness(0, 0, 10, 0),
            });
        }
        while (Children.Count > columns.Count) Children.RemoveAt(Children.Count - 1);
        for (var i = 0; i < Children.Count; i++)
        {
            var text = (TextBlock)Children[i];
            text.Text = i < cells.Length ? cells[i] : string.Empty;
            text.Foreground = _row?.HasError == true ? _bad : _fg;
            text.TextAlignment = columns[i].Numeric ? TextAlignment.Right : TextAlignment.Left;
            text.FontFamily = columns[i].Numeric ? _mono : FontFamily.XamlAutoFontFamily;
            text.FontStyle = _row?.File.IsDirty == true ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var columns = ColumnLayout.Columns;
        for (var i = 0; i < Children.Count && i < columns.Count; i++)
        {
            Children[i].Measure(new Size(columns[i].Width, 28));
        }
        return new Size(ColumnLayout.TotalWidth, 28);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = ColumnLayout.Columns;
        var x = ColumnLayout.Inset;
        for (var i = 0; i < Children.Count && i < columns.Count; i++)
        {
            Children[i].Arrange(new Rect(x, 0, columns[i].Width, finalSize.Height));
            x += columns[i].Width;
        }
        return finalSize;
    }
}

/// <summary>A drag handle with the left-right resize cursor.</summary>
public sealed partial class ResizeGrip : Grid
{
    public ResizeGrip()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
    }
}

/// <summary>The bar between the Tag Panel and the file list.</summary>
public sealed partial class Splitter : Grid
{
    private bool _dragging;
    private double _startX;
    private double _startWidth;

    public Splitter()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        Children.Add(new Border
        {
            Width = 2,
            Height = 40,
            CornerRadius = new CornerRadius(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Dialogs.Find("LineBrush"),
        });
        PointerPressed += (_, e) =>
        {
            _dragging = CapturePointer(e.Pointer);
            _startX = e.GetCurrentPoint(null).Position.X;
            _startWidth = Target?.Width.Value ?? 0;
        };
        PointerMoved += (_, e) =>
        {
            if (!_dragging || Target is null) return;
            var moved = e.GetCurrentPoint(null).Position.X - _startX;
            var width = Math.Clamp(_startWidth + (GrowsLeft ? -moved : moved), Minimum, Maximum);
            Target.Width = new GridLength(width);
        };
        PointerReleased += (_, e) => End(e);
        PointerCaptureLost += (_, e) => End(e);
    }

    public ColumnDefinition? Target { get; set; }

    /// <summary>True when the splitter sits on the left of the column it
    /// sizes, so dragging left makes that column wider.</summary>
    public bool GrowsLeft { get; set; }

    public double Minimum { get; set; } = 220;

    public double Maximum { get; set; } = 720;

    public event EventHandler<double>? Resized;

    private void End(PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleasePointerCapture(e.Pointer);
        if (Target is not null) Resized?.Invoke(this, Target.Width.Value);
    }
}

/// <summary>
/// The file list's header: a cell per column that sorts on click, with a grip
/// on its right edge that resizes it.
/// </summary>
public sealed class ListHeader
{
    private readonly StackPanel _host;
    private readonly MainViewModel _vm;

    public ListHeader(StackPanel host, MainViewModel vm)
    {
        _host = host;
        _vm = vm;
    }

    public event EventHandler<RightTappedRoutedEventArgs>? ContextRequested;

    public void Build()
    {
        _host.Children.Clear();
        foreach (var column in ColumnLayout.Columns)
        {
            _host.Children.Add(Cell(column));
        }
        _host.Children.Add(new Border { Width = 12 });
    }

    private Grid Cell(ColumnDef column)
    {
        var cell = new Grid { Width = column.Width, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        var sorted = _vm.Settings.SortColumn == column.Name;
        var label = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = column.Numeric ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, column.Numeric ? 12 : 0, 0),
        };
        label.Children.Add(new TextBlock
        {
            Style = Dialogs.FindStyle("FieldLabel"),
            Text = column.Name.ToUpperInvariant(),
            Foreground = Dialogs.Find(sorted ? "FgBrush" : "Fg2Brush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (sorted)
        {
            label.Children.Add(new FontIcon
            {
                Glyph = _vm.Settings.SortDescending ? "" : "",
                FontSize = 9,
                Foreground = Dialogs.Find("AccentBrush"),
            });
        }
        cell.Children.Add(label);
        ToolTipService.SetToolTip(cell, $"{column.Name}: {column.Value}\nClick to sort, again to reverse.");
        cell.Tapped += (_, _) => _vm.SortBy(column);
        cell.RightTapped += (_, e) => ContextRequested?.Invoke(cell, e);

        var grip = new ResizeGrip { Width = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, -4, 6) };
        grip.Children.Add(new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Center, Background = Dialogs.Find("LineSoftBrush") });
        var dragging = false;
        double startX = 0, startWidth = 0;
        grip.PointerPressed += (_, e) =>
        {
            dragging = grip.CapturePointer(e.Pointer);
            startX = e.GetCurrentPoint(null).Position.X;
            startWidth = column.Width;
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (!dragging) return;
            column.Width = Math.Max(36, startWidth + e.GetCurrentPoint(null).Position.X - startX);
            cell.Width = column.Width;
            ColumnLayout.Resized();
        };
        void End(PointerRoutedEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            grip.ReleasePointerCapture(e.Pointer);
            _vm.SaveSettings();
        }
        grip.PointerReleased += (_, e) => End(e);
        grip.PointerCaptureLost += (_, e) => End(e);
        grip.Tapped += (_, e) => e.Handled = true;
        grip.DoubleTapped += (_, e) =>
        {
            // Fit the column to its longest value, as far as the shown rows go.
            var index = ColumnLayout.Columns.IndexOf(column);
            var longest = _vm.Rows.Take(2000).Select(r => index < r.Cells.Length ? r.Cells[index].Length : 0).DefaultIfEmpty(0).Max();
            column.Width = Math.Clamp(longest * 7.2 + 24, Math.Max(48, column.Name.Length * 8 + 24), 600);
            cell.Width = column.Width;
            ColumnLayout.Resized();
            _vm.SaveSettings();
            e.Handled = true;
        };
        cell.Children.Add(grip);
        return cell;
    }
}
