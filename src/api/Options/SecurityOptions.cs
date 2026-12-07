// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Api.Options;

/// <summary>
/// Ключ симетричного шифрування персональних даних (SEC-001).
/// Значення надходить із Security__EncryptionKey (env/user-secrets), у репозиторії його немає.
/// </summary>
public sealed record SecurityOptions
{
    public const string SectionName = "Security";
    public const int KeySizeBytes = 32;

    /// <summary>Base64-ключ AES-256 (рівно 32 байти).</summary>
    public string EncryptionKey { get; init; } = string.Empty;
}
