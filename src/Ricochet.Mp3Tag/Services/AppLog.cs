using System.Collections.ObjectModel;

namespace Ricochet.Mp3Tag.Services;

/// <summary>
/// An in-memory diagnostics log for the Settings page.
/// </summary>
/// <remarks>
/// Never written to disk: a log of which servers were reached, as whom, is
/// not something to leave lying on a laptop. It holds the last 200 lines and
/// is marshalled to the UI thread by whoever installs <see cref="OnUi"/>.
/// </remarks>
public static class AppLog
{
    private const int Keep = 200;

    public static ObservableCollection<string> Lines { get; } = [];

    /// <summary>Set by the window so lines from background threads reach the
    /// collection on the UI thread.</summary>
    public static Action<Action> OnUi { get; set; } = work => work();

    public static void Write(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss}  {message}";
        System.Diagnostics.Debug.WriteLine("[ssh] " + line);
        OnUi(() =>
        {
            Lines.Insert(0, line);
            while (Lines.Count > Keep) Lines.RemoveAt(Lines.Count - 1);
        });
    }
}
