using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;

namespace Ricochet.Mp3Tag.Views.Controls;

/// <summary>
/// A placeholder row while files are being read: soft bars where the cells
/// will be, gently pulsing.
/// </summary>
/// <remarks>
/// The pulse is skipped when Windows is asked for fewer animations, which
/// App.xaml.cs records by setting MotionLift to zero; the bars then rest at
/// a steady half strength.
/// </remarks>
public sealed partial class SkeletonRow : StackPanel
{
    /// <param name="widths">The width of each bar, one per column.</param>
    public SkeletonRow(IEnumerable<double> widths)
    {
        Orientation = Orientation.Horizontal;
        Height = Design.Tokens.Size("ListRowHeight");
        Spacing = Design.Tokens.Size("SpaceLg");
        Padding = new Thickness(Design.Tokens.Size("SpaceMd"), 0, 0, 0);
        AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);

        var fill = (Brush)Application.Current.Resources["Film3Brush"];
        foreach (var width in widths)
        {
            Children.Add(new Rectangle
            {
                // The bar is shorter than its column, as the text would be.
                Width = Math.Max(16, width * 0.6),
                Height = 8,
                RadiusX = 4,
                RadiusY = 4,
                Fill = fill,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        Opacity = 0.5;
        if (Design.Tokens.Size("MotionLift") == 0) return;

        var pulse = new DoubleAnimation
        {
            From = 0.35,
            To = 0.8,
            Duration = new Duration(TimeSpan.FromMilliseconds(900)),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Storyboard.SetTarget(pulse, this);
        Storyboard.SetTargetProperty(pulse, nameof(Opacity));
        var story = new Storyboard();
        story.Children.Add(pulse);
        Loaded += (_, _) => story.Begin();
        Unloaded += (_, _) => story.Stop();
    }
}
