using System.Security.Cryptography;
using System.Text;

namespace Ricochet.Mp3Tag.Services;

/// <summary>
/// Seals saved passwords and key passphrases to the current Windows user.
/// </summary>
/// <remarks>
/// <para>
/// DPAPI with <see cref="DataProtectionScope.CurrentUser"/>: the blob in the
/// database can only be opened by the same Windows account on the same
/// machine, so copying the database file somewhere else gets nobody a
/// password. There is no master password to forget, and nothing is ever
/// written in clear.
/// </para>
/// <para>
/// The entropy ties blobs to this app, so another program running as the
/// same user cannot simply hand our blobs to DPAPI and read them back
/// without knowing it.
/// </para>
/// </remarks>
public static class SecretProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Ricochet.Mp3Tag/v1/secret");

    public static byte[]? Protect(string? secret)
    {
        if (string.IsNullOrEmpty(secret)) return null;
        var clear = Encoding.UTF8.GetBytes(secret);
        try
        {
            return ProtectedData.Protect(clear, Entropy, DataProtectionScope.CurrentUser);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    public static string? Unprotect(byte[]? blob)
    {
        if (blob is not { Length: > 0 }) return null;
        try
        {
            var clear = ProtectedData.Unprotect(blob, Entropy, DataProtectionScope.CurrentUser);
            try
            {
                return Encoding.UTF8.GetString(clear);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(clear);
            }
        }
        catch (CryptographicException)
        {
            // Sealed by another user or machine: treat it as not saved.
            return null;
        }
    }
}
