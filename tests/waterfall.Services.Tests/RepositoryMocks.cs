// AI: моки та тестові дублери репозиторіїв (RepositoryMocks, FakeVacancyRepository, FakeSavedVacancyRepository, Lab 06); перевірено: запуск dotnet test, самоперевірка автора (Денис Сидоренко, §8)
// AI: фіксація переданих нормалізованих фільтрів; перевірено: тести VacancyServiceTests

using Microsoft.Extensions.Logging;
using Waterfall.Repository.Entities;
using Waterfall.Repository.Interfaces;
using Waterfall.Services.Interfaces;
using Waterfall.Services.Models.Common;
using Waterfall.Services.Models.Profile;
using Waterfall.Services.Models.Vacancies;

namespace Waterfall.Services.Tests;

/// <summary>
/// Моки та тестові дублери (RepositoryMocks) для ізольованого тестування сервісного рівня.
/// Дозволяють тестувати Cache-Aside, Stale-Cache (REL-001) та бізнес-правила в ізоляції від БД.
/// </summary>
public sealed class FakeLogger<T> : ILogger<T>
{
    private readonly List<string> _logs = [];
    public IReadOnlyList<string> Logs => _logs;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        _logs.Add($"[{logLevel}] {formatter(state, exception)}");
    }
}

public sealed class FakeVacancyRepository : IVacancyRepository
{
    public List<VacancyDB> Vacancies { get; } = [];
    public bool ShouldThrowOnGetAll { get; set; }
    public List<string?> GetAllSearchCalls { get; } = [];
    public List<string?> GetAllSourceCalls { get; } = [];
    public List<string?> GetAllLocationCalls { get; } = [];
    public List<WorkFormat?> GetAllWorkFormatCalls { get; } = [];
    public List<int?> GetAllMaxExperienceCalls { get; } = [];
    public List<string?> GetAllCategoryGroupCalls { get; } = [];
    public List<IReadOnlyList<string>?> GetAllSkillsCalls { get; } = [];
    public List<VacancyDB> CreatedVacancies { get; } = [];
    public List<VacancyDB> UpdatedVacancies { get; } = [];
    public List<Guid> DeletedIds { get; } = [];

    public Task<(IReadOnlyList<VacancyDB> Items, int TotalCount)> GetAllAsync(
        string? search = null,
        string? category = null,
        string? experience = null,
        string? location = null,
        string? schedule = null,
        WorkFormat? workFormat = null,
        int? maxExperienceMonths = null,
        string? categoryGroup = null,
        IReadOnlyList<string>? skills = null,
        decimal? minSalary = null,
        decimal? maxSalary = null,
        string? source = null,
        bool onlyActive = true,
        string? sortBy = null,
        string? sortOrder = null,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default)
    {
        if (ShouldThrowOnGetAll)
        {
            throw new InvalidOperationException("Simulated database failure for Stale-Cache testing.");
        }

        GetAllSearchCalls.Add(search);
        GetAllSourceCalls.Add(source);
        GetAllLocationCalls.Add(location);
        GetAllWorkFormatCalls.Add(workFormat);
        GetAllMaxExperienceCalls.Add(maxExperienceMonths);
        GetAllCategoryGroupCalls.Add(categoryGroup);
        GetAllSkillsCalls.Add(skills);
        IReadOnlyList<VacancyDB> items = Vacancies
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return Task.FromResult((items, Vacancies.Count));
    }

    public Task<VacancyDB?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        VacancyDB? match = Vacancies.FirstOrDefault(v => v.Id == id);
        return Task.FromResult(match);
    }

    public Task<VacancyDB> CreateAsync(VacancyDB entity, CancellationToken ct = default)
    {
        Vacancies.Add(entity);
        CreatedVacancies.Add(entity);
        return Task.FromResult(entity);
    }

    public Task<VacancyDB?> UpdateAsync(VacancyDB entity, CancellationToken ct = default)
    {
        int index = Vacancies.FindIndex(v => v.Id == entity.Id);
        if (index == -1)
        {
            return Task.FromResult<VacancyDB?>(null);
        }

        Vacancies[index] = entity;
        UpdatedVacancies.Add(entity);
        return Task.FromResult<VacancyDB?>(entity);
    }

    public Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        int removed = Vacancies.RemoveAll(v => v.Id == id);
        if (removed > 0)
        {
            DeletedIds.Add(id);
            return Task.FromResult(true);
        }

        return Task.FromResult(false);
    }

    public Task<IReadOnlyList<VacancyDB>> GetBySourceIdsAsync(string source, IReadOnlyCollection<string> externalIds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<VacancyDB>>(Vacancies.Where(v => v.Source == source && v.ExternalId is not null && externalIds.Contains(v.ExternalId)).ToList());

    public Task<(int Created, int Updated)> BulkUpsertAsync(IReadOnlyList<VacancyDB> vacancies, CancellationToken ct = default)
    {
        return Task.FromResult((vacancies.Count, 0));
    }

    public Task<int> DeactivateExpiredAsync(DateTimeOffset publishedBefore, CancellationToken ct = default)
    {
        int count = 0;
        foreach (VacancyDB vacancy in Vacancies.Where(v => v.IsActive && v.PublishedAt < publishedBefore))
        {
            vacancy.IsActive = false;
            count++;
        }

        return Task.FromResult(count);
    }

    public Task<IReadOnlyList<VacancyDB>> GetAllForSyncAsync(
        DateTimeOffset? since = null,
        IReadOnlyCollection<Guid>? includeIds = null,
        CancellationToken ct = default)
    {
        IEnumerable<VacancyDB> query = Vacancies;
        if (since.HasValue)
        {
            DateTimeOffset threshold = since.Value;
            query = query.Where(v => v.LastSeenAt >= threshold || v.FirstSeenAt >= threshold || (includeIds?.Contains(v.Id) ?? false));
        }

        return Task.FromResult<IReadOnlyList<VacancyDB>>(query.ToList());
    }

    public Task<int> CountAllAsync(CancellationToken ct = default) =>
        Task.FromResult(Vacancies.Count);

    public Task<VacancySyncMergeResult> SyncMergeAsync(IReadOnlyList<VacancyDB> vacancies, CancellationToken ct = default)
    {
        int created = 0;
        int updated = 0;
        List<Guid> ids = [];
        foreach (VacancyDB incoming in vacancies)
        {
            VacancyDB? existing = Vacancies.FirstOrDefault(v =>
                (!string.IsNullOrWhiteSpace(incoming.ExternalId) && v.Source == incoming.Source && v.ExternalId == incoming.ExternalId)
                || v.Id == incoming.Id
                || (!string.IsNullOrWhiteSpace(incoming.SourceUrl) && string.Equals(v.SourceUrl, incoming.SourceUrl, StringComparison.OrdinalIgnoreCase)));
            if (existing is null)
            {
                Vacancies.Add(incoming);
                ids.Add(incoming.Id);
                created++;
            }
            else
            {
                ids.Add(existing.Id);
                if (incoming.LastSeenAt > existing.LastSeenAt)
                {
                    existing.Category = incoming.Category;
                    existing.LastSeenAt = incoming.LastSeenAt;
                    updated++;
                }
            }
        }

        return Task.FromResult(new VacancySyncMergeResult(created, updated, ids));
    }
}

public sealed class FakeSavedVacancyRepository : ISavedVacancyRepository
{
    public List<SavedVacancyDB> SavedVacancies { get; } = [];
    public List<Guid> ExistsCalls { get; } = [];
    public List<Guid> DeleteCalls { get; } = [];
    public List<(Guid VacancyId, Guid UserId, string? Notes)> UpdateNotesCalls { get; } = [];

    public Task<IReadOnlyList<SavedVacancyDB>> GetAllAsync(Guid userId, bool onlyActive = true, CancellationToken ct = default)
    {
        IReadOnlyList<SavedVacancyDB> matches = SavedVacancies
            .Where(s => s.UserId == userId && (!onlyActive || s.Vacancy == null || s.Vacancy.IsActive))
            .ToList();
        return Task.FromResult(matches);
    }

    public Task<SavedVacancyDB?> GetByIdAsync(Guid id, Guid userId, CancellationToken ct = default)
    {
        SavedVacancyDB? match = SavedVacancies.FirstOrDefault(s => s.VacancyId == id && s.UserId == userId);
        return Task.FromResult(match);
    }

    public Task<SavedVacancyDB> SaveAsync(SavedVacancyDB entity, CancellationToken ct = default)
    {
        if (SavedVacancies.Any(s => s.UserId == entity.UserId && s.VacancyId == entity.VacancyId))
        {
            throw new Microsoft.EntityFrameworkCore.DbUpdateException(
                "Duplicate saved vacancy",
                new InvalidOperationException("UNIQUE constraint failed: SavedVacancies.UserId, SavedVacancies.VacancyId"));
        }

        SavedVacancies.Add(entity);
        return Task.FromResult(entity);
    }

    public Task<SavedVacancyDB?> UpdateNotesAsync(Guid vacancyId, Guid userId, string? notes, CancellationToken ct = default)
    {
        UpdateNotesCalls.Add((vacancyId, userId, notes));
        SavedVacancyDB? match = SavedVacancies.FirstOrDefault(s => s.VacancyId == vacancyId && s.UserId == userId);
        if (match is null)
        {
            return Task.FromResult<SavedVacancyDB?>(null);
        }

        match.Notes = notes;
        return Task.FromResult<SavedVacancyDB?>(match);
    }

    public Task<bool> DeleteAsync(Guid id, Guid userId, CancellationToken ct = default)
    {
        DeleteCalls.Add(id);
        int removed = SavedVacancies.RemoveAll(s => s.VacancyId == id && s.UserId == userId);
        return Task.FromResult(removed > 0);
    }

    public Task<bool> ExistsForVacancyAsync(Guid vacancyId, Guid? userId, CancellationToken ct = default)
    {
        ExistsCalls.Add(vacancyId);
        if (userId == null) return Task.FromResult(false);
        bool exists = SavedVacancies.Any(s => s.VacancyId == vacancyId && s.UserId == userId.Value);
        return Task.FromResult(exists);
    }

    public Task<HashSet<Guid>> GetSavedVacancyIdsAsync(IEnumerable<Guid> vacancyIds, Guid userId, CancellationToken ct = default)
    {
        HashSet<Guid> set = vacancyIds.ToHashSet();
        HashSet<Guid> found = SavedVacancies
            .Where(s => s.UserId == userId && set.Contains(s.VacancyId))
            .Select(s => s.VacancyId)
            .ToHashSet();
        return Task.FromResult(found);
    }
}

public sealed class FakeVacancyCacheService : IVacancyCacheService
{
    public Dictionary<string, PagedResult<VacancyDto>> PagedCache { get; } = new();
    public Dictionary<Guid, VacancyDto> DetailCache { get; } = new();
    public PagedResult<VacancyDto>? StaleCatalogToReturn { get; set; }
    public DateTimeOffset? LastCatalogRefreshedAt { get; set; }
    public int InvalidateCatalogCallCount { get; private set; }
    public List<Guid> InvalidateVacancyCalls { get; } = [];
    public long Hits { get; set; }
    public long Misses { get; set; }

    public Task<PagedResult<VacancyDto>?> GetPagedVacanciesAsync(VacancyFilterParameters filter, CancellationToken ct = default)
    {
        string key = $"p={filter.Page}:ps={filter.PageSize}:q={filter.Search}:src={filter.Source}";
        if (PagedCache.TryGetValue(key, out PagedResult<VacancyDto>? result))
        {
            Hits++;
            return Task.FromResult<PagedResult<VacancyDto>?>(result);
        }

        Misses++;
        return Task.FromResult<PagedResult<VacancyDto>?>(null);
    }

    public Task SetPagedVacanciesAsync(VacancyFilterParameters filter, PagedResult<VacancyDto> result, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        string key = $"p={filter.Page}:ps={filter.PageSize}:q={filter.Search}:src={filter.Source}";
        PagedCache[key] = result;
        return Task.CompletedTask;
    }

    public Task<VacancyDto?> GetVacancyByIdAsync(Guid id, CancellationToken ct = default)
    {
        if (DetailCache.TryGetValue(id, out VacancyDto? vac))
        {
            Hits++;
            return Task.FromResult<VacancyDto?>(vac);
        }

        Misses++;
        return Task.FromResult<VacancyDto?>(null);
    }

    public Task SetVacancyByIdAsync(Guid id, VacancyDto vacancy, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        DetailCache[id] = vacancy;
        return Task.CompletedTask;
    }

    public Task InvalidateCatalogAsync(CancellationToken ct = default)
    {
        InvalidateCatalogCallCount++;
        PagedCache.Clear();
        return Task.CompletedTask;
    }

    public Task InvalidateVacancyAsync(Guid id, CancellationToken ct = default)
    {
        InvalidateVacancyCalls.Add(id);
        DetailCache.Remove(id);
        InvalidateCatalogCallCount++;
        PagedCache.Clear();
        return Task.CompletedTask;
    }

    public PagedResult<VacancyDto>? GetStaleCatalog() => StaleCatalogToReturn;

    public (long Hits, long Misses) GetMetrics() => (Hits, Misses);
}

public sealed class FakeSearchQueryRepository : ISearchQueryRepository
{
    public List<SearchQueryDB> Queries { get; } = [];
    public List<string> AddedQueryTexts { get; } = [];

    public Task AddAsync(SearchQueryDB entity, CancellationToken ct = default)
    {
        if (entity.Id == Guid.Empty)
        {
            entity.Id = Guid.NewGuid();
        }

        Queries.Add(entity);
        AddedQueryTexts.Add(entity.QueryText);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SearchQueryDB>> GetRecentAsync(Guid userId, int limit, CancellationToken ct = default)
    {
        IReadOnlyList<SearchQueryDB> items = Queries
            .Where(q => q.UserId == userId)
            .OrderByDescending(q => q.SearchedAt)
            .Take(Math.Max(0, limit))
            .ToList();
        return Task.FromResult(items);
    }

    public Task<IReadOnlyList<SearchQueryDB>> GetAllForUserAsync(Guid userId, CancellationToken ct = default)
    {
        IReadOnlyList<SearchQueryDB> items = Queries
            .Where(q => q.UserId == userId)
            .OrderByDescending(q => q.SearchedAt)
            .ToList();
        return Task.FromResult(items);
    }

    public Task<SearchQueryDB?> GetLatestAsync(Guid userId, CancellationToken ct = default)
    {
        SearchQueryDB? latest = Queries
            .Where(q => q.UserId == userId)
            .OrderByDescending(q => q.SearchedAt)
            .FirstOrDefault();
        return Task.FromResult(latest);
    }

    public Task<int> GetCountAsync(Guid userId, CancellationToken ct = default)
    {
        return Task.FromResult(Queries.Count(q => q.UserId == userId));
    }

    public Task<bool> DeleteAllForUserAsync(Guid userId, CancellationToken ct = default)
    {
        int removed = Queries.RemoveAll(q => q.UserId == userId);
        return Task.FromResult(removed > 0);
    }
}

public sealed class FakeVacancyViewRepository : IVacancyViewRepository
{
    public List<VacancyViewDB> Views { get; } = [];
    public bool RecentViewExistsToReturn { get; set; }

    public Task AddAsync(VacancyViewDB entity, CancellationToken ct = default)
    {
        if (entity.Id == Guid.Empty)
        {
            entity.Id = Guid.NewGuid();
        }

        Views.Add(entity);
        return Task.CompletedTask;
    }

    public Task<bool> ExistsRecentAsync(Guid userId, Guid vacancyId, TimeSpan within, CancellationToken ct = default)
    {
        if (RecentViewExistsToReturn)
        {
            return Task.FromResult(true);
        }

        bool exists = Views.Any(v => v.UserId == userId && v.VacancyId == vacancyId);
        return Task.FromResult(exists);
    }

    public Task<IReadOnlyList<VacancyViewDB>> GetForUserAsync(Guid userId, CancellationToken ct = default)
    {
        IReadOnlyList<VacancyViewDB> items = Views
            .Where(v => v.UserId == userId)
            .OrderByDescending(v => v.ViewedAt)
            .ToList();
        return Task.FromResult(items);
    }

    public Task<HashSet<Guid>> GetViewedVacancyIdsAsync(IEnumerable<Guid> vacancyIds, Guid userId, CancellationToken ct = default)
    {
        HashSet<Guid> wanted = [.. vacancyIds];
        return Task.FromResult(Views.Where(v => v.UserId == userId && wanted.Contains(v.VacancyId)).Select(v => v.VacancyId).ToHashSet());
    }

    public Task<bool> DeleteForUserAsync(Guid userId, Guid vacancyId, CancellationToken ct = default)
    {
        int removed = Views.RemoveAll(v => v.UserId == userId && v.VacancyId == vacancyId);
        return Task.FromResult(removed > 0);
    }
}

public sealed class FakeUserRepository : IUserRepository
{
    public List<UserDB> Users { get; } = [];

    public Task<UserDB?> GetByEmailAsync(string normalizedEmail, CancellationToken ct = default)
    {
        UserDB? match = Users.FirstOrDefault(u => u.Email.Equals(normalizedEmail, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(match);
    }

    public Task<UserDB?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        UserDB? match = Users.FirstOrDefault(u => u.Id == id);
        return Task.FromResult(match);
    }

    public Task<UserDB> CreateAsync(UserDB entity, CancellationToken ct = default)
    {
        Users.Add(entity);
        return Task.FromResult(entity);
    }

    public Task UpdateAsync(UserDB entity, CancellationToken ct = default)
    {
        int index = Users.FindIndex(u => u.Id == entity.Id);
        if (index >= 0)
        {
            Users[index] = entity;
        }

        return Task.CompletedTask;
    }
}

/// <summary>Мінімальна підміна статистики для тестів експорту прогресу (FR-013).</summary>
public sealed class FakeUserStatsService : IUserStatsService
{
    public int GetStatsCalls { get; private set; }
    public UserStatsDto StatsToReturn { get; set; } = new();

    public Task<UserStatsDto> GetStatsAsync(Guid userId, CancellationToken ct = default)
    {
        GetStatsCalls++;
        return Task.FromResult(StatsToReturn);
    }

    public Task<UserStatsRecordResult> RecordSearchAsync(Guid userId, string query, CancellationToken ct = default) =>
        Task.FromResult(UserStatsRecordResult.Recorded);

    public Task<UserStatsRecordResult> RecordVacancyViewAsync(Guid userId, Guid vacancyId, CancellationToken ct = default) =>
        Task.FromResult(UserStatsRecordResult.Recorded);

    public Task<UserStatsRecordResult> UnmarkVacancyViewAsync(Guid userId, Guid vacancyId, CancellationToken ct = default) =>
        Task.FromResult(UserStatsRecordResult.Recorded);

    public Task<bool> ClearSearchHistoryAsync(Guid userId, CancellationToken ct = default) => Task.FromResult(true);
}
