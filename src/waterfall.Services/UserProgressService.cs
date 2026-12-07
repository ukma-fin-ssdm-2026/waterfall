// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Microsoft.Extensions.Logging;
using Waterfall.Repository.Entities;
using Waterfall.Repository.Interfaces;
using Waterfall.Services.Interfaces;
using Waterfall.Services.Models.Profile;

namespace Waterfall.Services;

/// <summary>
/// Експорт/імпорт прогресу (FR-013). Статистика похідна від збережених, пошуків і переглядів,
/// тому після імпорту перераховується, а не копіюється з файлу.
/// </summary>
public sealed class UserProgressService : IUserProgressService
{
    private const int MaxSavedVacancies = 500;
    private const int MaxSearches = 500;
    private const int MaxViews = 1000;
    private const int MaxNotesLength = 500;

    private readonly ISavedVacancyRepository _savedVacancies;
    private readonly ISearchQueryRepository _searchQueries;
    private readonly IVacancyViewRepository _views;
    private readonly IVacancyRepository _vacancies;
    private readonly IUserStatsService _stats;
    private readonly ILogger<UserProgressService> _logger;

    public UserProgressService(
        ISavedVacancyRepository savedVacancies,
        ISearchQueryRepository searchQueries,
        IVacancyViewRepository views,
        IVacancyRepository vacancies,
        IUserStatsService stats,
        ILogger<UserProgressService> logger)
    {
        _savedVacancies = savedVacancies;
        _searchQueries = searchQueries;
        _views = views;
        _vacancies = vacancies;
        _stats = stats;
        _logger = logger;
    }

    public async Task<UserProgressBackupDto> ExportAsync(Guid userId, CancellationToken ct = default)
    {
        IReadOnlyList<SavedVacancyDB> saved = await _savedVacancies.GetAllAsync(userId, onlyActive: false, ct);
        IReadOnlyList<SearchQueryDB> searches = await _searchQueries.GetAllForUserAsync(userId, ct);
        IReadOnlyList<VacancyViewDB> views = await _views.GetForUserAsync(userId, ct);
        UserStatsDto stats = await _stats.GetStatsAsync(userId, ct);

        UserProgressBackupDto backup = new()
        {
            ExportedAt = DateTimeOffset.UtcNow,
            SavedVacancies = saved.Select(s => new SavedVacancyBackupDto
            {
                VacancyId = s.VacancyId,
                Notes = s.Notes,
                SavedAt = s.SavedAt
            }).ToList(),
            Searches = searches.Select(q => new SearchQueryBackupDto
            {
                QueryText = q.QueryText,
                SearchedAt = q.SearchedAt
            }).ToList(),
            Views = views.Select(v => new VacancyViewBackupDto
            {
                VacancyId = v.VacancyId,
                ViewedAt = v.ViewedAt
            }).ToList(),
            Stats = stats
        };

        _logger.LogInformation(
            "Експорт прогресу користувача: saved={Saved}, searches={Searches}, views={Views}",
            backup.SavedVacancies.Count, backup.Searches.Count, backup.Views.Count);
        return backup;
    }

    public async Task<ImportProgressResultDto> ImportAsync(Guid userId, UserProgressBackupDto backup, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(backup);
        if (backup.Version != UserProgressBackupDto.CurrentVersion)
        {
            throw new ArgumentException($"Непідтримувана версія файлу: {backup.Version}.", nameof(backup));
        }

        List<SavedVacancyBackupDto> saved = backup.SavedVacancies ?? [];
        List<SearchQueryBackupDto> searches = backup.Searches ?? [];
        List<VacancyViewBackupDto> views = backup.Views ?? [];

        if (saved.Count > MaxSavedVacancies || searches.Count > MaxSearches || views.Count > MaxViews)
        {
            throw new ArgumentException(
                $"Перевищено ліміт імпорту: {MaxSavedVacancies} закладок, {MaxSearches} пошуків, {MaxViews} переглядів.",
                nameof(backup));
        }

        HashSet<Guid> existingSaved = (await _savedVacancies.GetAllAsync(userId, onlyActive: false, ct))
            .Select(s => s.VacancyId).ToHashSet();
        HashSet<(string Text, DateTimeOffset At)> existingSearches = (await _searchQueries.GetAllForUserAsync(userId, ct))
            .Select(q => (q.QueryText, q.SearchedAt)).ToHashSet();
        HashSet<(Guid VacancyId, DateTimeOffset At)> existingViews = (await _views.GetForUserAsync(userId, ct))
            .Select(v => (v.VacancyId, v.ViewedAt)).ToHashSet();

        int savedImported = 0, savedSkipped = 0;
        foreach (SavedVacancyBackupDto item in saved)
        {
            if (item.VacancyId == Guid.Empty || !existingSaved.Add(item.VacancyId)
                || await _vacancies.GetByIdAsync(item.VacancyId, ct) is null)
            {
                savedSkipped++;
                continue;
            }

            string? notes = string.IsNullOrWhiteSpace(item.Notes) ? null : item.Notes.Trim();
            if (notes?.Length > MaxNotesLength)
            {
                savedSkipped++;
                continue;
            }

            await _savedVacancies.SaveAsync(new SavedVacancyDB
            {
                UserId = userId,
                VacancyId = item.VacancyId,
                Notes = notes,
                SavedAt = item.SavedAt == default ? DateTimeOffset.UtcNow : item.SavedAt
            }, ct);
            savedImported++;
        }

        int searchesImported = 0, searchesSkipped = 0;
        foreach (SearchQueryBackupDto item in searches)
        {
            string query = item.QueryText?.Trim() ?? string.Empty;
            if (query.Length == 0 || query.Length > 300 || !existingSearches.Add((query, item.SearchedAt)))
            {
                searchesSkipped++;
                continue;
            }

            await _searchQueries.AddAsync(new SearchQueryDB
            {
                UserId = userId,
                QueryText = query,
                SearchedAt = item.SearchedAt == default ? DateTimeOffset.UtcNow : item.SearchedAt
            }, ct);
            searchesImported++;
        }

        int viewsImported = 0, viewsSkipped = 0;
        foreach (VacancyViewBackupDto item in views)
        {
            if (item.VacancyId == Guid.Empty || !existingViews.Add((item.VacancyId, item.ViewedAt))
                || await _vacancies.GetByIdAsync(item.VacancyId, ct) is null)
            {
                viewsSkipped++;
                continue;
            }

            await _views.AddAsync(new VacancyViewDB
            {
                UserId = userId,
                VacancyId = item.VacancyId,
                ViewedAt = item.ViewedAt == default ? DateTimeOffset.UtcNow : item.ViewedAt
            }, ct);
            viewsImported++;
        }

        _logger.LogInformation(
            "Імпорт прогресу: saved={Saved}, searches={Searches}, views={Views}",
            savedImported, searchesImported, viewsImported);

        return new ImportProgressResultDto
        {
            SavedImported = savedImported,
            SearchesImported = searchesImported,
            ViewsImported = viewsImported,
            SavedSkipped = savedSkipped,
            SearchesSkipped = searchesSkipped,
            ViewsSkipped = viewsSkipped
        };
    }
}
