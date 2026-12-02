using Ricochet.Mp3Tag.Services;
using Ricochet.Mp3Tag.ViewModels;
using Ricochet.Mp3Tag.Views;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace Ricochet.Mp3Tag;

/// <summary>
/// The window: a drawn title bar, the sidebar, and the four pages.
/// </summary>
/// <remarks>
/// The pages are built once and shown or hidden rather than navigated
/// between. A Frame would tear a page down on every switch, which here would
/// mean closing every terminal.
/// </remarks>
public sealed partial class MainWindow : Window
{
    private readonly DispatcherTimer _tick = new();

    public MainWindow()
    {
        InitializeComponent();

        AppLog.OnUi = RunOnUi;
        var dialogs = new Dialogs(() => Content?.XamlRoot, DispatcherQueue);
        Shell = new ShellViewModel(RunOnUi, dialogs);
        Dialogs = dialogs;
        Shell.ConnectRequested += _ => SessionsTab.IsChecked = true;

        Title = "Ricochet MP3TAG";
        AppWindow.SetIcon("Assets\\app.ico");

        /*
         * The system title bar is replaced by the strip at the top of the
         * grid. The caption buttons are still the system's; only their
         * colours are set, so snap layouts keep working.
         */
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonForegroundColor = Color.FromArgb(255, 0xA6, 0xAC, 0xC0);
        AppWindow.TitleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 0x6E, 0x74, 0x8C);
        AppWindow.TitleBar.ButtonHoverBackgroundColor = Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF);
        AppWindow.TitleBar.ButtonHoverForegroundColor = Color.FromArgb(255, 0xF5, 0xF7, 0xFC);
        AppWindow.TitleBar.ButtonPressedBackgroundColor = Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF);
        AppWindow.TitleBar.ButtonPressedForegroundColor = Color.FromArgb(255, 0xF5, 0xF7, 0xFC);

        AppWindow.Resize(new Windows.Graphics.SizeInt32(1320, 860));
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 1180;
            presenter.PreferredMinimumHeight = 640;
        }

        Closed += OnClosed;

        Root.SizeChanged += (_, args) =>
        {
            Canvas.SetLeft(AuroraCompanion, args.NewSize.Width - 820);
            DrawGrid(args.NewSize.Width, args.NewSize.Height);
        };

        // Once a minute, so "last connected 3 min ago" stays true.
        _tick.Interval = TimeSpan.FromMinutes(1);
        _tick.Tick += (_, _) => Shell.Servers.Tick();
        _tick.Start();

        AppLog.Write($"Ricochet MP3TAG {Shell.Settings.Version} started. Data in {AppPaths.Folder}");
    }

    public ShellViewModel Shell { get; }

    public Dialogs Dialogs { get; }

    public string VersionLine => $"v{Shell.Settings.Version} · Open source";

    private void RunOnUi(Action work)
    {
        if (DispatcherQueue.HasThreadAccess) work();
        else DispatcherQueue.TryEnqueue(() => work());
    }

    /// <summary>The 72 pixel hairline grid, fading out towards the bottom,
    /// redrawn only when the window changes size.</summary>
    private void DrawGrid(double width, double height)
    {
        const double step = 72;
        GridLines.Children.Clear();

        var fade = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
        fade.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF), Offset = 0 });
        fade.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x05, 0xFF, 0xFF, 0xFF), Offset = 0.45 });
        fade.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), Offset = 0.8 });

        for (var x = step; x < width; x += step)
        {
            var line = new Rectangle { Width = 1, Height = height, Fill = fade };
            Canvas.SetLeft(line, Math.Round(x));
            GridLines.Children.Add(line);
        }

        for (var y = step; y < height * 0.8; y += step)
        {
            var strength = 1 - y / (height * 0.8);
            var alpha = (byte)Math.Round(0x0C * strength);
            var line = new Rectangle
            {
                Width = width,
                Height = 1,
                Fill = new SolidColorBrush(Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF)),
            };
            Canvas.SetTop(line, Math.Round(y));
            GridLines.Children.Add(line);
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _tick.Stop();
        Shell.Dispose();
    }

    private void OnTabChecked(object sender, RoutedEventArgs args)
    {
        if (sender is not RadioButton tab || tab.Tag is not string which) return;
        if (ServersView is null || SessionsView is null || HostsView is null || SettingsView is null) return;

        ServersView.Visibility = which == "servers" ? Visibility.Visible : Visibility.Collapsed;
        SessionsView.Visibility = which == "sessions" ? Visibility.Visible : Visibility.Collapsed;
        HostsView.Visibility = which == "hosts" ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = which == "settings" ? Visibility.Visible : Visibility.Collapsed;

        if (which == "hosts") Shell.KnownHosts.Load();
        if (which == "sessions") SessionsView.FocusTerminal();
    }

    /// <summary>For the Sessions page's empty state.</summary>
    public void ShowServers() => ServersTab.IsChecked = true;
}
