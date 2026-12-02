namespace Ricochet.Mp3Tag.ViewModels;

/// <summary>
/// The simple questions view models ask a person, implemented by the window
/// with glass-styled sheets.
/// </summary>
/// <remarks>An interface so view models never touch XAML and the questions
/// they ask can be answered by a test.</remarks>
public interface IDialogs
{
    Task<bool> ConfirmAsync(string title, string message, string primary, bool danger);

    /// <summary>Yes, No or Cancel: 1, 0 or -1.</summary>
    Task<int> AskYesNoCancelAsync(string title, string message, string yes, string no);

    Task<string?> AskTextAsync(string eyebrow, string title, string label, string initial);

    Task MessageAsync(string eyebrow, string title, string message);
}
