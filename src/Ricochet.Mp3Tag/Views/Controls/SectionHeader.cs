using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ricochet.Mp3Tag.Views.Controls;

/// <summary>
/// The heading over a group: a rail section ("RECENT"), an inspector group
/// ("ALBUM"). Small spaced capitals, an optional count or note after it, an
/// optional action at the end, and optionally a chevron that folds the
/// group's body away.
/// </summary>
public sealed partial class SectionHeader : Grid
{
    private readonly TextBlock _title;
    private readonly TextBlock _detail;
    private readonly FontIcon _chevron;
    private readonly ContentPresenter _action = new() { VerticalAlignment = VerticalAlignment.Center };
    private UIElement? _body;
    private bool _collapsible;
    private bool _expanded = true;

    public SectionHeader()
    {
        static Style S(string key) => (Style)Application.Current.Resources[key];
        MinHeight = 28;
        ColumnSpacing = Design.Tokens.Size("SpaceSm");
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _chevron = new FontIcon
        {
            Glyph = "",
            FontSize = 9,
            Foreground = (Brush)Application.Current.Resources["Fg3Brush"],
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
            RenderTransform = new RotateTransform(),
            Visibility = Visibility.Collapsed,
        };
        _title = new TextBlock { Style = S("RuleText"), VerticalAlignment = VerticalAlignment.Center };
        _detail = new TextBlock { Style = S("HintText"), TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center };
        SetColumn(_title, 1);
        SetColumn(_detail, 2);
        SetColumn(_action, 3);
        Children.Add(_chevron);
        Children.Add(_title);
        Children.Add(_detail);
        Children.Add(_action);

        Tapped += (_, e) =>
        {
            if (!_collapsible || e.OriginalSource is DependencyObject source && IsInsideAction(source)) return;
            IsExpanded = !IsExpanded;
        };
        KeyDown += (_, e) =>
        {
            if (!_collapsible || e.Key is not (Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Space)) return;
            e.Handled = true;
            IsExpanded = !IsExpanded;
        };
    }

    public SectionHeader(string title)
        : this() => Title = title;

    /// <summary>Raised when the group is folded or unfolded by the user.</summary>
    public event EventHandler<bool>? Toggled;

    /// <summary>Shown in capitals.</summary>
    public string Title
    {
        get => _title.Text;
        set
        {
            _title.Text = value.ToUpperInvariant();
            AutomationProperties.SetName(this, value);
        }
    }

    /// <summary>A count or short note after the title.</summary>
    public string Detail
    {
        get => _detail.Text;
        set => _detail.Text = value;
    }

    /// <summary>A small button or link at the end of the row.</summary>
    public UIElement? Action
    {
        get => _action.Content as UIElement;
        set => _action.Content = value;
    }

    /// <summary>The element folded away with the header. Its visibility
    /// follows <see cref="IsExpanded"/>.</summary>
    public UIElement? Body
    {
        get => _body;
        set
        {
            _body = value;
            Apply(false);
        }
    }

    /// <summary>Shows the chevron and lets a click or Enter fold the body.</summary>
    public bool Collapsible
    {
        get => _collapsible;
        set
        {
            _collapsible = value;
            _chevron.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            IsTabStop = value;
            UseSystemFocusVisuals = value;
            Apply(false);
        }
    }

    public bool IsExpanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value) return;
            _expanded = value;
            Apply(true);
        }
    }

    private void Apply(bool raise)
    {
        if (_body is not null) _body.Visibility = _expanded ? Visibility.Visible : Visibility.Collapsed;
        ((RotateTransform)_chevron.RenderTransform).Angle = _expanded ? 0 : -90;
        if (_collapsible)
        {
            AutomationProperties.SetAccessibilityView(this, AccessibilityView.Content);
            AutomationProperties.SetHelpText(this, _expanded ? "Expanded" : "Collapsed");
        }
        if (raise) Toggled?.Invoke(this, _expanded);
    }

    private bool IsInsideAction(DependencyObject element)
    {
        for (var e = element; e is not null && !ReferenceEquals(e, this); e = VisualTreeHelper.GetParent(e))
        {
            if (ReferenceEquals(e, _action)) return true;
        }
        return false;
    }
}
