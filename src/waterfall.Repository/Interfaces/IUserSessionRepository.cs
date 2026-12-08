// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Repository.Entities;

namespace Waterfall.Repository.Interfaces;

/// <summary>Сховище сесій refresh-токенів (THR-02). Працює лише з хешами токенів.</summary>
public interface IUserSessionRepository
{
    Task<UserSessionDB> CreateAsync(UserSessionDB session, CancellationToken ct = default);

    Task<UserSessionDB?> GetByTokenHashAsync(string tokenHash, CancellationToken ct = default);

    /// <summary>Позначає стару сесію відкликаною і створює нову в одній транзакції.</summary>
    Task<UserSessionDB> RotateAsync(UserSessionDB oldSession, UserSessionDB newSession, DateTimeOffset now, CancellationToken ct = default);

    Task RevokeAsync(UserSessionDB session, DateTimeOffset now, CancellationToken ct = default);

    Task RevokeAllForUserAsync(Guid userId, DateTimeOffset now, CancellationToken ct = default);
}
