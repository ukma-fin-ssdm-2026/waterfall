// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: лічильник викликів ClearAsync (Lab 06); перевірено: тест відновлення сесії без токена.

using Waterfall.Client.Interfaces;

namespace Waterfall.Client.Tests;

/// <summary>
/// Сховище токена в пам'яті (замість SecureStorage застосунку).
/// </summary>
public sealed class InMemoryTokenStore : IAuthTokenStore
{
    public string? Token { get; set; }

    public string? RefreshToken { get; set; }

    public int ClearCalls { get; private set; }

    public Task<string?> GetTokenAsync(CancellationToken ct = default) => Task.FromResult(Token);

    public Task SetTokenAsync(string token, CancellationToken ct = default)
    {
        Token = token;
        return Task.CompletedTask;
    }

    public Task<string?> GetRefreshTokenAsync(CancellationToken ct = default) => Task.FromResult(RefreshToken);

    public Task SetRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        RefreshToken = refreshToken;
        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken ct = default)
    {
        ClearCalls++;
        Token = null;
        RefreshToken = null;
        return Task.CompletedTask;
    }
}
