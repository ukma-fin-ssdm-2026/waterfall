// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace Waterfall.Repository.Entities;

/// <summary>
/// Сесія оновлення access-JWT (THR-02). У БД зберігається лише хеш refresh-токена,
/// сам токен існує тільки у клієнта (SecureStorage) і у відповіді видачі.
/// </summary>
[Table("UserSessions")]
[Index(nameof(RefreshTokenHash), IsUnique = true)]
[Index(nameof(UserId))]
public class UserSessionDB
{
    [Key]
    public Guid Id { get; set; }

    [Required]
    public Guid UserId { get; set; }

    /// <summary>SHA-256 непідробного токена у нижньому регістрі (64 шістнадцяткові символи).</summary>
    [Required]
    [MaxLength(64)]
    public string RefreshTokenHash { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>Сесія, яка замінила цю при ротації (для виявлення повторного використання).</summary>
    public Guid? ReplacedBySessionId { get; set; }

    [ForeignKey(nameof(UserId))]
    public UserDB User { get; set; } = null!;
}
