// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Client.Models.Profile;

/// <summary>Клієнтська копія знімка прогресу (FR-013); сервер — єдине джерело правди.</summary>
public class UserProgressBackupDto
{
    public int Version { get; set; } = 1;
    public DateTimeOffset ExportedAt { get; set; }
    public IReadOnlyList<SavedVacancyBackupDto> SavedVacancies { get; set; } = [];
    public IReadOnlyList<SearchQueryBackupDto> Searches { get; set; } = [];
    public IReadOnlyList<VacancyViewBackupDto> Views { get; set; } = [];
    public UserStatsDto? Stats { get; set; }
}

public class SavedVacancyBackupDto
{
    public Guid VacancyId { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset SavedAt { get; set; }
}

public class SearchQueryBackupDto
{
    public string QueryText { get; set; } = string.Empty;
    public DateTimeOffset SearchedAt { get; set; }
}

public class VacancyViewBackupDto
{
    public Guid VacancyId { get; set; }
    public DateTimeOffset ViewedAt { get; set; }
}

public class ImportProgressResultDto
{
    public int SavedImported { get; set; }
    public int SearchesImported { get; set; }
    public int ViewsImported { get; set; }
    public int SavedSkipped { get; set; }
    public int SearchesSkipped { get; set; }
    public int ViewsSkipped { get; set; }
    public int TotalImported { get; set; }
}
