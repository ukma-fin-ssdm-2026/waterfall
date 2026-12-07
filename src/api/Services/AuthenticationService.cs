// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Waterfall.Repository.Entities;
using Waterfall.Repository.Interfaces;
using Waterfall.Services.Exceptions;
using Waterfall.Services.Interfaces;
using Waterfall.Services.Models.Auth;

namespace Waterfall.Api.Services;

/// <summary>
/// Сервіс автентифікації: реєстрація та вхід (Core Services Layer).
/// Email нормалізується (trim + нижній регістр) до звернення до БД, щоб унікальний індекс
/// покривав регістрозалежні дублікати. Невідомий email і невірний пароль — однаковий виняток (THR-01).
/// Логує лише результат та UserId, ніколи email, пароль чи токен (THR-08).
/// </summary>
/// <remarks>
/// Розміщення: реалізація живе в api, а не в waterfall.Services.
/// waterfall.Services мультитаргетиться на MAUI, а отже поширюється на клієнта;
/// серверні залежності цього сервісу не повинні потрапляти в застосунок клієнта.
/// Контракт (IAuthenticationService) лишається в Services — пошарове розділення
/// (HLD) збережено логічно: тонкий контролер → інтерфейс → DI-реалізація.
/// </remarks>
public sealed class AuthenticationService : IAuthenticationService
{
    private const int LockoutStep = 5;
    private const int MaxLockoutStep = 15;
    private const int RefreshTokenDays = 14;

    private readonly IUserRepository _users;
    private readonly IUserSessionRepository _sessions;
    private readonly ISecurityService _passwordHasher;
    private readonly IJwtTokenService _jwt;
    private readonly ILogger<AuthenticationService> _logger;
    private readonly TimeProvider _time;

    public AuthenticationService(
        IUserRepository users,
        IUserSessionRepository sessions,
        ISecurityService passwordHasher,
        IJwtTokenService jwt,
        ILogger<AuthenticationService> logger,
        TimeProvider? time = null)
    {
        _users = users;
        _sessions = sessions;
        _passwordHasher = passwordHasher;
        _jwt = jwt;
        _logger = logger;
        _time = time ?? TimeProvider.System;
    }

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        string email = NormalizeEmail(request.Email);

        if (await _users.GetByEmailAsync(email, ct) is not null)
        {
            _logger.LogWarning("Спроба реєстрації на вже зайняту адресу.");
            throw new DuplicateEmailException();
        }

        UserDB entity = new()
        {
            Id = Guid.NewGuid(),
            Email = email,
            PasswordHash = _passwordHasher.HashPassword(request.Password),
            Role = request.Role.ToString(),
            CreatedAt = DateTimeOffset.UtcNow
        };

        try
        {
            await _users.CreateAsync(entity, ct);
        }
        catch (DbUpdateException ex)
        {
            // Гонка двох одночасних реєстрацій: унікальний індекс відхилив другу (data-model.md §6.1).
            if (await _users.GetByEmailAsync(email, ct) is not null)
            {
                _logger.LogWarning("Гонка реєстрацій: другу спробу відхилено унікальним індексом.");
                throw new DuplicateEmailException(ex);
            }

            throw;
        }

        _logger.LogInformation("Користувача зареєстровано: {UserId}", entity.Id);
        return await IssueSessionAsync(entity, ct);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        string email = NormalizeEmail(request.Email);

        UserDB? user = await _users.GetByEmailAsync(email, ct);

        // Вирівнювання часу (THR-01).
        // Без цього гілка «немає такого email» була б помітно швидшою і дозволяла б перебирати
        // зареєстровані адреси за часом відповіді. Виклик із null-хешем змушує IPasswordHasher
        // виконати еквівалентну фіктивну роботу проти заглушки.
        PasswordVerifyResult result = _passwordHasher.VerifyPassword(user?.PasswordHash, request.Password);
        DateTimeOffset now = _time.GetUtcNow();

        // Блокування перевіряємо після перевірки пароля, щоб час відповіді не розкривав,
        // чи існує адреса (THR-01). Запит із правильним паролем під час блокування теж відхиляється.
        if (user?.LockedUntil is DateTimeOffset lockedUntil && lockedUntil > now)
        {
            _logger.LogWarning("Спроба входу до заблокованого облікового запису: {UserId}", user.Id);
            throw new AccountLockedException(lockedUntil - now);
        }

        if (user is null || result == PasswordVerifyResult.Failed)
        {
            if (user is not null)
            {
                await RegisterFailedAttemptAsync(user, now, ct);
            }

            _logger.LogWarning("Невдала спроба входу.");
            throw new InvalidCredentialsException();
        }

        if (result == PasswordVerifyResult.SuccessRehashNeeded)
        {
            user.PasswordHash = _passwordHasher.HashPassword(request.Password);
            await _users.UpdateAsync(user, ct);
            _logger.LogInformation("Пароль перехешовано під час входу: {UserId}", user.Id);
        }

        if (user.FailedLoginAttempts > 0 || user.LockedUntil is not null)
        {
            user.FailedLoginAttempts = 0;
            user.LockedUntil = null;
            await _users.UpdateAsync(user, ct);
        }

        _logger.LogInformation("Успішний вхід: {UserId}", user.Id);
        return await IssueSessionAsync(user, ct);
    }

    private async Task RegisterFailedAttemptAsync(UserDB user, DateTimeOffset now, CancellationToken ct)
    {
        user.FailedLoginAttempts++;
        TimeSpan? delay = LockoutDelay(user.FailedLoginAttempts);
        if (delay is not null)
        {
            user.LockedUntil = now + delay.Value;
            _logger.LogWarning(
                "Обліковий запис заблоковано після {Attempts} невдалих спроб: {UserId}",
                user.FailedLoginAttempts,
                user.Id);
        }

        await _users.UpdateAsync(user, ct);
    }

    /// <summary>5/10/15 невдалих спроб → 1/5/15 хвилин блокування; після 15 — найдовша затримка.</summary>
    private static TimeSpan? LockoutDelay(int failedAttempts)
    {
        if (failedAttempts < LockoutStep)
        {
            return null;
        }

        // 5–9 невдалих → 1 хв, 10–14 → 5 хв, 15+ → 15 хв. Після закінчення блокування
        // чергова невдала спроба знову блокує на поточному рівні.
        int step = Math.Min((failedAttempts - 1) / LockoutStep + 1, MaxLockoutStep / LockoutStep);
        return step switch
        {
            1 => TimeSpan.FromMinutes(1),
            2 => TimeSpan.FromMinutes(5),
            _ => TimeSpan.FromMinutes(15)
        };
    }

    public async Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken ct = default)
    {
        string hash = HashRefreshToken(request.RefreshToken);
        UserSessionDB? session = await _sessions.GetByTokenHashAsync(hash, ct);
        DateTimeOffset now = _time.GetUtcNow();

        if (session is null || session.ExpiresAt <= now)
        {
            throw new InvalidCredentialsException();
        }

        if (session.RevokedAt is not null)
        {
            // Повторне використання вже обернутого токена → всі сесії користувача відкликаються (THR-02).
            await _sessions.RevokeAllForUserAsync(session.UserId, now, ct);
            _logger.LogWarning("Повторне використання refresh-токена: {UserId}", session.UserId);
            throw new InvalidCredentialsException();
        }

        UserDB? user = await _users.GetByIdAsync(session.UserId, ct);
        if (user is null)
        {
            throw new InvalidCredentialsException();
        }

        string token = GenerateRefreshToken();
        UserSessionDB next = new()
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            RefreshTokenHash = HashRefreshToken(token),
            CreatedAt = now,
            ExpiresAt = now.AddDays(RefreshTokenDays)
        };

        await _sessions.RotateAsync(session, next, now, ct);
        _logger.LogInformation("Refresh-токен обернуто: {UserId}", user.Id);
        return Map(user, token, next.ExpiresAt);
    }

    public async Task RevokeAsync(Guid userId, string refreshToken, CancellationToken ct = default)
    {
        UserSessionDB? session = await _sessions.GetByTokenHashAsync(HashRefreshToken(refreshToken), ct);
        if (session is null || session.UserId != userId || session.RevokedAt is not null)
        {
            return;
        }

        await _sessions.RevokeAsync(session, _time.GetUtcNow(), ct);
        _logger.LogInformation("Сесію відкликано: {UserId}", userId);
    }

    private async Task<AuthResponse> IssueSessionAsync(UserDB user, CancellationToken ct)
    {
        string token = GenerateRefreshToken();
        DateTimeOffset now = _time.GetUtcNow();
        UserSessionDB session = new()
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            RefreshTokenHash = HashRefreshToken(token),
            CreatedAt = now,
            ExpiresAt = now.AddDays(RefreshTokenDays)
        };

        await _sessions.CreateAsync(session, ct);
        return Map(user, token, session.ExpiresAt);
    }

    private AuthResponse Map(UserDB user, string refreshToken, DateTimeOffset refreshExpiresAt)
    {
        UserRole role = Enum.TryParse(user.Role, ignoreCase: true, out UserRole parsed)
            ? parsed
            : UserRole.JobSeeker;

        (string token, DateTimeOffset expiresAt) = _jwt.Generate(user.Id, user.Email, role.ToString());

        return new AuthResponse
        {
            Token = token,
            ExpiresAt = expiresAt,
            UserId = user.Id,
            Email = user.Email,
            Role = role,
            RefreshToken = refreshToken,
            RefreshExpiresAt = refreshExpiresAt
        };
    }

    private static string GenerateRefreshToken() => Convert
        .ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=')
        .Replace('+', '-')
        .Replace('/', '_');

    private static string HashRefreshToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
