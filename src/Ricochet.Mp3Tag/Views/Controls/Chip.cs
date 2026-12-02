using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ricochet.Mp3Tag.Views.Controls;

/// <summary>How a chip is coloured.</summary>
public enum ChipTone
{
    Neutral,
    Accent,
    Ok,
    Warn,
    Bad,
}

/// <summary>
/// A small fact in a pill: a format, a bitrate, a tag type, "12 of 340".
/// </summary>
/// <remarks>
/// A Border in the MonoChip style, wrapped because Border is sealed, so it
/// matches the site's chips. The tone tints the fill and outline the way
/// the site's status chips do (the colour at 15 per cent behind, 40 per
/// cent as the edge), and the text stays readable in every tone.
/// </remarks>
public sealed partial class Chip : Grid
{
    private readonly FontIcon _icon = new() { FontSize = 11, Margin = new Thickness(0, 0, 5, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _text = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _pill = new();
    private ChipTone _tone;

    public Chip()
    {
        _pill.Style = (Style)Application.Current.Resources["MonoChip"];
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        _text.FontFamily = (FontFamily)Application.Current.Resources["MonoFont"];
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_icon);
        row.Children.Add(_text);
        _pill.Child = row;
        Children.Add(_pill);
        Paint();
    }

    public Chip(string text, ChipTone tone = ChipTone.Neutral)
        : this()
    {
        Text = text;
        Tone = tone;
    }

    public string Text
    {
        get => _text.Text;
        set
        {
            _text.Text = value;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, value);
        }
    }

    /// <summary>A Segoe Fluent Icons glyph before the text, or null.</summary>
    public string? Glyph
    {
        get => _icon.Visibility == Visibility.Visible ? _icon.Glyph : null;
        set
        {
            _icon.Glyph = value ?? string.Empty;
            _icon.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    public ChipTone Tone
    {
        get => _tone;
        set
        {
            _tone = value;
            Paint();
        }
    }

    private void Paint()
    {
        static Brush B(string key) => (Brush)Application.Current.Resources[key];
        (string? fill, string? edge, string text) = _tone switch
        {
            ChipTone.Accent => ("AccentSoftBrush", "AccentEdgeBrush", "FgBrush"),
            ChipTone.Ok => ("OkSoftBrush", "OkEdgeBrush", "OkBrush"),
            ChipTone.Warn => ("WarnSoftBrush", "WarnEdgeBrush", "WarnBrush"),
            ChipTone.Bad => ("BadSoftBrush", "BadEdgeBrush", "BadBrush"),
            _ => (null, null, "Fg2Brush"),
        };
        // Neutral keeps the MonoChip style's own fill and outline.
        if (fill is null) _pill.ClearValue(Border.BackgroundProperty);
        else _pill.Background = B(fill);
        if (edge is null) _pill.ClearValue(Border.BorderBrushProperty);
        else _pill.BorderBrush = B(edge);
        _text.Foreground = B(text);
        _icon.Foreground = B(text);
    }
}
