using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Design;
using Ricochet.Mp3Tag.ViewModels;
using Ricochet.Mp3Tag.Views.Controls;

namespace Ricochet.Mp3Tag.Views;

/// <summary>
/// The strip at the top of the file list: where the files are, how many,
/// how long and how large, and whether a filter is hiding some of them.
/// </summary>
/// <remarks>
/// Each folder in the path opens on a click, so going up a level is one
/// step. When a filter is on, a chip says how many of the files it shows,
/// with a button that clears it.
/// </remarks>
public sealed partial class ListBar : Grid
{
    private readonly MainWindow _w;
    private readonly StackPanel _crumbs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _right = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Chip _filtered = new(string.Empty, ChipTone.Accent) { Glyph = "" };
    private readonly PillButton _clear;
    private readonly Chip _summary = new(string.Empty);
    private readonly StackPanel _filter = new() { Orientation = Orientation.Horizontal, Spacing = 2 };

    public ListBar(MainWindow w)
    {
        _w = w;
        Height = Tokens.Size("ListHeaderHeight") + Tokens.Size("SpaceXs");
        Padding = new Thickness(Tokens.Size("SpaceMd"), 0, Tokens.Size("SpaceMd"), 0);
        ColumnSpacing = Tokens.Size("SpaceMd");
        BorderThickness = new Thickness(0, 0, 0, 1);
        BorderBrush = Dialogs.Find("LineSoftBrush");
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        AutomationProperties.SetName(this, "Folder and totals");

        Children.Add(_crumbs);

        _right.Spacing = Tokens.Size("SpaceSm");
        _clear = new PillButton { Style = Dialogs.FindStyle("IconButtonSmall"), Width = 24, Height = 24, Content = new FontIcon { Glyph = "", FontSize = 9 } };
        ToolTipService.SetToolTip(_clear, "Clear the filter (Esc)");
        AutomationProperties.SetName(_clear, "Clear the filter");
        _clear.Click += (_, _) => _w.ToggleFilter(false);

        _filter.Children.Add(_filtered);
        _filter.Children.Add(_clear);
        _right.Children.Add(_filter);
        _right.Children.Add(_summary);
        SetColumn(_right, 1);
        Children.Add(_right);

        w.Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.Subtitle)) BuildCrumbs();
            if (e.PropertyName is nameof(MainViewModel.TotalStatus)) SyncTotals();
        };
        SizeChanged += (_, _) => BuildCrumbs();
        BuildCrumbs();
        SyncTotals();
    }

    private void BuildCrumbs()
    {
        _crumbs.Children.Clear();
        _crumbs.Children.Add(new FontIcon { Glyph = "", FontSize = 14, Foreground = Dialogs.Find("Fg3Brush"), Margin = new Thickness(0, 0, Tokens.Size("SpaceSm"), 0) });

        // A narrow list keeps fewer folders before it folds the rest.
        var keep = ActualWidth is > 0 and < 640 ? 2 : 4;
        var crumbs = ListPresentation.Crumbs(_w.Vm.Directory, keep);
        if (crumbs.Count == 0)
        {
            _crumbs.Children.Add(new TextBlock { Style = Dialogs.FindStyle("MutedText"), Text = "No folder open", VerticalAlignment = VerticalAlignment.Center });
            return;
        }
        for (var i = 0; i < crumbs.Count; i++)
        {
            if (i > 0)
            {
                _crumbs.Children.Add(new FontIcon { Glyph = "", FontSize = 8, Foreground = Dialogs.Find("Fg3Brush"), Margin = new Thickness(2, 0, 2, 0) });
            }
            _crumbs.Children.Add(i == crumbs.Count - 1 ? Here(crumbs[i]) : Step(crumbs[i]));
        }
    }

    /// <summary>The open folder: plain text, it is already open.</summary>
    private static TextBlock Here(Crumb crumb)
    {
        var text = new TextBlock
        {
            Text = crumb.Name,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = Dialogs.Find("FgBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 320,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(Tokens.Size("SpaceXs"), 0, 0, 0),
        };
        if (crumb.Path is not null) ToolTipService.SetToolTip(text, crumb.Path);
        return text;
    }

    private UIElement Step(Crumb crumb)
    {
        // The rail's quiet row button: plain text until the pointer is on it.
        var button = new Button
        {
            Style = (Style)Application.Current.Resources["RailButton"],
            Content = new TextBlock { Text = crumb.Name, TextTrimming = TextTrimming.CharacterEllipsis },
            HorizontalAlignment = HorizontalAlignment.Left,
            MinHeight = 28,
            Padding = new Thickness(8, 0, 8, 0),
            MaxWidth = 180,
            IsEnabled = crumb.Path is not null,
        };
        var path = crumb.Path;
        if (path is not null)
        {
            ToolTipService.SetToolTip(button, "Open " + path);
            AutomationProperties.SetName(button, "Open " + path);
            button.Click += async (_, _) => await _w.Vm.LoadAsync([path], add: false);
        }
        return button;
    }

    private void SyncTotals()
    {
        var vm = _w.Vm;
        var shown = vm.Rows.Select(r => r.File).ToList();
        var filtering = vm.AllFiles.Count > 0 && shown.Count != vm.AllFiles.Count;
        _filtered.Text = $"Filtered: {shown.Count} of {vm.AllFiles.Count}";
        _filter.Visibility = filtering ? Visibility.Visible : Visibility.Collapsed;
        _summary.Text = ListPresentation.Summary(shown);
        _summary.Visibility = shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
