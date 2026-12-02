using Ricochet.Mp3Tag.Models;
using Ricochet.Mp3Tag.Services;

namespace Ricochet.Mp3Tag.ViewModels;

/// <summary>The answer to a password prompt.</summary>
public sealed record PasswordAnswer(string Password, bool Remember);

/// <summary>
/// Everything the view models need to ask a person, implemented by the
/// window with glass-styled dialogs.
/// </summary>
/// <remarks>An interface so view models never touch XAML and the questions
/// they ask can be answered by a test.</remarks>
public interface IDialogs
{
    Task<bool> ConfirmHostKeyAsync(string host, int port, string keyType, string fingerprint, HostKeyVerdict verdict);

    Task<PasswordAnswer?> AskPasswordAsync(ServerRecord server, string? reason);

    Task<bool> ConfirmAsync(string title, string message, string primary, bool danger);

    Task<string?> AskTextAsync(string title, string label, string initial);

    Task<bool> ConfirmPasteAsync(string text);

    /// <summary>Asks how to protect a backup. Returns null if cancelled, an
    /// empty string for a backup without passwords, or the backup password.</summary>
    Task<string?> AskBackupPasswordAsync(int servers, int withPasswords);

    /// <summary>Asks for the password of an encrypted backup being restored.</summary>
    Task<string?> AskRestorePasswordAsync(string? problem);
}
