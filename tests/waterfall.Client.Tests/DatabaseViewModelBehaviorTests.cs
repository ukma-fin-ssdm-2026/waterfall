using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Time.Testing;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.Common;
using Waterfall.Client.Models.Vacancies;
using Waterfall.Client.ViewModels;

namespace Waterfall.Client.Tests;

public sealed class DatabaseViewModelBehaviorTests : IDisposable
{
    private readonly FakeGateway _gateway = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));
    private readonly StrongReferenceMessenger _messenger = new();
    private readonly List<string> _tempFiles = [];

    public void Dispose()
    {
        foreach (string path in _tempFiles)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
            }
        }
    }

    private static VacancyDto CreateDto(Guid? id = null, JobSource source = JobSource.Dou, bool isViewed = false) => new()
    {
        Id = id ?? Guid.NewGuid(),
        Title = "Backend .NET Developer",
        Company = "TechUA",
        Description = "ASP.NET Core, C#",
        Category = ".NET",
        CategoryGroup = "Software Development",
        Location = "Київ",
        Source = source,
        Skills = ["C#"],
        IsActive = true,
        IsViewed = isViewed
    };

    private void SetupServer(params VacancyDto[] items)
    {
        _gateway.VacanciesQueryHandler = (_, _) => Task.FromResult(new PagedResult<VacancyDto>
        {
            Items = items,
            Page = 1,
            PageSize = Math.Max(1, items.Length),
            TotalCount = items.Length,
            HasNextPage = false
        });
    }

    [Fact]
    public async Task AuthStateLogout_ClearsCanTrackViewsHideViewedAndItemViewedFlags()
    {
        Guid vacancyId = Guid.NewGuid();
        SetupServer(CreateDto(vacancyId, isViewed: true));
        using DatabaseViewModel vm = new(_gateway, _messenger, _time);

        await vm.LoadDatabaseCommand.ExecuteAsync(null);
        VacancyItemViewModel item = Assert.Single(vm.Vacancies);
        Assert.True(vm.CanTrackViews);
        Assert.True(item.IsViewed);

        _messenger.Send(new UserAuthStateChangedMessage(false, null));

        Assert.False(vm.CanTrackViews);
        Assert.False(item.CanMarkViewed);
        Assert.False(item.IsViewed);

        vm.HideViewed = true;
        _messenger.Send(new UserAuthStateChangedMessage(false, null));
        Assert.False(vm.HideViewed);
    }

    [Fact]
    public async Task VacancyViewedMessage_WhenHideViewedEnabled_DismissesCardAndDecrementsFilteredCount()
    {
        Guid vacancyId = Guid.NewGuid();
        SetupServer(CreateDto(vacancyId));
        using DatabaseViewModel vm = new(_gateway, _messenger, _time);

        await vm.LoadDatabaseCommand.ExecuteAsync(null);
        vm.HideViewed = true;
        Assert.Single(vm.Vacancies);
        Assert.Equal(1, vm.FilteredCount);

        _messenger.Send(new VacancyViewedMessage(vacancyId, IsViewed: true, Explicit: true));

        for (int i = 0; i < 60 && vm.Vacancies.Count > 0; i++)
        {
            await Task.Delay(50);
        }

        Assert.Empty(vm.Vacancies);
        Assert.Equal(0, vm.FilteredCount);
    }

    [Fact]
    public async Task VacancyViewedMessage_WhenHideViewedDisabledDuringDismiss_KeepsCardAndClearsDismissingFlag()
    {
        Guid vacancyId = Guid.NewGuid();
        SetupServer(CreateDto(vacancyId));
        using DatabaseViewModel vm = new(_gateway, _messenger, _time);

        await vm.LoadDatabaseCommand.ExecuteAsync(null);
        vm.HideViewed = true;

        _messenger.Send(new VacancyViewedMessage(vacancyId, IsViewed: true, Explicit: true));
        Assert.True(vm.Vacancies[0].IsDismissing);

        vm.HideViewed = false;
        for (int i = 0; i < 60 && vm.Vacancies[0].IsDismissing; i++)
        {
            await Task.Delay(50);
        }

        Assert.Single(vm.Vacancies);
        Assert.False(vm.Vacancies[0].IsDismissing);
    }

    [Fact]
    public async Task SyncDatabase_WithoutSyncService_SetsInformationalBanner()
    {
        using DatabaseViewModel vm = new(_gateway, _messenger, _time);

        await vm.SyncDatabaseCommand.ExecuteAsync(null);

        Assert.Equal("Сервіс синхронізації не підключено.", vm.StatusBannerText);
    }

    [Fact]
    public async Task SyncDatabase_WhenSyncFails_SetsOfflineModeAndErrorBanner()
    {
        StubSyncService syncService = new(new VacancySyncResult { Succeeded = false, ErrorMessage = "timeout" });
        using DatabaseViewModel vm = new(_gateway, _messenger, _time, syncService: syncService);

        await vm.SyncDatabaseCommand.ExecuteAsync(null);

        Assert.True(vm.IsOfflineMode);
        Assert.Equal("Офлайн (локальна БД)", vm.ConnectionBadgeText);
        Assert.Equal("Помилка синхронізації: timeout", vm.StatusBannerText);
    }

    [Fact]
    public async Task ImportDatabaseFromAsync_MissingOrEmptyFile_SetsStatusBanner()
    {
        using DatabaseViewModel vm = new(_gateway, _messenger, _time);
        string missingPath = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.json");

        await vm.ImportDatabaseFromAsync(missingPath);
        Assert.StartsWith("Файл не знайдено", vm.StatusBannerText, StringComparison.Ordinal);

        string emptyPath = Path.Combine(Path.GetTempPath(), $"empty-{Guid.NewGuid():N}.json");
        _tempFiles.Add(emptyPath);
        await File.WriteAllTextAsync(emptyPath, "[]");

        await vm.ImportDatabaseFromAsync(emptyPath);
        Assert.Equal("Файл імпорту порожній.", vm.StatusBannerText);
    }

    [Fact]
    public async Task SourceChipAndFilterLabels_ReflectLoadedVacanciesAndSelection()
    {
        SetupServer(
            CreateDto(source: JobSource.Dou),
            CreateDto(source: JobSource.WorkUa),
            CreateDto(source: JobSource.Djinni),
            CreateDto(source: JobSource.RobotaUa));
        using DatabaseViewModel vm = new(_gateway, _messenger, _time);

        await vm.LoadDatabaseCommand.ExecuteAsync(null);

        Assert.Equal("Онлайн (БД сервера)", vm.ConnectionBadgeText);
        Assert.Equal("DOU (1)", vm.DouFilterLabel);
        Assert.Equal("Work.ua (1)", vm.WorkUaFilterLabel);
        Assert.Equal("Djinni (1)", vm.DjinniFilterLabel);
        Assert.Equal("Robota.ua (1)", vm.RobotaUaFilterLabel);
        Assert.Equal("Сайти (4)", vm.SourcesChipText);

        vm.IncludeDou = false;
        Assert.Equal("Сайти (3)", vm.SourcesChipText);
    }

    private sealed class StubSyncService(VacancySyncResult result) : IVacancySyncService
    {
        public bool IsSyncing => false;

        public bool? ClientVacanciesAccepted => null;

        public Task<VacancySyncResult> SyncWithServerAsync(bool fullSync = false, CancellationToken ct = default) =>
            Task.FromResult(result);
    }
}
