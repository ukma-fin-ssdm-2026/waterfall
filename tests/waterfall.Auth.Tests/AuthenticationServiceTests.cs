using Waterfall.Api.Services;
using Waterfall.Repository.Entities;
using Waterfall.Services.Exceptions;
using Waterfall.Services.Interfaces;
using Waterfall.Services.Models.Auth;

namespace Waterfall.Auth.Tests;

/// <summary>
/// Unit tests for <see cref="AuthenticationService"/>: registration and login paths.
/// </summary>
public sealed class AuthenticationServiceTests
{
    private const string Password = "Secret123456";

    [Fact]
    public async Task Register_Success_CreatesNormalizedUser_ReturnsToken()
    {
        var users = new FakeUserRepository();
        var hasher = new FakePasswordHasher();
        var jwt = new FakeJwtTokenService();
        var logger = new FakeLogger<AuthenticationService>();
        var service = new AuthenticationService(users, new FakeUserSessionRepository(), hasher, jwt, logger);

        AuthResponse response = await service.RegisterAsync(new RegisterRequest
        {
            Email = "  New.User@Example.COM ",
            Password = Password,
            Role = UserRole.Analyst
        });

        Assert.Single(users.Created);
        UserDB created = users.Created[0];
        Assert.Equal("new.user@example.com", created.Email);
        Assert.Equal("hash_" + Password, created.PasswordHash);
        Assert.Equal("Analyst", created.Role);
        Assert.Equal("fake-jwt-token", response.Token);
        Assert.Equal(created.Id, response.UserId);
        Assert.Equal("new.user@example.com", response.Email);
        Assert.Equal(UserRole.Analyst, response.Role);
        Assert.Single(jwt.GenerateCalls);
        Assert.Equal((created.Id, "new.user@example.com", "Analyst"), jwt.GenerateCalls[0]);
    }

    [Fact]
    public async Task Register_DuplicateEmail_Throws_WithoutCreating()
    {
        var users = new FakeUserRepository();
        users.Seed(new UserDB { Id = Guid.NewGuid(), Email = "taken@example.com", PasswordHash = "h", Role = "JobSeeker" });
        var service = new AuthenticationService(users, new FakeUserSessionRepository(), new FakePasswordHasher(), new FakeJwtTokenService(), new FakeLogger<AuthenticationService>());

        await Assert.ThrowsAsync<DuplicateEmailException>(() =>
            service.RegisterAsync(new RegisterRequest { Email = "  TAKEN@example.com ", Password = Password }));

        Assert.Empty(users.Created);
    }

    [Fact]
    public async Task Register_RaceUniqueViolation_MapsToDuplicateEmail()
    {
        var users = new FakeUserRepository { ThrowUniqueViolationOnCreate = true };
        var service = new AuthenticationService(users, new FakeUserSessionRepository(), new FakePasswordHasher(), new FakeJwtTokenService(), new FakeLogger<AuthenticationService>());

        await Assert.ThrowsAsync<DuplicateEmailException>(() =>
            service.RegisterAsync(new RegisterRequest { Email = "racer@example.com", Password = Password }));
    }

    [Fact]
    public async Task Login_UnknownStoredRole_FallsBackToJobSeeker()
    {
        var users = new FakeUserRepository();
        users.Seed(new UserDB { Id = Guid.NewGuid(), Email = "legacy@example.com", PasswordHash = "h", Role = "SuperAdmin" });
        var jwt = new FakeJwtTokenService();
        var service = new AuthenticationService(users, new FakeUserSessionRepository(), new FakePasswordHasher(), jwt, new FakeLogger<AuthenticationService>());

        AuthResponse response = await service.LoginAsync(new LoginRequest { Email = "legacy@example.com", Password = Password });

        Assert.Equal(UserRole.JobSeeker, response.Role);
        Assert.Equal("JobSeeker", jwt.GenerateCalls[0].Role);
    }

    [Fact]
    public async Task Register_LogsUserId_NeverEmail()
    {
        const string email = "private.user@example.com";
        var logger = new FakeLogger<AuthenticationService>();
        var service = new AuthenticationService(new FakeUserRepository(), new FakeUserSessionRepository(), new FakePasswordHasher(), new FakeJwtTokenService(), logger);

        AuthResponse response = await service.RegisterAsync(new RegisterRequest { Email = email, Password = Password });

        Assert.NotEmpty(logger.Logs);
        foreach (string entry in logger.Logs)
        {
            Assert.DoesNotContain(email, entry, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Password, entry, StringComparison.Ordinal);
        }

        Assert.Contains(logger.Logs, e => e.Contains(response.UserId.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Login_Success_ReturnsToken()
    {
        var users = new FakeUserRepository();
        var userId = Guid.NewGuid();
        users.Seed(new UserDB { Id = userId, Email = "seeker@example.com", PasswordHash = "hash_" + Password, Role = "JobSeeker" });
        var service = new AuthenticationService(users, new FakeUserSessionRepository(), new FakePasswordHasher(), new FakeJwtTokenService(), new FakeLogger<AuthenticationService>());

        AuthResponse response = await service.LoginAsync(new LoginRequest { Email = " Seeker@Example.com ", Password = Password });

        Assert.Equal(userId, response.UserId);
        Assert.Equal("seeker@example.com", response.Email);
        Assert.Equal("fake-jwt-token", response.Token);
        Assert.Equal("seeker@example.com", users.GetByEmailCalls[0]);
    }

    [Fact]
    public async Task Login_UnknownEmail_ThrowsInvalidCredentials_AndVerifiesNullHash()
    {
        var users = new FakeUserRepository();
        var hasher = new FakePasswordHasher { VerifyFunc = (_, _) => PasswordVerifyResult.Failed };
        var service = new AuthenticationService(users, new FakeUserSessionRepository(), hasher, new FakeJwtTokenService(), new FakeLogger<AuthenticationService>());

        InvalidCredentialsException ex = await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            service.LoginAsync(new LoginRequest { Email = "ghost@example.com", Password = Password }));

        // Generic message: must not reveal whether the email exists (THR-01).
        Assert.Equal("Неправильний email або пароль.", ex.Message);
        Assert.Single(hasher.VerifyCalls);
        Assert.Null(hasher.VerifyCalls[0].Hash);
    }

    [Fact]
    public async Task Login_WrongPassword_ThrowsSameExceptionAsUnknownEmail()
    {
        var users = new FakeUserRepository();
        users.Seed(new UserDB { Id = Guid.NewGuid(), Email = "real@example.com", PasswordHash = "hash_correct", Role = "JobSeeker" });
        var hasher = new FakePasswordHasher { VerifyFunc = (_, _) => PasswordVerifyResult.Failed };
        var service = new AuthenticationService(users, new FakeUserSessionRepository(), hasher, new FakeJwtTokenService(), new FakeLogger<AuthenticationService>());

        Task<InvalidCredentialsException> wrongPassword = Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            service.LoginAsync(new LoginRequest { Email = "real@example.com", Password = "Wrong99999999" }));
        Task<InvalidCredentialsException> unknownEmail = Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            service.LoginAsync(new LoginRequest { Email = "nobody@example.com", Password = "Wrong99999999" }));

        Assert.Equal((await wrongPassword).Message, (await unknownEmail).Message);
        Assert.Equal("hash_correct", hasher.VerifyCalls[0].Hash);
    }

    [Fact]
    public async Task Login_RehashNeeded_RehashesAndUpdates()
    {
        var users = new FakeUserRepository();
        var user = new UserDB { Id = Guid.NewGuid(), Email = "rehash@example.com", PasswordHash = "old-hash", Role = "JobSeeker" };
        users.Seed(user);
        var hasher = new FakePasswordHasher { VerifyFunc = (_, _) => PasswordVerifyResult.SuccessRehashNeeded };
        var service = new AuthenticationService(users, new FakeUserSessionRepository(), hasher, new FakeJwtTokenService(), new FakeLogger<AuthenticationService>());

        await service.LoginAsync(new LoginRequest { Email = "rehash@example.com", Password = Password });

        Assert.Single(users.Updated);
        Assert.Equal("hash_" + Password, user.PasswordHash);
    }

    [Fact]
    public async Task Login_FifthFailure_LocksAccountForOneMinute()
    {
        var users = new FakeUserRepository();
        var user = new UserDB { Id = Guid.NewGuid(), Email = "lock@example.com", PasswordHash = "hash_correct", Role = "JobSeeker" };
        users.Seed(user);
        var hasher = new FakePasswordHasher { VerifyFunc = (_, _) => PasswordVerifyResult.Failed };
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var service = new AuthenticationService(users, new FakeUserSessionRepository(), hasher, new FakeJwtTokenService(), new FakeLogger<AuthenticationService>(), time);

        for (int i = 0; i < 4; i++)
        {
            await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
                service.LoginAsync(new LoginRequest { Email = "lock@example.com", Password = "Wrong99999999" }));
        }

        Assert.Null(user.LockedUntil);
        await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            service.LoginAsync(new LoginRequest { Email = "lock@example.com", Password = "Wrong99999999" }));

        Assert.Equal(5, user.FailedLoginAttempts);
        Assert.Equal(time.Now.AddMinutes(1), user.LockedUntil);
        AccountLockedException locked = await Assert.ThrowsAsync<AccountLockedException>(() =>
            service.LoginAsync(new LoginRequest { Email = "lock@example.com", Password = Password }));
        Assert.Equal(TimeSpan.FromMinutes(1), locked.RetryAfter);
    }

    [Fact]
    public async Task Login_TenthFailure_AfterExpiry_UsesFiveMinuteLockout()
    {
        var users = new FakeUserRepository();
        var user = new UserDB
        {
            Id = Guid.NewGuid(), Email = "escalate@example.com", PasswordHash = "hash_correct",
            Role = "JobSeeker", FailedLoginAttempts = 5, LockedUntil = null
        };
        users.Seed(user);
        var hasher = new FakePasswordHasher { VerifyFunc = (_, _) => PasswordVerifyResult.Failed };
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var service = new AuthenticationService(users, new FakeUserSessionRepository(), hasher, new FakeJwtTokenService(), new FakeLogger<AuthenticationService>(), time);

        for (int i = 0; i < 5; i++)
        {
            // Після кожного блокування чекаємо до його закінчення, інакше запит відхиляється як 429.
            if (user.LockedUntil is DateTimeOffset lockedUntil && lockedUntil > time.Now)
            {
                time.Advance(lockedUntil - time.Now + TimeSpan.FromSeconds(1));
            }

            await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
                service.LoginAsync(new LoginRequest { Email = "escalate@example.com", Password = "Wrong99999999" }));
        }

        Assert.Equal(10, user.FailedLoginAttempts);
        Assert.Equal(time.Now.AddMinutes(5), user.LockedUntil);
    }

    [Fact]
    public async Task Login_SuccessAfterFailures_ResetsCounterAndLock()
    {
        var users = new FakeUserRepository();
        var user = new UserDB
        {
            Id = Guid.NewGuid(), Email = "reset@example.com", PasswordHash = "hash_correct",
            Role = "JobSeeker", FailedLoginAttempts = 4
        };
        users.Seed(user);
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var service = new AuthenticationService(users, new FakeUserSessionRepository(), new FakePasswordHasher(), new FakeJwtTokenService(), new FakeLogger<AuthenticationService>(), time);

        await service.LoginAsync(new LoginRequest { Email = "reset@example.com", Password = Password });

        Assert.Equal(0, user.FailedLoginAttempts);
        Assert.Null(user.LockedUntil);
        Assert.Contains(user, users.Updated);
    }

    [Fact]
    public async Task Login_AfterLockExpires_AllowsSuccess()
    {
        var users = new FakeUserRepository();
        var user = new UserDB
        {
            Id = Guid.NewGuid(), Email = "expired@example.com", PasswordHash = "hash_correct",
            Role = "JobSeeker", FailedLoginAttempts = 5,
            LockedUntil = new DateTimeOffset(2026, 12, 7, 9, 59, 0, TimeSpan.Zero)
        };
        users.Seed(user);
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var service = new AuthenticationService(users, new FakeUserSessionRepository(), new FakePasswordHasher(), new FakeJwtTokenService(), new FakeLogger<AuthenticationService>(), time);

        AuthResponse response = await service.LoginAsync(new LoginRequest { Email = "expired@example.com", Password = Password });

        Assert.Equal(user.Id, response.UserId);
        Assert.Equal(0, user.FailedLoginAttempts);
        Assert.Null(user.LockedUntil);
    }

    [Fact]
    public async Task Register_IssuesRefreshTokenWithFourteenDayExpiry()
    {
        var users = new FakeUserRepository();
        var sessions = new FakeUserSessionRepository();
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var service = new AuthenticationService(users, sessions, new FakePasswordHasher(), new FakeJwtTokenService(), new FakeLogger<AuthenticationService>(), time);

        AuthResponse response = await service.RegisterAsync(new RegisterRequest
        {
            Email = "fresh@example.com",
            Password = Password
        });

        Assert.False(string.IsNullOrWhiteSpace(response.RefreshToken));
        Assert.Equal(time.Now.AddDays(14), response.RefreshExpiresAt);
        UserSessionDB stored = Assert.Single(sessions.Sessions);
        Assert.Equal(response.UserId, stored.UserId);
        Assert.NotEqual(response.RefreshToken, stored.RefreshTokenHash);
    }

    [Fact]
    public async Task Refresh_RotatesSessionAndIssuesNewTokens()
    {
        var users = new FakeUserRepository();
        Guid userId = Guid.NewGuid();
        users.Seed(new UserDB { Id = userId, Email = "seeker@example.com", PasswordHash = "hash_" + Password, Role = "JobSeeker" });
        var sessions = new FakeUserSessionRepository();
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var service = new AuthenticationService(users, sessions, new FakePasswordHasher(), new FakeJwtTokenService(), new FakeLogger<AuthenticationService>(), time);

        AuthResponse first = await service.LoginAsync(new LoginRequest { Email = "seeker@example.com", Password = Password });
        AuthResponse second = await service.RefreshAsync(new RefreshRequest { RefreshToken = first.RefreshToken });

        Assert.NotEqual(first.RefreshToken, second.RefreshToken);
        Assert.Single(sessions.Rotated);
        Assert.NotNull(sessions.Rotated[0].RevokedAt);
        Assert.Equal(2, sessions.Sessions.Count);
    }

    [Fact]
    public async Task Refresh_ReuseOfRotatedToken_RevokesAllSessions()
    {
        var users = new FakeUserRepository();
        Guid userId = Guid.NewGuid();
        users.Seed(new UserDB { Id = userId, Email = "reuse@example.com", PasswordHash = "hash_" + Password, Role = "JobSeeker" });
        var sessions = new FakeUserSessionRepository();
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var service = new AuthenticationService(users, sessions, new FakePasswordHasher(), new FakeJwtTokenService(), new FakeLogger<AuthenticationService>(), time);

        AuthResponse first = await service.LoginAsync(new LoginRequest { Email = "reuse@example.com", Password = Password });
        _ = await service.RefreshAsync(new RefreshRequest { RefreshToken = first.RefreshToken });

        await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            service.RefreshAsync(new RefreshRequest { RefreshToken = first.RefreshToken }));

        Assert.Contains(userId, sessions.RevokedUsers);
    }

    [Fact]
    public async Task Refresh_ExpiredToken_Throws()
    {
        var users = new FakeUserRepository();
        Guid userId = Guid.NewGuid();
        users.Seed(new UserDB { Id = userId, Email = "expired@example.com", PasswordHash = "hash", Role = "JobSeeker" });
        var sessions = new FakeUserSessionRepository();
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var service = new AuthenticationService(users, sessions, new FakePasswordHasher(), new FakeJwtTokenService(), new FakeLogger<AuthenticationService>(), time);

        AuthResponse first = await service.LoginAsync(new LoginRequest { Email = "expired@example.com", Password = Password });
        time.Advance(TimeSpan.FromDays(15));

        await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            service.RefreshAsync(new RefreshRequest { RefreshToken = first.RefreshToken }));
    }

    [Fact]
    public async Task Revoke_UnknownToken_IsNoOp()
    {
        var users = new FakeUserRepository();
        var sessions = new FakeUserSessionRepository();
        var service = new AuthenticationService(users, sessions, new FakePasswordHasher(), new FakeJwtTokenService(), new FakeLogger<AuthenticationService>());

        await service.RevokeAsync(Guid.NewGuid(), "unknown-token");

        Assert.Empty(sessions.RevokedUsers);
    }

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; private set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;

        public void Advance(TimeSpan by) => Now += by;
    }
}
