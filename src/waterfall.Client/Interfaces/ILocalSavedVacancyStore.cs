using Waterfall.Client.Entities;
using Waterfall.Client.Models.SavedVacancies;
using Waterfall.Client.Models.Vacancies;

namespace Waterfall.Client.Interfaces;

public enum LocalSaveStatus
{
    Saved,
    CapReached
}

public sealed record LocalSaveResult(LocalSaveStatus Status, ClientSavedVacancyDB? Entry);

public sealed record LocalSavedVacancyEntry(ClientSavedVacancyDB Favorite, VacancyDto? Vacancy);

/// <summary>
/// Локальне SQLite-сховище «Обраних» вакансій для клієнта (local-first).
/// Працює для авторизованого користувача (ключ — userId) та гостя (<see cref="ClientSavedVacancyDB.GuestOwnerKey"/>).
/// </summary>
public interface ILocalSavedVacancyStore
{
    /// <summary>Максимальна кількість активних збережень (без урахування tombstones), узгоджена із серверним лімітом.</summary>
    const int MaxFavoritesCount = 500;

    /// <summary>Повертає активні (не видалені) збережені вакансії власника з приєднаним локальним знімком вакансії.</summary>
    Task<IReadOnlyList<LocalSavedVacancyEntry>> GetByOwnerAsync(string ownerKey, CancellationToken ct = default);

    /// <summary>Повертає множину ідентифікаторів активних збережених вакансій власника.</summary>
    Task<IReadOnlySet<Guid>> GetSavedVacancyIdsAsync(string ownerKey, CancellationToken ct = default);

    /// <summary>Повертає всі несинхронізовані локальні зміни (включно з tombstones).</summary>
    Task<IReadOnlyList<ClientSavedVacancyDB>> GetPendingAsync(string ownerKey, CancellationToken ct = default);

    /// <summary>Кількість активних збережень власника (без tombstones) для перевірки ліміту 500.</summary>
    Task<int> CountActiveAsync(string ownerKey, CancellationToken ct = default);

    /// <summary>Зберігає або відновлює вакансію локально з перевіркою ліміту <see cref="MaxFavoritesCount"/>.</summary>
    Task<LocalSaveResult> UpsertLocalSaveAsync(
        string ownerKey,
        Guid vacancyId,
        string? notes = null,
        DateTimeOffset? savedAt = null,
        CancellationToken ct = default);

    /// <summary>Оновлює нотатку до локального збереження і позначає його як несинхронізоване.</summary>
    Task<ClientSavedVacancyDB?> UpdateNotesAsync(string ownerKey, Guid vacancyId, string? notes, CancellationToken ct = default);

    /// <summary>Позначає збереження як видалене локально (tombstone) до підтвердження сервером.</summary>
    Task<bool> MarkDeletedAsync(string ownerKey, Guid vacancyId, CancellationToken ct = default);

    /// <summary>Позначає вказані не-видалені збереження як синхронізовані.</summary>
    Task MarkSyncedAsync(string ownerKey, IEnumerable<Guid> vacancyIds, CancellationToken ct = default);

    /// <summary>Остаточно видаляє tombstones після підтвердження DELETE на сервері.</summary>
    Task PruneTombstonesAsync(string ownerKey, IEnumerable<Guid> vacancyIds, CancellationToken ct = default);

    /// <summary>
    /// Зливає завантажений із сервера знімок «Обраного» з локальною таблицею.
    /// Рядки з несинхронізованими локальними змінами не перезаписуються та не видаляються.
    /// </summary>
    Task<(int Added, int Updated, int Removed)> UpsertFromServerAsync(
        string ownerKey,
        IEnumerable<SavedVacancyDto> serverItems,
        CancellationToken ct = default);

    /// <summary>
    /// Переносить гостьові збереження на авторизованого користувача після входу
    /// (об'єднуючи дублікати за найновішим <c>SavedAt</c>).
    /// </summary>
    Task<int> RekeyGuestToUserAsync(string userOwnerKey, CancellationToken ct = default);
}
