// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.ComponentModel.DataAnnotations;

namespace Waterfall.Services.Models.SavedVacancies;

/// <summary>
/// Тіло PUT /api/v1/saved-vacancies/{vacancyId}: повна заміна нотатки до збереженої вакансії.
/// Порожнє або відсутнє значення очищує нотатку.
/// </summary>
public record UpdateSavedNotesRequest
{
    /// <summary>
    /// Нова нотатка (до 500 символів); null або порожній рядок — очистити нотатку.
    /// </summary>
    /// <example>Подати резюме у понеділок</example>
    [StringLength(500, ErrorMessage = "Довжина notes не може перевищувати 500 символів")]
    public string? Notes { get; init; }
}
