using System.Text.Json;

namespace Ricochet.Mp3Tag.Services;

/// <summary>Shared JSON options, so every file this app writes reads back
/// the same way.</summary>
public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = false,
    };
}
