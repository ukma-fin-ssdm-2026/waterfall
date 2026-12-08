using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace Waterfall.Client.Entities;

/// <summary>
/// Локальний запис збереженої вакансії («Обране») у клієнтській SQLite-базі.
/// Підтримує автономну роботу для авторизованого користувача та гостя (<see cref="GuestOwnerKey"/>),
/// відкладену синхронізацію (<see cref="IsSynced"/>) і м'яке видалення-tombstone (<see cref="IsDeleted"/>).
/// </summary>
/// <remarks>
/// Без атрибутів довжини (`MaxLength`): клієнтський MAUI-проєкт аналізується під trimming (IL2026),
/// а реальна схема задається raw-SQL у `ClientDatabaseBootstrapper`; межі перевіряє код
/// (нотатка — до 500 символів у `VacancyItemViewModel`, власник — userId або `"guest"`).
/// </remarks>
[Table("SavedVacancies")]
[Index(nameof(OwnerKey), nameof(IsSynced))]
public class ClientSavedVacancyDB
{
    public const string GuestOwnerKey = "guest";

    public string OwnerKey { get; set; } = GuestOwnerKey;

    public Guid VacancyId { get; set; }

    public string? Notes { get; set; }

    public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset LocalUpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public bool IsSynced { get; set; }

    public bool IsDeleted { get; set; }
}
