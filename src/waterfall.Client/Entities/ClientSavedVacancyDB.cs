using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace Waterfall.Client.Entities;

/// <summary>
/// Локальний запис збереженої вакансії («Обране») у клієнтській SQLite-базі.
/// Підтримує автономну роботу для авторизованого користувача та гостя (<see cref="GuestOwnerKey"/>),
/// відкладену синхронізацію (<see cref="IsSynced"/>) і м'яке видалення-tombstone (<see cref="IsDeleted"/>).
/// </summary>
[Table("SavedVacancies")]
[Index(nameof(OwnerKey), nameof(IsSynced))]
public class ClientSavedVacancyDB
{
    public const string GuestOwnerKey = "guest";

    [Required]
    [MaxLength(128)]
    public string OwnerKey { get; set; } = GuestOwnerKey;

    public Guid VacancyId { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }

    public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset LocalUpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public bool IsSynced { get; set; }

    public bool IsDeleted { get; set; }
}
