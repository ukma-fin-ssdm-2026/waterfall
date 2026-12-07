// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Services.Models.Profile;

/// <summary>
/// Переносний знімок прогресу користувача для FR-013. Вміст PII (нотатки, текст пошуку, перегляди),
/// тому віддається лише власнику за JWT і ніколи не пишеться в логи.
/// </summary>
public record UserProgressBackupDto
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    public DateTimeOffset ExportedAt { get; init; }
    public List<SavedVacancyBackupDto> SavedVacancies { get; init; } = [];
    public List<SearchQueryBackupDto> Searches { get; init; } = [];
    public List<VacancyViewBackupDto> Views { get; init; } = [];

    /// <summary>Інформаційний знімок; при імпорті статистика перераховується, а не береться з файлу.</summary>
    public UserStatsDto? Stats { get; init; }
}

public record SavedVacancyBackupDto
{
    public Guid VacancyId { get; init; }
    public string? Notes { get; init; }
    public DateTimeOffset SavedAt { get; init; }
}

public record SearchQueryBackupDto
{
    public string QueryText { get; init; } = string.Empty;
    public DateTimeOffset SearchedAt { get; init; }
}

public record VacancyViewBackupDto
{
    public Guid VacancyId { get; init; }
    public DateTimeOffset ViewedAt { get; init; }
}

/// <summary>Підсумок імпорту: скільки записів додано й скільки пропущено як дублікати/невалідні.</summary>
public record ImportProgressResultDto
{
    public int SavedImported { get; init; }
    public int SearchesImported { get; init; }
    public int ViewsImported { get; init; }
    public int SavedSkipped { get; init; }
    public int SearchesSkipped { get; init; }
    public int ViewsSkipped { get; init; }
    public int TotalImported => SavedImported + SearchesImported + ViewsImported;
}
