// AI: модульні тести бізнес-сервісу вакансій (VacancyService, REL-001, PERF-001, Lab 06); перевірено: запуск dotnet test, самоперевірка автора (Денис Сидоренко, §8)

using Microsoft.Extensions.Options;
using Waterfall.Repository.Entities;
using Waterfall.Services.Configuration;
using Waterfall.Services.Models.Common;
using Waterfall.Services.Models.Vacancies;

namespace Waterfall.Services.Tests;

/// <summary>
/// Модульні тести для VacancyService:
/// - Патерн Cache-Aside (PERF-001)
/// - Режим Stale-Cache при збої БД (REL-001)
/// - Ізоляція персонального стану IsSaved між користувачами
/// - CRUD операції та мапінг контрактів
/// </summary>
public sealed class VacancyServiceTests
{
    private readonly FakeVacancyRepository _vacancyRepo = new();
    private readonly FakeSavedVacancyRepository _savedRepo = new();
    private readonly FakeVacancyCacheService _cacheService = new();
    private readonly FakeLogger<VacancyService> _logger = new();
    private readonly VacancyService _service;

    public VacancyServiceTests()
    {
        _service = new VacancyService(_vacancyRepo, _savedRepo, _cacheService, _logger);
    }

    private static VacancyDB CreateEntity(
        string title = "Backend Engineer",
        string source = "Djinni",
        string? skillsJson = "[\"C#\", \".NET\"]")
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new VacancyDB
        {
            Id = Guid.NewGuid(),
            ExternalId = "ext-1",
            Title = title,
            Company = "TechCo",
            Description = "Great team",
            Category = "Backend",
            Location = "Kyiv",
            SalaryMin = 2500,
            SalaryMax = 4000,
            Currency = "USD",
            Source = source,
            SourceUrl = "https://example.com/job/1",
            SkillsJson = skillsJson ?? "[]",
            PublishedAt = now,
            FirstSeenAt = now,
            LastSeenAt = now,
            IsActive = true
        };
    }

    [Fact]
    public async Task GetAllAsync_AnonymousUser_OnCacheHit_ReturnsCachedWithoutRepoCall()
    {
        // Arrange
        VacancyFilterParameters filter = new() { Page = 1, PageSize = 10 };
        VacancyDto cachedDto = new()
        {
            Id = Guid.NewGuid(),
            Title = "Cached Vacancy",
            Company = "CacheCorp",
            Description = "From cache",
            Category = ".NET",
            Location = "Kyiv",
            Currency = "USD",
            PublishedAt = DateTimeOffset.UtcNow,
            IsActive = true
        };
        PagedResult<VacancyDto> cachedResult = new()
        {
            Items = [cachedDto],
            TotalCount = 1,
            Page = 1,
            PageSize = 10
        };

        await _cacheService.SetPagedVacanciesAsync(filter, cachedResult);

        // Act
        PagedResult<VacancyDto> result = await _service.GetAllAsync(filter, userId: null);

        // Assert
        Assert.Single(result.Items);
        Assert.Equal("Cached Vacancy", result.Items[0].Title);
        Assert.Empty(_vacancyRepo.GetAllSearchCalls); // Repository was never queried
    }

    [Fact]
    public async Task GetAllAsync_AnonymousUser_OnCacheMiss_QueriesRepoAndStoresInCache()
    {
        // Arrange
        VacancyFilterParameters filter = new() { Page = 1, PageSize = 10, Search = "Engineer" };
        VacancyDB entity = CreateEntity("Software Engineer");
        _vacancyRepo.Vacancies.Add(entity);

        // Act
        PagedResult<VacancyDto> result = await _service.GetAllAsync(filter, userId: null);

        // Assert
        Assert.Single(result.Items);
        Assert.Equal("Software Engineer", result.Items[0].Title);
        Assert.False(result.Items[0].IsSaved);

        // Verify result was stored in cache
        PagedResult<VacancyDto>? cached = await _cacheService.GetPagedVacanciesAsync(filter);
        Assert.NotNull(cached);
        Assert.Single(cached.Items);
        Assert.Equal(entity.Id, cached.Items[0].Id);
    }

    [Fact]
    public async Task GetAllAsync_AuthenticatedUser_BypassesCacheAndEnrichesIsSavedFlags()
    {
        // Arrange
        Guid userId = Guid.NewGuid();
        VacancyFilterParameters filter = new() { Page = 1, PageSize = 10 };

        VacancyDB vac1 = CreateEntity("Vacancy 1");
        VacancyDB vac2 = CreateEntity("Vacancy 2");
        _vacancyRepo.Vacancies.AddRange(vac1, vac2);

        // User has saved vac1
        _savedRepo.SavedVacancies.Add(new SavedVacancyDB
        {
            UserId = userId,
            VacancyId = vac1.Id
        });

        // Act
        PagedResult<VacancyDto> result = await _service.GetAllAsync(filter, userId: userId);

        // Assert
        Assert.Equal(2, result.Items.Count);

        VacancyDto? item1 = result.Items.FirstOrDefault(i => i.Id == vac1.Id);
        VacancyDto? item2 = result.Items.FirstOrDefault(i => i.Id == vac2.Id);

        Assert.NotNull(item1);
        Assert.True(item1.IsSaved);

        Assert.NotNull(item2);
        Assert.False(item2.IsSaved);

        // Cache must NOT be populated with authenticated personal flags
        Assert.Empty(_cacheService.PagedCache);
    }

    [Fact]
    public async Task GetAllAsync_DatabaseFailure_ReturnsStaleCatalogIfAvailable()
    {
        // Arrange
        VacancyFilterParameters filter = new() { Page = 1, PageSize = 10 };
        _vacancyRepo.ShouldThrowOnGetAll = true;

        PagedResult<VacancyDto> stale = new()
        {
            Items = [new VacancyDto { Id = Guid.NewGuid(), Title = "Stale Fallback Vacancy", Company = "StaleCo", Description = "Desc", Category = "IT", Location = "UA", Currency = "USD", PublishedAt = DateTimeOffset.UtcNow }],
            TotalCount = 1,
            Page = 1,
            PageSize = 10
        };
        DateTimeOffset refreshedAt = DateTimeOffset.UtcNow.AddHours(-2);
        _cacheService.StaleCatalogToReturn = stale;
        _cacheService.LastCatalogRefreshedAt = refreshedAt;

        // Act
        PagedResult<VacancyDto> result = await _service.GetAllAsync(filter, userId: null);

        // Assert - REL-001 resilience fallback
        Assert.NotNull(result);
        Assert.Single(result.Items);
        Assert.Equal("Stale Fallback Vacancy", result.Items[0].Title);
        Assert.True(result.IsStaleCache);
        Assert.Equal(refreshedAt, result.LastRefreshedAt);
        Assert.False(stale.IsStaleCache); // знімок у кеші не мутуємо
        Assert.Contains(_logger.Logs, l => l.Contains("Stale-Cache"));
    }

    [Fact]
    public async Task GetAllAsync_FreshDatabaseResult_IsNotMarkedAsStale()
    {
        // Arrange
        _vacancyRepo.Vacancies.Add(CreateEntity());
        VacancyFilterParameters filter = new() { Page = 1, PageSize = 10 };

        // Act
        PagedResult<VacancyDto> result = await _service.GetAllAsync(filter, userId: null);

        // Assert
        Assert.False(result.IsStaleCache);
        Assert.Null(result.LastRefreshedAt);
    }

    [Fact]
    public async Task GetAllAsync_DatabaseFailure_RethrowsIfStaleCatalogUnavailable()
    {
        // Arrange
        VacancyFilterParameters filter = new() { Page = 1, PageSize = 10 };
        _vacancyRepo.ShouldThrowOnGetAll = true;
        _cacheService.StaleCatalogToReturn = null;

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.GetAllAsync(filter, userId: null));
    }

    [Fact]
    public async Task GetAllAsync_SourceFilter_TranslatesEnumCorrectly()
    {
        // Arrange
        VacancyFilterParameters filterWithDjinni = new() { Source = JobSource.Djinni };
        VacancyFilterParameters filterWithUnknown = new() { Source = JobSource.Unknown };

        // Act
        await _service.GetAllAsync(filterWithDjinni);
        await _service.GetAllAsync(filterWithUnknown);

        // Assert - verify Djinni passes string "Djinni" to repo, but Unknown translates to null (no filter)
        Assert.Equal(2, _vacancyRepo.GetAllSourceCalls.Count);
        Assert.Equal("Djinni", _vacancyRepo.GetAllSourceCalls[0]);
        Assert.Null(_vacancyRepo.GetAllSourceCalls[1]);
    }

    [Fact]
    public async Task GetByIdAsync_AnonymousUser_ReturnsCachedOrQueriesRepo()
    {
        // Arrange
        Guid id = Guid.NewGuid();
        VacancyDB entity = CreateEntity("Details Engineer");
        entity.Id = id;
        _vacancyRepo.Vacancies.Add(entity);

        // Act 1: Miss queries repo and caches
        VacancyDto? result1 = await _service.GetByIdAsync(id, userId: null);

        Assert.NotNull(result1);
        Assert.Equal("Details Engineer", result1.Title);
        Assert.False(result1.IsSaved);

        // Verify stored in detail cache
        VacancyDto? cached = await _cacheService.GetVacancyByIdAsync(id);
        Assert.NotNull(cached);

        // Act 2: Hit returns from cache even if deleted from repo
        _vacancyRepo.Vacancies.Clear();
        VacancyDto? result2 = await _service.GetByIdAsync(id, userId: null);
        Assert.NotNull(result2);
        Assert.Equal("Details Engineer", result2.Title);
    }

    [Fact]
    public async Task GetByIdAsync_AuthenticatedUser_ChecksExistsAndDoesNotCache()
    {
        // Arrange
        Guid userId = Guid.NewGuid();
        Guid id = Guid.NewGuid();
        VacancyDB entity = CreateEntity("Saved Detail");
        entity.Id = id;
        _vacancyRepo.Vacancies.Add(entity);

        _savedRepo.SavedVacancies.Add(new SavedVacancyDB
        {
            UserId = userId,
            VacancyId = id
        });

        // Act
        VacancyDto? result = await _service.GetByIdAsync(id, userId: userId);

        // Assert
        Assert.NotNull(result);
        Assert.True(result.IsSaved);
        Assert.Empty(_cacheService.DetailCache); // Must not cache personal DTO
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("   ", 0)]
    [InlineData("invalid json {[", 0)]
    [InlineData("[\"C#\", \"Azure\"]", 2)]
    public void MapToDto_HandlesSkillsJsonRobustly(string? json, int expectedCount)
    {
        // Arrange
        VacancyDB entity = CreateEntity("Skill Test", skillsJson: json);

        // Act
        VacancyDto dto = VacancyService.MapToDto(entity);

        // Assert
        Assert.NotNull(dto.Skills);
        Assert.Equal(expectedCount, dto.Skills.Count);
    }

    // AI: перевірка передачі нормалізованих фільтрів у репозиторій; перевірено: падає, якщо повернути null-заглушки
    [Fact]
    public async Task GetAllAsync_PassesNormalizedFiltersToRepository()
    {
        // Arrange
        VacancyFilterParameters filter = new()
        {
            Search = "бухгалтер",
            Location = "Київ",
            WorkFormat = WorkFormat.Remote,
            MaxExperienceMonths = 24,
            CategoryGroup = "Finance",
            Skills = ["1С", "Excel"],
            SortBy = "title",
            SortOrder = "asc"
        };

        // Act
        await _service.GetAllAsync(filter);

        // Assert
        Assert.Equal("Київ", Assert.Single(_vacancyRepo.GetAllLocationCalls));
        Assert.Equal(WorkFormat.Remote, Assert.Single(_vacancyRepo.GetAllWorkFormatCalls));
        Assert.Equal(24, Assert.Single(_vacancyRepo.GetAllMaxExperienceCalls));
        Assert.Equal("Finance", Assert.Single(_vacancyRepo.GetAllCategoryGroupCalls));
        Assert.Equal(["1С", "Excel"], Assert.Single(_vacancyRepo.GetAllSkillsCalls));
    }

    [Fact]
    public void MapToDto_ExposesNormalizedAttributes()
    {
        // Arrange
        VacancyDB entity = CreateEntity("Data Analyst");
        entity.CategoryGroup = "Data";
        entity.WorkFormat = WorkFormat.Hybrid;
        entity.ExperienceMonths = 36;

        // Act
        VacancyDto dto = VacancyService.MapToDto(entity);

        // Assert
        Assert.Equal("Data", dto.CategoryGroup);
        Assert.Equal(WorkFormat.Hybrid, dto.WorkFormat);
        Assert.Equal(36, dto.ExperienceMonths);
    }

    [Theory]
    [InlineData("Djinni", JobSource.Djinni)]
    [InlineData("WorkUa", JobSource.WorkUa)]
    [InlineData("RobotaUa", JobSource.RobotaUa)]
    [InlineData("DOU", JobSource.Dou)]
    [InlineData("NonExistentPortal", JobSource.Unknown)]
    public void MapToDto_ParsesJobSourceCorrectly(string source, JobSource expectedSource)
    {
        // Arrange
        VacancyDB entity = CreateEntity(source: source);

        // Act
        VacancyDto dto = VacancyService.MapToDto(entity);

        // Assert
        Assert.Equal(expectedSource, dto.Source);
    }

    [Fact]
    public void ParseSkills_ReturnsEmpty_WhenJsonIsCorruptedOrInvalid()
    {
        // Act
        IReadOnlyList<string> resultNull = VacancyService.ParseSkills(null);
        IReadOnlyList<string> resultEmpty = VacancyService.ParseSkills("");
        IReadOnlyList<string> resultCorrupt = VacancyService.ParseSkills("{ not a valid json list }");
        IReadOnlyList<string> resultValid = VacancyService.ParseSkills("[\"C#\", \".NET\"]");

        // Assert
        Assert.Empty(resultNull);
        Assert.Empty(resultEmpty);
        Assert.Empty(resultCorrupt);
        Assert.Equal(2, resultValid.Count);
        Assert.Contains("C#", resultValid);
        Assert.Contains(".NET", resultValid);
    }

    [Fact]
    public async Task SyncVacanciesAsync_SanitizesMergesInvalidatesCacheAndReturnsServerData()
    {
        VacancyService acceptingService = new(_vacancyRepo, _savedRepo, _cacheService, _logger,
            syncOptions: Options.Create(new VacancySyncOptions { AcceptClientVacancies = true }));
        VacancyDB serverExisting = CreateEntity("Server Collected Job", source: "Dou");
        serverExisting.ExternalId = "dou-1";
        serverExisting.LastSeenAt = DateTimeOffset.UtcNow;
        _vacancyRepo.Vacancies.Add(serverExisting);

        VacancySyncRequestDto request = new()
        {
            FullSync = true,
            ClientVacancies =
            [
                new VacancySyncItemDto
                {
                    Id = Guid.NewGuid(),
                    ExternalId = "dj-offline-1",
                    Title = "  Offline Collected Developer  ",
                    Company = "OfflineCorp",
                    Description = "Built offline",
                    Category = "Python",
                    Location = "Львів",
                    Currency = "usd",
                    Source = JobSource.Djinni,
                    SourceUrl = "https://djinni.co/jobs/offline-1/",
                    Skills = ["Python", "SQL", "python"]
                },
                // Невалідний запис (назва < 2 символів) має бути відкинутий
                new VacancySyncItemDto { Title = "X" }
            ]
        };

        VacancySyncResponseDto response = await acceptingService.SyncVacanciesAsync(request);

        Assert.True(response.ClientVacanciesAccepted);
        Assert.Equal(1, response.ReceivedFromClient);
        Assert.Equal(1, response.CreatedOnServer);
        Assert.Equal(2, response.TotalServerVacancies);
        Assert.Equal(2, response.ServerVacancies.Count);
        Assert.Equal(1, _cacheService.InvalidateCatalogCallCount);
    }

    [Fact]
    public async Task SyncVacanciesAsync_ByDefault_IgnoresClientVacanciesButReturnsServerData()
    {
        // Без налаштування VacancySync:AcceptClientVacancies у спільну базу пише лише серверний парсер
        VacancyDB serverExisting = CreateEntity("Server Collected Job", source: "Dou");
        serverExisting.ExternalId = "dou-1";
        serverExisting.LastSeenAt = DateTimeOffset.UtcNow;
        _vacancyRepo.Vacancies.Add(serverExisting);

        VacancySyncRequestDto request = new()
        {
            FullSync = true,
            ClientVacancies =
            [
                new VacancySyncItemDto
                {
                    ExternalId = "dj-offline-1",
                    Title = "Offline Collected Developer",
                    Source = JobSource.Djinni,
                    SourceUrl = "https://djinni.co/jobs/offline-1/"
                },
                // Спроба переписати серверну вакансію «новішою» датою теж ігнорується
                new VacancySyncItemDto
                {
                    Id = serverExisting.Id,
                    ExternalId = "dou-1",
                    Title = "Підроблена назва",
                    Source = JobSource.Dou,
                    LastSeenAt = DateTimeOffset.UtcNow.AddYears(70),
                    IsActive = false
                }
            ]
        };

        VacancySyncResponseDto response = await _service.SyncVacanciesAsync(request);

        Assert.False(response.ClientVacanciesAccepted);
        Assert.Equal(0, response.ReceivedFromClient);
        Assert.Equal(0, response.CreatedOnServer);
        Assert.Equal(0, response.UpdatedOnServer);
        Assert.Equal(1, response.TotalServerVacancies);
        VacancySyncItemDto returned = Assert.Single(response.ServerVacancies);
        Assert.Equal("Server Collected Job", returned.Title);
        Assert.True(serverExisting.IsActive);
        Assert.Single(_vacancyRepo.Vacancies);
        Assert.Equal(0, _cacheService.InvalidateCatalogCallCount);
    }

    [Fact]
    public async Task SyncVacanciesAsync_With500ClientVacancies_ProcessesAll500WithoutTruncation()
    {
        VacancyService acceptingService = new(_vacancyRepo, _savedRepo, _cacheService, _logger,
            syncOptions: Options.Create(new VacancySyncOptions { AcceptClientVacancies = true }));
        List<VacancySyncItemDto> items = Enumerable.Range(1, 500)
            .Select(i => new VacancySyncItemDto
            {
                Id = Guid.NewGuid(),
                ExternalId = $"ext-{i}",
                Title = $"Developer {i}",
                Company = "TechCo",
                Source = JobSource.Dou,
                SourceUrl = $"https://jobs.dou.ua/vacancies/{i}/"
            })
            .ToList();
        VacancySyncRequestDto request = new() { ClientVacancies = items, FullSync = true };

        VacancySyncResponseDto response = await acceptingService.SyncVacanciesAsync(request, CancellationToken.None);

        Assert.Equal(500, response.ReceivedFromClient);
        Assert.Equal(500, response.CreatedOnServer);
        Assert.Equal(500, response.TotalServerVacancies);
        Assert.Equal(500, _vacancyRepo.Vacancies.Count);
    }

    [Fact]
    public async Task SyncVacanciesAsync_With501ClientVacancies_ThrowsArgumentOutOfRangeWithoutTruncating()
    {
        VacancyService acceptingService = new(_vacancyRepo, _savedRepo, _cacheService, _logger,
            syncOptions: Options.Create(new VacancySyncOptions { AcceptClientVacancies = true }));
        List<VacancySyncItemDto> items = Enumerable.Range(1, 501)
            .Select(i => new VacancySyncItemDto
            {
                Id = Guid.NewGuid(),
                ExternalId = $"ext-{i}",
                Title = $"Developer {i}",
                Company = "TechCo",
                Source = JobSource.Dou,
                SourceUrl = $"https://jobs.dou.ua/vacancies/{i}/"
            })
            .ToList();
        VacancySyncRequestDto request = new() { ClientVacancies = items, FullSync = true };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => acceptingService.SyncVacanciesAsync(request, CancellationToken.None));

        Assert.Empty(_vacancyRepo.Vacancies);
        Assert.Equal(0, _cacheService.InvalidateCatalogCallCount);
    }

    [Fact]
    public async Task SyncVacanciesAsync_TruncatesOverlongSourceUrlTo450Chars()
    {
        VacancyService acceptingService = new(_vacancyRepo, _savedRepo, _cacheService, _logger,
            syncOptions: Options.Create(new VacancySyncOptions { AcceptClientVacancies = true }));
        string overlongUrl = "https://djinni.co/jobs/" + new string('x', 500);

        VacancySyncRequestDto request = new()
        {
            FullSync = true,
            ClientVacancies =
            [
                new VacancySyncItemDto
                {
                    Id = Guid.NewGuid(),
                    ExternalId = "dj-long-url",
                    Title = "Long URL Vacancy",
                    Source = JobSource.Djinni,
                    SourceUrl = overlongUrl
                }
            ]
        };

        await acceptingService.SyncVacanciesAsync(request);

        VacancyDB stored = Assert.Single(_vacancyRepo.Vacancies);
        Assert.Equal(450, stored.SourceUrl.Length);
        Assert.Equal(overlongUrl[..450], stored.SourceUrl);
    }
}
