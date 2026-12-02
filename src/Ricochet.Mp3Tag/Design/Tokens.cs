using Microsoft.UI.Xaml;
using Windows.UI;

namespace Ricochet.Mp3Tag.Design;

/// <summary>
/// The design tokens in Themes/Tokens.xaml, for views built in code.
/// </summary>
/// <remarks>
/// Most of the app's screens are built in C#, and those used to write their
/// gaps and colours as literals. Reading them from here keeps a view on the
/// same rhythm and palette as the markup, and a token changed in the XAML
/// changes everywhere.
/// </remarks>
public static class Tokens
{
    /// <summary>A size or spacing token, such as <c>SpaceMd</c> or
    /// <c>ListRowHeight</c>.</summary>
    public static double Size(string key) => (double)Application.Current.Resources[key];

    /// <summary>A colour token, such as <c>FgColor</c> or <c>ScrimColor</c>.</summary>
    public static Color Color(string key) => (Color)Application.Current.Resources[key];

    /// <summary>The same spacing token on every side.</summary>
    public static Thickness Pad(string key) => new(Size(key));

    /// <summary>One spacing token across, another down.</summary>
    public static Thickness Pad(string horizontal, string vertical) =>
        new(Size(horizontal), Size(vertical), Size(horizontal), Size(vertical));
}
