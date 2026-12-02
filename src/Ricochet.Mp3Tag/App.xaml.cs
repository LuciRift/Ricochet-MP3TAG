using Microsoft.UI.Xaml;

namespace Ricochet.Mp3Tag;

public partial class App : Application
{
    /// <summary>The one window.</summary>
    public static MainWindow? Window { get; private set; }

    public App()
    {
        InitializeComponent();

        /*
         * An unhandled exception on the UI thread would otherwise take the
         * window down, and every open session with it. It is logged and the
         * window is left standing: the worst case is one action that did
         * not happen.
         */
        UnhandledException += (_, args) =>
        {
            Services.AppLog.Write("Unhandled: " + args.Exception.Message);
            System.Diagnostics.Debug.WriteLine("[ssh] unhandled: " + args.Exception);
            args.Handled = true;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // The default blue, painted before the first frame.
        Design.ThemeBrushes.Apply(Design.AccentPalette.Derive(null));

        /*
         * WebView2 keeps its profile beside the exe by default, which is the
         * install folder Velopack replaces on every update. LocalAppData
         * survives updates and is always writable.
         */
        Environment.SetEnvironmentVariable(
            "WEBVIEW2_USER_DATA_FOLDER",
            Path.Combine(Services.AppPaths.Folder, "WebView2"));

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

        Window = new MainWindow();
        Window.Activate();
    }
}
