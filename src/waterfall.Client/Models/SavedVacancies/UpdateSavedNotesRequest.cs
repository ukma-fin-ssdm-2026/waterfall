// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Client.Models.SavedVacancies;

/// <summary>
/// Тіло PUT /api/v1/saved-vacancies/{vacancyId}; null або порожнє значення очищує нотатку.
/// </summary>
public record UpdateSavedNotesRequest
{
    public string? Notes { get; init; }
}
