using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Ricochet.Mp3Tag.Views.Controls;

/// <summary>
/// A labelled command in the command bar: an icon and a word, and a chevron
/// when it opens a menu ("Convert ▾").
/// </summary>
/// <remarks>
/// A PillButton in the CommandButton style. When the bar is too narrow the
/// label folds away (<see cref="IsCompact"/>) and the tooltip carries it, so
/// the command stays reachable instead of scrolling out of sight.
/// </remarks>
public sealed partial class CommandButton : PillButton
{
    private readonly FontIcon _icon = new() { FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _label = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly FontIcon _chevron = new() { Glyph = "", FontSize = 8, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private MenuFlyout? _menu;
    private bool _compact;

    public CommandButton()
    {
        Style = (Style)Application.Current.Resources["CommandButton"];
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Design.Tokens.Size("SpaceSm") };
        row.Children.Add(_icon);
        row.Children.Add(_label);
        row.Children.Add(_chevron);
        Content = row;
        Click += (_, _) => _menu?.ShowAt(this, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
    }

    public CommandButton(string glyph, string label)
        : this()
    {
        Glyph = glyph;
        Label = label;
    }

    /// <summary>A Segoe Fluent Icons glyph.</summary>
    public string Glyph
    {
        get => _icon.Glyph;
        set => _icon.Glyph = value;
    }

    public string Label
    {
        get => _label.Text;
        set
        {
            _label.Text = value;
            AutomationProperties.SetName(this, value);
            ToolTipService.SetToolTip(this, value);
        }
    }

    /// <summary>A menu opened by the button. Setting one shows the chevron.</summary>
    public MenuFlyout? Menu
    {
        get => _menu;
        set
        {
            _menu = value;
            _chevron.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>Icon only, for a narrow bar. The label stays in the tooltip
    /// and the accessible name.</summary>
    public bool IsCompact
    {
        get => _compact;
        set
        {
            _compact = value;
            _label.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
