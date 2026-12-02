using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Ricochet.Mp3Tag.ViewModels;
using Ricochet.Mp3Tag.Views.Controls;

namespace Ricochet.Mp3Tag.Views;

/// <summary>
/// The app's sheets: questions and the bigger tools (converters, actions,
/// export), drawn as glass sheets with the app's own buttons.
/// </summary>
/// <remarks>
/// <para>
/// A ContentDialog is the host, for its modality and focus trapping, but its
/// stock buttons are not used: the content carries PillButtons like every
/// other surface, and the dialog's own chrome is re-keyed to the sheet look.
/// </para>
/// <para>
/// WinUI allows one ContentDialog at a time, so every sheet goes through one
/// gate and onto the UI thread. A sheet never opens another sheet: bigger
/// tools do their sub-editing in place, in panes inside the one sheet.
/// </para>
/// </remarks>
public sealed class Dialogs : IDialogs
{
    private readonly Func<XamlRoot?> _root;
    private readonly DispatcherQueue _dispatcher;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ContentDialog? _open;

    public Dialogs(Func<XamlRoot?> root, DispatcherQueue dispatcher)
    {
        _root = root;
        _dispatcher = dispatcher;
    }

    public static Brush Find(string key) => (Brush)Application.Current.Resources[key];

    public static Style FindStyle(string key) => (Style)Application.Current.Resources[key];

    /// <summary>Whether a sheet is showing, so keyboard shortcuts on the
    /// window stay quiet underneath it.</summary>
    public bool IsOpen => _open is not null;

    /// <summary>Runs a sheet on the UI thread, one at a time, from any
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
    public Task<int> ShowAsync(SheetSpec spec) => OnUi(() => ShowCore(spec));

    /// <summary>Sheets never open from inside another sheet: one ContentDialog
    /// at a time is all WinUI allows, so a sheet does its sub-editing in place.</summary>
    private async Task<int> ShowCore(SheetSpec spec)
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
        dialog.Resources["ContentDialogMaxWidth"] = Math.Max(640d, spec.Width + 60);
        dialog.Resources["ContentDialogMaxHeight"] = 2000d;
        dialog.Resources["OverlayCornerRadius"] = new CornerRadius(24);
        dialog.Resources["ContentDialogCommandSpaceMargin"] = new Thickness(0);
        dialog.Resources["SmokeFillColorDefaultBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0xB3, 0x04, 0x05, 0x0A));

        var result = -1;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        PillButton? first = null;
        var primary = -1;
        var close = new Action<int>(index =>
        {
            result = index;
            dialog.Hide();
        });
        for (var i = 0; i < spec.Buttons.Length; i++)
        {
            var index = i;
            var button = new PillButton { Content = spec.Buttons[i].Label, Style = FindStyle(spec.Buttons[i].Style) };
            button.Click += async (_, _) =>
            {
                if (spec.Validate is not null && !await spec.Validate(index)) return;
                close(index);
            };
            row.Children.Add(button);
            if (first is null && spec.Buttons[i].Style is "PrimaryButton" or "DangerButton")
            {
                first = button;
                primary = index;
            }
        }

        var footer = new Grid { ColumnSpacing = 10 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (spec.FooterLeft is not null) footer.Children.Add(spec.FooterLeft);
        Grid.SetColumn(row, 1);
        footer.Children.Add(row);

        var heading = new StackPanel { Spacing = 4 };
        heading.Children.Add(new TextBlock { Style = FindStyle("EyebrowText"), Text = spec.Eyebrow });
        heading.Children.Add(new TextBlock { Style = FindStyle("SectionTitleText"), Text = spec.Title, TextWrapping = TextWrapping.Wrap });

        var content = new Grid { RowSpacing = 18, Width = spec.Width };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.Children.Add(heading);
        Grid.SetRow(spec.Body, 1);
        content.Children.Add(spec.Body);
        Grid.SetRow(footer, 2);
        content.Children.Add(footer);
        dialog.Content = content;

        // Escape closes the sheet, and Enter in an editable combo box (the
        // format-string fields) presses the main button. The combo box would
        // otherwise keep both keys for itself.
        content.PreviewKeyDown += async (_, e) =>
        {
            var focused = FocusManager.GetFocusedElement(root) as DependencyObject;
            var combo = ComboFor(focused);
            if (combo is { IsDropDownOpen: true }) return;
            if (e.Key == Windows.System.VirtualKey.Escape)
            {
                e.Handled = true;
                close(-1);
                return;
            }
            if (e.Key != Windows.System.VirtualKey.Enter || combo is not { IsEditable: true } || primary < 0) return;
            e.Handled = true;
            if (spec.Validate is not null && !await spec.Validate(primary)) return;
            close(primary);
        };
        spec.Hook?.Invoke(close);
        if (spec.Focus is not null) dialog.Opened += (_, _) => spec.Focus.Focus(FocusState.Programmatic);
        else if (first is not null) dialog.Opened += (_, _) => first.Focus(FocusState.Programmatic);

        _open = dialog;
        try
        {
            await dialog.ShowAsync();
        }
        finally
        {
            if (ReferenceEquals(_open, dialog)) _open = null;
        }
        return result;
    }

    /// <summary>The combo box the focus is in: an editable one hands the
    /// focus to the text box inside it.</summary>
    private static ComboBox? ComboFor(DependencyObject? element)
    {
        for (var e = element; e is not null; e = VisualTreeHelper.GetParent(e))
        {
            if (e is ComboBox combo) return combo;
        }
        return null;
    }

    public static TextBlock Body(string text) =>
        new() { Style = FindStyle("BodyText"), Text = text, TextWrapping = TextWrapping.Wrap };

    public static TextBlock Label(string text) =>
        new() { Style = FindStyle("FieldLabel"), Text = text.ToUpperInvariant() };

    public static TextBlock Hint(string text) =>
        new() { Style = FindStyle("HintText"), Text = text, TextWrapping = TextWrapping.Wrap };

    /// <summary>A field label above a control.</summary>
    public static StackPanel Field(string label, FrameworkElement control, string? hint = null)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(Label(label));
        panel.Children.Add(control);
        if (hint is not null) panel.Children.Add(Hint(hint));
        return panel;
    }

    public static TextBox TextField(string text, string placeholder = "", bool mono = false) =>
        new() { Style = FindStyle(mono ? "MonoFieldBox" : "FieldBox"), Text = text, PlaceholderText = placeholder };

    /// <summary>An editable combo box with a history, the way the converter
    /// dialogs remember format strings.</summary>
    public static ComboBox HistoryBox(IEnumerable<string> history, string text)
    {
        var box = new ComboBox
        {
            IsEditable = true,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            FontFamily = (FontFamily)Application.Current.Resources["MonoFont"],
        };
        foreach (var h in history) box.Items.Add(h);
        box.Text = text;
        return box;
    }

    public async Task<bool> ConfirmAsync(string title, string message, string primary, bool danger) =>
        await ShowAsync(new SheetSpec(
            danger ? "ARE YOU SURE" : "CONFIRM",
            title,
            Body(message),
            ("Cancel", "SecondaryButton"),
            (primary, danger ? "DangerButton" : "PrimaryButton"))) == 1;

    public async Task<int> AskYesNoCancelAsync(string title, string message, string yes, string no)
    {
        var pick = await ShowAsync(new SheetSpec("CONFIRM", title, Body(message), ("Cancel", "SecondaryButton"), (no, "SecondaryButton"), (yes, "PrimaryButton")));
        return pick switch { 2 => 1, 1 => 0, _ => -1 };
    }

    public async Task<string?> AskTextAsync(string eyebrow, string title, string label, string initial)
    {
        var box = TextField(initial, label);
        box.Loaded += (_, _) => box.SelectAll();
        var body = Field(label, box);
        var pick = await ShowAsync(new SheetSpec(eyebrow, title, body, ("Cancel", "SecondaryButton"), ("OK", "PrimaryButton"))
        {
            Focus = box,
            Hook = finish => box.KeyDown += (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter) finish(1);
            },
        });
        return pick == 1 ? box.Text : null;
    }

    public async Task MessageAsync(string eyebrow, string title, string message) =>
        await ShowAsync(new SheetSpec(eyebrow, title, Body(message), ("OK", "PrimaryButton")));

    /// <summary>A sheet with an error notice and the messages, for a batch
    /// where some files failed.</summary>
    public async Task ErrorsAsync(string title, IReadOnlyList<string> errors)
    {
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(new Notice { Kind = NoticeKind.Bad, Text = errors.Count == 1 ? "One file could not be changed." : $"{errors.Count} files could not be changed." });
        var list = new TextBlock
        {
            Style = FindStyle("MonoText"),
            Foreground = Find("FgBrush"),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Text = string.Join('\n', errors.Take(200)),
        };
        body.Children.Add(new ScrollViewer { MaxHeight = 320, Content = list });
        await ShowAsync(new SheetSpec("ERRORS", title, body, ("OK", "PrimaryButton")));
    }
}

/// <summary>What a sheet shows.</summary>
public sealed class SheetSpec(string eyebrow, string title, FrameworkElement body, params (string Label, string Style)[] buttons)
{
    public string Eyebrow { get; } = eyebrow;

    public string Title { get; } = title;

    public FrameworkElement Body { get; } = body;

    public (string Label, string Style)[] Buttons { get; } = buttons;

    public double Width { get; init; } = 520;

    /// <summary>Handed a way to close the sheet with a result, for Enter in
    /// a field.</summary>
    public Action<Action<int>>? Hook { get; init; }

    /// <summary>Runs before a button closes the sheet; false keeps it open.</summary>
    public Func<int, Task<bool>>? Validate { get; init; }

    /// <summary>Shown left of the buttons (a "Preview" toggle, a count).</summary>
    public UIElement? FooterLeft { get; init; }

    public Control? Focus { get; init; }
}
