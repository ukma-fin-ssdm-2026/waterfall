// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Waterfall.Api.Options;
using Waterfall.Services.Interfaces;

namespace Waterfall.Api.Services;

/// <summary>
/// AES-256-GCM для персональних даних (SEC-001): автентифіковане шифрування з унікальним
/// 12-байтовим nonce на кожен запис. Формат: <c>ENC1:&lt;nonce&gt;:&lt;tag||ciphertext&gt;</c> (base64).
/// Реалізація живе в api, а не в waterfall.Services, бо містить серверний секрет (THR-08).
/// </summary>
public sealed class AesDataProtector : IDataProtector
{
    private const string Prefix = "ENC1:";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] _key;

    public AesDataProtector(IOptions<SecurityOptions> options)
    {
        byte[] key = Convert.FromBase64String(options.Value.EncryptionKey);
        if (key.Length != SecurityOptions.KeySizeBytes)
        {
            throw new InvalidOperationException(
                "Недійсний Security:EncryptionKey: потрібно рівно 32 байти (base64). Передайте через Security__EncryptionKey або User Secrets.");
        }

        _key = key;
    }

    public string Protect(string plaintext)
    {
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] plain = Encoding.UTF8.GetBytes(plaintext);
        byte[] ciphertext = new byte[plain.Length];
        byte[] tag = new byte[TagSize];

        using AesGcm aes = new(_key, TagSize);
        aes.Encrypt(nonce, plain, ciphertext, tag);

        byte[] payload = new byte[tag.Length + ciphertext.Length];
        tag.CopyTo(payload, 0);
        ciphertext.CopyTo(payload, tag.Length);
        return string.Concat(Prefix, Convert.ToBase64String(nonce), ":", Convert.ToBase64String(payload));
    }

    public string? Unprotect(string? ciphertext)
    {
        if (ciphertext is null)
        {
            return null;
        }

        if (!IsProtected(ciphertext))
        {
            // Застарілий відкритий текст: повертаємо як є, доки не виконано backfill.
            return ciphertext;
        }

        string[] parts = ciphertext[Prefix.Length..].Split(':');
        if (parts.Length != 2)
        {
            throw new CryptographicException("Пошкоджений формат зашифрованих даних.");
        }

        byte[] nonce = Convert.FromBase64String(parts[0]);
        byte[] payload = Convert.FromBase64String(parts[1]);
        if (nonce.Length != NonceSize || payload.Length < TagSize)
        {
            throw new CryptographicException("Пошкоджені зашифровані дані.");
        }

        byte[] tag = payload[..TagSize];
        byte[] encrypted = payload[TagSize..];
        byte[] plain = new byte[encrypted.Length];

        using AesGcm aes = new(_key, TagSize);
        aes.Decrypt(nonce, encrypted, tag, plain);
        return Encoding.UTF8.GetString(plain);
    }

    public bool IsProtected(string? value) => value?.StartsWith(Prefix, StringComparison.Ordinal) == true;
}
