// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Repository.Entities;
using Waterfall.Services.Models.Profile;

namespace Waterfall.Services.Tests;

/// <summary>Тести експорту/імпорту прогресу користувача (FR-013) на рівні сервісу.</summary>
public sealed class UserProgressServiceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly Guid _userId = Guid.NewGuid();
    private readonly FakeSavedVacancyRepository _saved = new();
    private readonly FakeSearchQueryRepository _searches = new();
    private readonly FakeVacancyViewRepository _views = new();
    private readonly FakeVacancyRepository _vacancies = new();
    private readonly FakeUserStatsService _stats = new();
    private readonly UserProgressService _service;

    public UserProgressServiceTests()
    {
        _service = new UserProgressService(
            _saved, _searches, _views, _vacancies, _stats, new FakeLogger<UserProgressService>());
    }

    private VacancyDB AddVacancy(string title = "Backend Engineer")
    {
        VacancyDB vacancy = new()
        {
            Id = Guid.NewGuid(),
            ExternalId = Guid.NewGuid().ToString("N"),
            Title = title,
            Company = "Waterfall",
            Description = "ASP.NET Core",
            Category = "Backend",
            Location = "Kyiv",
            Currency = "USD",
            Source = "Djinni",
            SourceUrl = $"https://example.com/{Guid.NewGuid():N}",
            PublishedAt = T0,
            FirstSeenAt = T0,
            LastSeenAt = T0,
            IsActive = true
        };
        _vacancies.Vacancies.Add(vacancy);
        return vacancy;
    }

    private static UserProgressBackupDto Backup(Guid vacancyId) => new()
    {
        ExportedAt = T0,
        SavedVacancies = [new SavedVacancyBackupDto { VacancyId = vacancyId, Notes = "  Подати CV  ", SavedAt = T0 }],
        Searches = [new SearchQueryBackupDto { QueryText = "  Python  ", SearchedAt = T0 }],
        Views = [new VacancyViewBackupDto { VacancyId = vacancyId, ViewedAt = T0 }]
    };

    [Fact]
    public async Task Export_IncludesSavedVacanciesSearchesViewsAndStats()
    {
        VacancyDB vacancy = AddVacancy();
        _saved.SavedVacancies.Add(new SavedVacancyDB { UserId = _userId, VacancyId = vacancy.Id, Notes = "Note", SavedAt = T0 });
        _searches.Queries.Add(new SearchQueryDB { UserId = _userId, QueryText = "C#", SearchedAt = T0 });
        _views.Views.Add(new VacancyViewDB { UserId = _userId, VacancyId = vacancy.Id, ViewedAt = T0 });
        Guid otherUser = Guid.NewGuid();
        _searches.Queries.Add(new SearchQueryDB { UserId = otherUser, QueryText = "CHINESE", SearchedAt = T0 });

        UserProgressBackupDto backup = await _service.ExportAsync(_userId);

        Assert.Equal(UserProgressBackupDto.CurrentVersion, backup.Version);
        Assert.Equal("Note", Assert.Single(backup.SavedVacancies).Notes);
        Assert.Equal("C#", Assert.Single(backup.Searches).QueryText); // чужий запит не потрапив
        Assert.Equal(vacancy.Id, Assert.Single(backup.Views).VacancyId);
        Assert.Same(_stats.StatsToReturn, backup.Stats);
        Assert.Equal(1, _stats.GetStatsCalls);
    }

    [Fact]
    public async Task Import_RestoresData_AndSecondImportSkipsDuplicates()
    {
        VacancyDB vacancy = AddVacancy();
        UserProgressBackupDto backup = Backup(vacancy.Id);

        ImportProgressResultDto first = await _service.ImportAsync(_userId, backup);
        ImportProgressResultDto second = await _service.ImportAsync(_userId, backup);

        Assert.Equal((1, 1, 1), (first.SavedImported, first.SearchesImported, first.ViewsImported));
        Assert.Equal(3, first.TotalImported);
        Assert.Equal((0, 0, 0), (second.SavedImported, second.SearchesImported, second.ViewsImported));
        Assert.Equal((1, 1, 1), (second.SavedSkipped, second.SearchesSkipped, second.ViewsSkipped));
        Assert.Single(_saved.SavedVacancies);
        Assert.Single(_searches.Queries);
        Assert.Single(_views.Views);
        Assert.Equal("Подати CV", _saved.SavedVacancies[0].Notes);
        Assert.Equal("Python", _searches.Queries[0].QueryText);
    }

    [Fact]
    public async Task Import_SkipsUnknownVacanciesAndTooLongNotes()
    {
        ImportProgressResultDto result = await _service.ImportAsync(_userId, new UserProgressBackupDto
        {
            SavedVacancies =
            [
                new SavedVacancyBackupDto { VacancyId = Guid.NewGuid() },
                new SavedVacancyBackupDto { VacancyId = AddVacancy().Id, Notes = new string('x', 501) }
            ],
            Views = [new VacancyViewBackupDto { VacancyId = Guid.NewGuid() }]
        });

        Assert.Equal(0, result.SavedImported);
        Assert.Equal(2, result.SavedSkipped);
        Assert.Equal(0, result.ViewsImported);
        Assert.Empty(_saved.SavedVacancies);
        Assert.Empty(_views.Views);
    }

    [Fact]
    public async Task Import_RejectsUnknownVersionAndOversizedBackup()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.ImportAsync(_userId, new UserProgressBackupDto { Version = 99 }));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.ImportAsync(_userId, new UserProgressBackupDto
        {
            SavedVacancies = Enumerable.Range(0, 501)
                .Select(_ => new SavedVacancyBackupDto { VacancyId = Guid.NewGuid() }).ToList()
        }));
        Assert.Empty(_saved.SavedVacancies);
    }

    [Fact]
    public async Task Import_DoesNotTouchOtherUsersData()
    {
        VacancyDB vacancy = AddVacancy();
        Guid otherUser = Guid.NewGuid();
        SavedVacancyDB foreign = new() { UserId = otherUser, VacancyId = vacancy.Id, Notes = "Foreign" };
        _saved.SavedVacancies.Add(foreign);
        _searches.Queries.Add(new SearchQueryDB { UserId = otherUser, QueryText = "Java", SearchedAt = T0 });

        await _service.ImportAsync(_userId, Backup(vacancy.Id));

        Assert.Equal(2, _saved.SavedVacancies.Count);
        Assert.Contains(_saved.SavedVacancies, s => s.UserId == otherUser && s.Notes == "Foreign");
        Assert.Contains(_saved.SavedVacancies, s => s.UserId == _userId);
        Assert.All(_searches.Queries, q => Assert.True(q.UserId == otherUser || q.QueryText == "Python"));
    }
}
