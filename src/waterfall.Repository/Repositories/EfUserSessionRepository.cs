// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Microsoft.EntityFrameworkCore;
using Waterfall.Repository.Data;
using Waterfall.Repository.Entities;
using Waterfall.Repository.Interfaces;

namespace Waterfall.Repository.Repositories;

/// <summary>EF Core-сховище сесій; у БД зберігаємо тільки хеші refresh-токенів.</summary>
public sealed class EfUserSessionRepository : IUserSessionRepository
{
    private readonly WaterfallDbContext _context;

    public EfUserSessionRepository(WaterfallDbContext context)
    {
        _context = context;
    }

    public async Task<UserSessionDB> CreateAsync(UserSessionDB session, CancellationToken ct = default)
    {
        _context.UserSessions.Add(session);
        await _context.SaveChangesAsync(ct);
        return session;
    }

    public Task<UserSessionDB?> GetByTokenHashAsync(string tokenHash, CancellationToken ct = default) =>
        _context.UserSessions.FirstOrDefaultAsync(s => s.RefreshTokenHash == tokenHash, ct);

    public async Task<UserSessionDB> RotateAsync(
        UserSessionDB oldSession, UserSessionDB newSession, DateTimeOffset now, CancellationToken ct = default)
    {
        oldSession.RevokedAt = now;
        oldSession.ReplacedBySessionId = newSession.Id;
        _context.UserSessions.Add(newSession);
        await _context.SaveChangesAsync(ct);
        return newSession;
    }

    public async Task RevokeAsync(UserSessionDB session, DateTimeOffset now, CancellationToken ct = default)
    {
        session.RevokedAt = now;
        await _context.SaveChangesAsync(ct);
    }

    public async Task RevokeAllForUserAsync(Guid userId, DateTimeOffset now, CancellationToken ct = default)
    {
        List<UserSessionDB> sessions = await _context.UserSessions
            .Where(s => s.UserId == userId && s.RevokedAt == null)
            .ToListAsync(ct);
        foreach (UserSessionDB session in sessions)
        {
            session.RevokedAt = now;
        }

        await _context.SaveChangesAsync(ct);
    }
}
