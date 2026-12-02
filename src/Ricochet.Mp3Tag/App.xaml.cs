using Microsoft.UI.Xaml;

namespace Ricochet.Mp3Tag;

public partial class App : Application
{
    /// <summary>The one window.</summary>
    public static MainWindow? Window { get; private set; }

    public App()
    {
        InitializeComponent();
        Core.Tags.ExtraFormats.Register();

        /*
         * An unhandled exception on the UI thread would otherwise take the
         * window down, with any unsaved edits. It is logged and the window is
         * left standing: the worst case is one command that did not happen.
         */
        UnhandledException += (_, args) =>
        {
            Services.AppLog.Write("Unhandled: " + args.Exception.Message);
            System.Diagnostics.Debug.WriteLine("[mp3tag] unhandled: " + args.Exception);
            args.Handled = true;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // The default blue, painted before the first frame.
        Design.ThemeBrushes.Apply(Design.AccentPalette.Derive(null));

        // Fewer animations when Windows asks for them.
        try
        {
            if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
            {
                Resources["MotionLift"] = 0d;
                Resources["MotionPressScale"] = 1d;
            }
        }
        catch (Exception)
        {
            // A setting that cannot be read leaves the default motion on.
        }

        try { Window = new MainWindow(CommandLine.Items(Environment.GetCommandLineArgs().Skip(1))); } catch (Exception e) { File.WriteAllText(Environment.GetEnvironmentVariable("RICOCHET_MP3TAG_DATA") + "/crash.txt", e.ToString()); throw; }
        Window.Activate();
    }
}

/// <summary>
/// The command line: folders and files to open, as plain paths or with
/// Mp3tag's <c>/fp:"folder"</c> (open) and <c>/add</c> (add) switches.
/// </summary>
public static class CommandLine
{
    public static List<string> Items(IEnumerable<string> args)
    {
        var items = new List<string>();
        foreach (var raw in args)
        {
            var arg = raw.Trim();
            if (arg.Equals("/add", StringComparison.OrdinalIgnoreCase)) continue;
            if (arg.StartsWith("/fp:", StringComparison.OrdinalIgnoreCase)) arg = arg[4..];
            else if (arg.StartsWith("/fn:", StringComparison.OrdinalIgnoreCase)) arg = arg[4..];
            else if (arg.StartsWith('/') || arg.StartsWith("--", StringComparison.Ordinal)) continue;
            arg = arg.Trim('"');
            if (Directory.Exists(arg) || File.Exists(arg)) items.Add(Path.GetFullPath(arg));
        }
        return items;
    }
}
