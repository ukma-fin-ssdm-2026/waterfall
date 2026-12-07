// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Repository.Data;
using Waterfall.Repository.Entities;
using Waterfall.Repository.Repositories;

namespace Waterfall.Repository.Tests;

/// <summary>EF-сховище refresh-сесій (THR-02): ротація, відкликання, масове відкликання.</summary>
public sealed class EfUserSessionRepositoryTests : IClassFixture<SqliteTestFixture>
{
    private readonly SqliteTestFixture _fixture;

    public EfUserSessionRepositoryTests(SqliteTestFixture fixture)
    {
        _fixture = fixture;
    }

    private static async Task<Guid> SeedUserAsync(WaterfallDbContext db)
    {
        Guid userId = Guid.NewGuid();
        db.Users.Add(new UserDB
        {
            Id = userId,
            Email = $"session-{userId:N}@waterfall.test",
            PasswordHash = "hash",
            Role = "JobSeeker"
        });
        await db.SaveChangesAsync();
        return userId;
    }

    private static UserSessionDB Session(Guid userId, string hash, DateTimeOffset? expiresAt = null) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        RefreshTokenHash = hash,
        CreatedAt = DateTimeOffset.UtcNow,
        ExpiresAt = expiresAt ?? DateTimeOffset.UtcNow.AddDays(14)
    };

    [Fact]
    public async Task Rotate_MarksOldRevoked_CreatesNew()
    {
        using WaterfallDbContext db = _fixture.CreateContext();
        Guid userId = await SeedUserAsync(db);
        EfUserSessionRepository repo = new(db);
        UserSessionDB old = await repo.CreateAsync(Session(userId, new string('a', 64)));
        UserSessionDB next = Session(userId, new string('b', 64));
        DateTimeOffset now = DateTimeOffset.UtcNow;

        UserSessionDB result = await repo.RotateAsync(old, next, now);

        Assert.Equal(next.Id, result.Id);
        Assert.Equal(now, old.RevokedAt);
        Assert.Equal(next.Id, old.ReplacedBySessionId);
        Assert.NotNull(await repo.GetByTokenHashAsync(new string('b', 64)));
    }

    [Fact]
    public async Task RevokeAllForUser_RevokesOnlyActiveOfThatUser()
    {
        using WaterfallDbContext db = _fixture.CreateContext();
        Guid userId = await SeedUserAsync(db);
        Guid otherId = await SeedUserAsync(db);
        EfUserSessionRepository repo = new(db);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await repo.CreateAsync(Session(userId, new string('c', 64)));
        UserSessionDB already = await repo.CreateAsync(Session(userId, new string('d', 64)));
        await repo.RevokeAsync(already, now.AddMinutes(-1));
        await repo.CreateAsync(Session(otherId, new string('e', 64)));

        await repo.RevokeAllForUserAsync(userId, now);

        Assert.NotNull((await repo.GetByTokenHashAsync(new string('c', 64)))!.RevokedAt);
        Assert.NotNull((await repo.GetByTokenHashAsync(new string('d', 64)))!.RevokedAt);
        Assert.Null((await repo.GetByTokenHashAsync(new string('e', 64)))!.RevokedAt);
    }
}
