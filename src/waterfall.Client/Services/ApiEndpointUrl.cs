// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Client.Services;

/// <summary>
/// Валідація та нормалізація базової адреси Waterfall API.
/// </summary>
public static class ApiEndpointUrl
{
    /// <summary>
    /// Перевіряє й нормалізує базову адресу API так, щоб вона завжди закінчувалася на «/»
    /// (інакше відносні шляхи <c>api/v1/...</c> відкидають останній сегмент префікса).
    /// </summary>
    public static bool TryNormalize(
        string? rawUrl,
        bool restrictRemoteCleartextHttp,
        out Uri? normalized,
        out string? error)
    {
        normalized = null;
        string trimmed = rawUrl?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            error = "Введіть адресу сервера (наприклад, https://example.trycloudflare.com або http://localhost:3000).";
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? parsed))
        {
            error = "Вкажіть повну адресу з http:// або https://.";
            return false;
        }

        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "Підтримуються лише адреси http:// та https://.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(parsed.Host) || parsed.HostNameType == UriHostNameType.Unknown)
        {
            error = "Некоректне ім'я хоста в адресі сервера.";
            return false;
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo) || !string.IsNullOrEmpty(parsed.Query) || !string.IsNullOrEmpty(parsed.Fragment))
        {
            error = "Базова адреса сервера не має містити облікові дані, параметри запиту або фрагмент (#).";
            return false;
        }

        if (restrictRemoteCleartextHttp &&
            string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !IsAndroidCleartextAllowedHost(parsed.Host))
        {
            error = "На Android незахищений http:// дозволено лише для localhost та 10.0.2.2. Для віддаленого сервера використайте https:// (наприклад, Cloudflare Tunnel).";
            return false;
        }

        normalized = EnsureTrailingSlash(parsed);
        error = null;
        return true;
    }

    /// <summary>
    /// Гарантує кінцевий «/» для коректного склеювання відносних шляхів API.
    /// </summary>
    public static Uri EnsureTrailingSlash(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        string absolute = uri.AbsoluteUri;
        return absolute.EndsWith('/') ? uri : new Uri(absolute + "/", UriKind.Absolute);
    }

    /// <summary>
    /// Хости, для яких у Platforms/Android/Resources/xml/network_security_config.xml дозволено cleartext HTTP.
    /// </summary>
    public static bool IsAndroidCleartextAllowedHost(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(host, "10.0.2.2", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Порівнює два базові URI за схемою, хостом, портом і шляхом без урахування регістру схеми/хоста.
    /// </summary>
    public static bool AreEquivalent(Uri left, Uri right) =>
        Uri.Compare(left, right, UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;
}
