using Ricochet.Mp3Tag.Models;
using Ricochet.Mp3Tag.Services;
using Ricochet.Mp3Tag.ViewModels;
using Ricochet.Mp3Tag.Views.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Ricochet.Mp3Tag.Views;

/// <summary>
/// The app's questions, drawn as glass sheets with the app's own buttons.
/// </summary>
/// <remarks>
/// <para>
/// A ContentDialog is the host, for its modality and focus trapping, but its
/// stock buttons are not used: the content carries PillButtons like every
/// other surface, and the dialog's own chrome is re-keyed to the sheet look.
/// </para>
/// <para>
/// WinUI allows one ContentDialog at a time, and the host key question can
/// arrive from a background thread while another is up, so every dialog
/// goes through one gate and onto the UI thread.
/// </para>
/// </remarks>
public sealed class Dialogs : IDialogs
{
    private readonly Func<XamlRoot?> _root;
    private readonly DispatcherQueue _dispatcher;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public Dialogs(Func<XamlRoot?> root, DispatcherQueue dispatcher)
    {
        _root = root;
        _dispatcher = dispatcher;
    }

    private static Brush Find(string key) => (Brush)Application.Current.Resources[key];

    private static Style FindStyle(string key) => (Style)Application.Current.Resources[key];

    /// <summary>Runs a dialog on the UI thread, one at a time, from any
    /// thread.</summary>
    private Task<T> OnUi<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Run()
        {
            _ = RunGated();
            async Task RunGated()
            {
                await _gate.WaitAsync();
                try
                {
                    done.TrySetResult(await work());
                }
                catch (Exception error)
                {
                    done.TrySetException(error);
                }
                finally
                {
                    _gate.Release();
                }
            }
        }

        if (_dispatcher.HasThreadAccess) Run();
        else if (!_dispatcher.TryEnqueue(Run)) done.TrySetCanceled();
        return done.Task;
    }

    /// <summary>
    /// A sheet: eyebrow, title, body, then the buttons on the right.
    /// Returns the index of the button pressed, or -1 for Escape.
    /// </summary>
    private Task<int> ShowAsync(string eyebrow, string title, UIElement body, params (string Label, string Style)[] buttons) =>
        ShowAsync(eyebrow, title, body, null, buttons);

    /// <summary>As above, with a hook that is handed a way to close the sheet
    /// with a result, for Enter in a field.</summary>
    private async Task<int> ShowAsync(string eyebrow, string title, UIElement body, Action<Action<int>>? hook, params (string Label, string Style)[] buttons)
    {
        var root = _root();
        if (root is null) return -1;

        var dialog = new ContentDialog { XamlRoot = root, RequestedTheme = ElementTheme.Dark };
        dialog.Resources["ContentDialogBackground"] = Find("StrongFillBrush");
        dialog.Resources["ContentDialogBorderBrush"] = Find("Outline12Brush");
        dialog.Resources["ContentDialogTopOverlay"] = Find("StrongFillBrush");
        dialog.Resources["ContentDialogSeparatorBorderBrush"] = Find("LineSoftBrush");
        dialog.Resources["ContentDialogPadding"] = new Thickness(28, 26, 28, 24);
        dialog.Resources["ContentDialogMinWidth"] = 460d;
        dialog.Resources["ContentDialogMaxWidth"] = 640d;
        dialog.Resources["OverlayCornerRadius"] = new CornerRadius(24);
        dialog.Resources["ContentDialogCommandSpaceMargin"] = new Thickness(0);
        dialog.Resources["SmokeFillColorDefaultBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0xB3, 0x04, 0x05, 0x0A));

        var result = -1;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        PillButton? first = null;
        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var button = new PillButton { Content = buttons[i].Label, Style = FindStyle(buttons[i].Style) };
            button.Click += (_, _) =>
            {
                result = index;
                dialog.Hide();
            };
            row.Children.Add(button);
            if (buttons[i].Style is "PrimaryButton" or "DangerButton") first ??= button;
        }

        var heading = new StackPanel { Spacing = 4 };
        heading.Children.Add(new TextBlock { Style = FindStyle("EyebrowText"), Text = eyebrow });
        heading.Children.Add(new TextBlock { Style = FindStyle("SectionTitleText"), Text = title, TextWrapping = TextWrapping.Wrap });

        var content = new StackPanel { Spacing = 18, MinWidth = 400, MaxWidth = 560 };
        content.Children.Add(heading);
        content.Children.Add(body);
        content.Children.Add(row);
        dialog.Content = content;

        hook?.Invoke(index =>
        {
            result = index;
            dialog.Hide();
        });
        // A sheet with a field focuses the field itself; otherwise the main
        // button takes focus, so Enter answers it.
        if (first is not null && hook is null) dialog.Opened += (_, _) => first.Focus(FocusState.Programmatic);
        else if (hook is not null) dialog.Opened += (_, _) => FirstField(body)?.Focus(FocusState.Programmatic);
        await dialog.ShowAsync();
        return result;
    }

    /// <summary>The first text or password field in a sheet, for focus.</summary>
    private static Control? FirstField(UIElement element) => element switch
    {
        PasswordBox or TextBox => (Control)element,
        Panel panel => panel.Children.Select(FirstField).FirstOrDefault(c => c is not null && c.Visibility == Visibility.Visible),
        Border { Child: { } child } => FirstField(child),
        ContentControl { Content: UIElement content } => FirstField(content),
        _ => null,
    };

    private static string Count(int n, string one, string many) => n == 1 ? "1 " + one : n + " " + many;

    private static TextBlock Body(string text) =>
        new() { Style = FindStyle("BodyText"), Text = text, TextWrapping = TextWrapping.Wrap };

    public Task<bool> ConfirmAsync(string title, string message, string primary, bool danger) =>
        OnUi(async () =>
        {
            var pick = await ShowAsync(
                danger ? "ARE YOU SURE" : "CONFIRM",
                title,
                Body(message),
                ("Cancel", "SecondaryButton"),
                (primary, danger ? "DangerButton" : "PrimaryButton"));
            return pick == 1;
        });

    public Task<bool> ConfirmHostKeyAsync(string host, int port, string keyType, string fingerprint, HostKeyVerdict verdict) =>
        OnUi(async () =>
        {
            var endpoint = port == 22 ? host : $"{host}:{port}";
            var body = new StackPanel { Spacing = 14 };

            if (verdict == HostKeyVerdict.Changed)
            {
                body.Children.Add(new Notice
                {
                    Kind = NoticeKind.Bad,
                    Text = "This server's host key is different from the one trusted before. That happens when a server is reinstalled, but it is also exactly what someone intercepting the connection would look like. Only continue if you know why it changed.",
                });
            }
            else
            {
                body.Children.Add(Body($"This is the first connection to {endpoint} from this PC. Check the fingerprint against the server (for example, ssh-keygen -lf /etc/ssh/ssh_host_{ShortType(keyType)}_key.pub) before trusting it."));
            }

            var card = new GlassPanel { Style = FindStyle("InsetPanel") };
            var lines = new StackPanel { Spacing = 6 };
            lines.Children.Add(new TextBlock { Style = FindStyle("FieldLabel"), Text = keyType.ToUpperInvariant() + " KEY" });
            lines.Children.Add(new TextBlock
            {
                Style = FindStyle("MonoText"),
                Foreground = Find("FgBrush"),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Text = HostKeyPolicy.Display(fingerprint),
            });
            card.Content = lines;
            body.Children.Add(card);

            var pick = await ShowAsync(
                verdict == HostKeyVerdict.Changed ? "HOST KEY CHANGED" : "NEW HOST",
                verdict == HostKeyVerdict.Changed ? $"Warning: {endpoint} has a new key" : $"Trust {endpoint}?",
                body,
                ("Cancel", "SecondaryButton"),
                verdict == HostKeyVerdict.Changed ? ("Trust the new key", "DangerButton") : ("Trust and connect", "PrimaryButton"));
            return pick == 1;
        });

    private static string ShortType(string keyType) => keyType switch
    {
        var t when t.Contains("ed25519", StringComparison.OrdinalIgnoreCase) => "ed25519",
        var t when t.Contains("ecdsa", StringComparison.OrdinalIgnoreCase) => "ecdsa",
        _ => "rsa",
    };

    public Task<PasswordAnswer?> AskPasswordAsync(ServerRecord server, string? reason) =>
        OnUi(async () =>
        {
            var body = new StackPanel { Spacing = 12 };
            body.Children.Add(Body(reason ?? $"Enter the password for {server.Address}."));
            var box = new PasswordBox { PlaceholderText = "Password" };
            var remember = new CheckBox { Content = "Save the password on this PC", IsChecked = true };
            body.Children.Add(box);
            body.Children.Add(remember);

            box.Loaded += (_, _) => box.Focus(FocusState.Programmatic);
            var pick = await ShowAsync("PASSWORD", server.DisplayName, body, finish =>
            {
                // Enter in the box is the same as Connect.
                box.KeyDown += (_, e) =>
                {
                    if (e.Key == Windows.System.VirtualKey.Enter) finish(1);
                };
            }, ("Cancel", "SecondaryButton"), ("Connect", "PrimaryButton"));
            if (pick == 1 && box.Password.Length > 0)
            {
                return new PasswordAnswer(box.Password, remember.IsChecked == true);
            }
            return null;
        });

    public Task<string?> AskTextAsync(string title, string label, string initial) =>
        OnUi(async () =>
        {
            var box = new TextBox { Style = FindStyle("FieldBox"), Text = initial, PlaceholderText = label };
            box.Loaded += (_, _) =>
            {
                box.Focus(FocusState.Programmatic);
                box.SelectAll();
            };
            var body = new StackPanel { Spacing = 8 };
            body.Children.Add(new TextBlock { Style = FindStyle("FieldLabel"), Text = label.ToUpperInvariant() });
            body.Children.Add(box);
            var pick = await ShowAsync("SFTP", title, body, finish =>
            {
                box.KeyDown += (_, e) =>
                {
                    if (e.Key == Windows.System.VirtualKey.Enter) finish(1);
                };
            }, ("Cancel", "SecondaryButton"), ("OK", "PrimaryButton"));
            return pick == 1 && !string.IsNullOrWhiteSpace(box.Text) ? box.Text.Trim() : null;
        });

    public Task<bool> ConfirmPasteAsync(string text) =>
        OnUi(async () =>
        {
            var lines = text.TrimEnd('\r', '\n').Split('\n');
            var body = new StackPanel { Spacing = 12 };
            body.Children.Add(Body($"You are about to paste {lines.Length} lines. Each line that ends in a newline may run as a command as soon as it arrives."));
            var preview = new GlassPanel { Style = FindStyle("InsetPanel"), Padding = new Thickness(0) };
            preview.Content = new ScrollViewer
            {
                MaxHeight = 180,
                Padding = new Thickness(16, 12, 16, 12),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new TextBlock
                {
                    Style = FindStyle("MonoText"),
                    Foreground = Find("FgBrush"),
                    Text = string.Join('\n', lines.Take(40)) + (lines.Length > 40 ? "\n…" : string.Empty),
                },
            };
            body.Children.Add(preview);
            body.Children.Add(new TextBlock { Style = FindStyle("HintText"), Text = "This check can be turned off in Settings." });
            var pick = await ShowAsync("PASTE", "Paste several lines?", body, ("Cancel", "SecondaryButton"), ("Paste", "PrimaryButton"));
            return pick == 1;
        });

    public Task<string?> AskBackupPasswordAsync(int servers, int withPasswords) =>
        OnUi(async () =>
        {
            string? problem = null;
            while (true)
            {
                var body = new StackPanel { Spacing = 12 };
                body.Children.Add(Body(withPasswords == 0
                    ? $"The backup will hold {Count(servers, "server", "servers")} and the trusted host keys. None of them has a saved password."
                    : $"The backup will hold {Count(servers, "server", "servers")}, {Count(withPasswords, "saved password", "saved passwords")} and the trusted host keys. Choose a password for the file: it is needed to restore it, on this PC or any other."));

                var include = new CheckBox { Content = "Include saved passwords (encrypted with the backup password)", IsChecked = withPasswords > 0 };
                var first = new PasswordBox { PlaceholderText = "Backup password" };
                var second = new PasswordBox { PlaceholderText = "Type it again" };
                var fields = new StackPanel { Spacing = 8 };
                fields.Children.Add(first);
                fields.Children.Add(second);
                fields.Children.Add(new TextBlock
                {
                    Style = FindStyle("HintText"),
                    TextWrapping = TextWrapping.Wrap,
                    Text = "AES-256 with a key derived from this password. There is no way to recover a forgotten backup password.",
                });
                void Sync() => fields.Visibility = include.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                include.Checked += (_, _) => Sync();
                include.Unchecked += (_, _) => Sync();
                Sync();

                body.Children.Add(include);
                body.Children.Add(fields);
                if (problem is not null) body.Children.Insert(0, new Notice { Kind = NoticeKind.Bad, Text = problem });

                var pick = await ShowAsync("BACKUP", "Back up your servers", body, finish =>
                {
                    second.KeyDown += (_, e) =>
                    {
                        if (e.Key == Windows.System.VirtualKey.Enter) finish(1);
                    };
                }, ("Cancel", "SecondaryButton"), ("Save backup", "PrimaryButton"));
                if (pick != 1) return null;
                if (include.IsChecked != true) return string.Empty;
                if (first.Password.Length < 8)
                {
                    problem = "Use a backup password of at least 8 characters.";
                    continue;
                }
                if (first.Password != second.Password)
                {
                    problem = "The two passwords are not the same.";
                    continue;
                }
                return first.Password;
            }
        });

    public Task<string?> AskRestorePasswordAsync(string? problem) =>
        OnUi(async () =>
        {
            var body = new StackPanel { Spacing = 12 };
            if (problem is not null) body.Children.Add(new Notice { Kind = NoticeKind.Bad, Text = problem });
            body.Children.Add(Body("This backup is encrypted. Enter the password it was saved with."));
            var box = new PasswordBox { PlaceholderText = "Backup password" };
            box.Loaded += (_, _) => box.Focus(FocusState.Programmatic);
            body.Children.Add(box);
            var pick = await ShowAsync("RESTORE", "Unlock the backup", body, finish =>
            {
                box.KeyDown += (_, e) =>
                {
                    if (e.Key == Windows.System.VirtualKey.Enter) finish(1);
                };
            }, ("Cancel", "SecondaryButton"), ("Unlock", "PrimaryButton"));
            return pick == 1 && box.Password.Length > 0 ? box.Password : null;
        });
}
