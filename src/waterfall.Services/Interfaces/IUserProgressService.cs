// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Services.Models.Profile;

namespace Waterfall.Services.Interfaces;

/// <summary>
/// Експорт і відновлення прогресу користувача (FR-013): збережені вакансії, історія пошуку й переглядів.
/// Власник визначається виключно з JWT (THR-12); дані з файлу ніколи не містять userId.
/// </summary>
public interface IUserProgressService
{
    Task<UserProgressBackupDto> ExportAsync(Guid userId, CancellationToken ct = default);

    /// <summary>
    /// Зливає backup у профіль користувача; повторний імпорт не створює дублікатів.
    /// Кидає <see cref="ArgumentException"/> для невідомої версії або надто великого файлу.
    /// </summary>
    Task<ImportProgressResultDto> ImportAsync(Guid userId, UserProgressBackupDto backup, CancellationToken ct = default);
}
