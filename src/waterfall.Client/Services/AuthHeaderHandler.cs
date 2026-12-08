// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Net.Http.Headers;
using Waterfall.Client.Interfaces;

namespace Waterfall.Client.Services;

/// <summary>
/// Додає Authorization: Bearer до кожного запиту, якщо користувач увійшов.
/// </summary>
public sealed class AuthHeaderHandler : DelegatingHandler
{
    /// <summary>
    /// Опція запиту, що вимикає додавання Bearer-токена (наприклад, для перевірки доступності
    /// GET api/v1/vacancies?page=1&amp;pageSize=1 на сторонній кандидатній адресі сервера, щоб не розкривати токен поточного сервера).
    /// </summary>
    public static readonly HttpRequestOptionsKey<bool> SkipAuthOptionKey = new("Waterfall.SkipAuth");

    private readonly IAuthTokenStore _tokens;

    public AuthHeaderHandler(IAuthTokenStore tokens)
    {
        _tokens = tokens;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!request.Options.TryGetValue(SkipAuthOptionKey, out bool skipAuth) || !skipAuth)
        {
            string? token = (await _tokens.GetTokenAsync(cancellationToken))?.Trim();
            if (!string.IsNullOrEmpty(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
