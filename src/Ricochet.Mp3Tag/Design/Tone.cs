using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Ricochet.Mp3Tag.Design;

/// <summary>
/// The colour a chip is shown in, from a short status word.
/// </summary>
/// <remarks>
/// Called from x:Bind in templates. "ok" is the success green, "warn" amber,
/// "bad" red, "muted" film, and anything else the accent. The words are
/// always shown too, so colour is never the only signal.
/// </remarks>
public static class Tone
{
    private static Brush Find(string key) => (Brush)Application.Current.Resources[key];

    public static Brush Fill(string? tone) => Find(tone switch
    {
        "ok" => "OkSoftBrush",
        "warn" => "WarnSoftBrush",
        "bad" => "BadSoftBrush",
        "muted" => "Film2Brush",
        _ => "AccentSoftBrush",
    });

    public static Brush Edge(string? tone) => Find(tone switch
    {
        "ok" => "OkEdgeBrush",
        "warn" => "WarnEdgeBrush",
        "bad" => "BadEdgeBrush",
        "muted" => "LineSoftBrush",
        _ => "AccentEdgeBrush",
    });

    public static Brush Ink(string? tone) => Find(tone switch
    {
        "ok" => "OkBrush",
        "warn" => "WarnBrush",
        "bad" => "BadBrush",
        "muted" => "Fg3Brush",
        _ => "AccentStrongBrush",
    });
}
