// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: тест скасованого застарілого завантаження (Lab 06); перевірено: dotnet test, звіт покриття.

using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Data.Sqlite;
using Waterfall.Client.Entities;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.SavedVacancies;
using Waterfall.Client.Models.Vacancies;
using Waterfall.Client.Services;
using Waterfall.Client.ViewModels;

namespace Waterfall.Client.Tests;

public class FavoritesViewModelTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeGateway _gateway = new();
    private readonly StrongReferenceMessenger _messenger = new();
    private readonly FavoritesViewModel _vm;

    public FavoritesViewModelTests()
    {
        _vm = new FavoritesViewModel(_gateway, _messenger);
    }

    private static SavedVacancyDto Saved(string title, int minutesAfterT0, bool nestedIsSaved = false) => new()
    {
        Id = Guid.NewGuid(),
        SavedAt = T0.AddMinutes(minutesAfterT0),
        Vacancy = new VacancyDto { Id = Guid.NewGuid(), Title = title, IsSaved = nestedIsSaved }
    };

    [Fact]
    public async Task Load_ShowsNewestFirst_AllMarkedSaved_SkipsEntriesWithoutVacancy()
    {
        _gateway.Saved = () => [Saved("old", 0), Saved("new", 10), new SavedVacancyDto { Vacancy = null }];

        await _vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(["new", "old"], _vm.Vacancies.Select(v => v.Title));
        Assert.All(_vm.Vacancies, v => Assert.True(v.IsSaved));
        Assert.Equal("Збережено вакансій: 2", _vm.TotalText);
        Assert.True(_vm.ShowTotal);
        Assert.False(_vm.IsEmpty);
    }

    [Fact]
    public async Task EveryLoad_RefetchesFromServer()
    {
        _gateway.Saved = () => [Saved("A", 0)];
        await _vm.LoadCommand.ExecuteAsync(null);

        _gateway.Saved = () => [Saved("A", 0), Saved("B", 5)];
        await _vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(2, _gateway.SavedCalls);
        Assert.Equal(["B", "A"], _vm.Vacancies.Select(v => v.Title));
    }

    [Fact]
    public async Task UnsavingCard_AnimatesDismissAndRemovesIt_LastOneLeavesEmptyState()
    {
        _gateway.Saved = () => [Saved("A", 0)];
        await _vm.LoadCommand.ExecuteAsync(null);

        await _vm.Vacancies[0].ToggleSaveCommand.ExecuteAsync(null);
        Assert.True(_vm.Vacancies[0].IsDismissing);

        for (int i = 0; i < 60 && _vm.Vacancies.Count > 0; i++)
        {
            await Task.Delay(50);
        }

        Assert.Empty(_vm.Vacancies);
        Assert.True(_vm.IsEmpty);
        Assert.False(_vm.ShowTotal);
    }

    [Fact]
    public async Task UnsaveFromCatalog_RemovesMatchingItem_SaveIsIgnoredUntilNextLoad()
    {
        _gateway.Saved = () => [Saved("A", 0), Saved("B", 5)];
        await _vm.LoadCommand.ExecuteAsync(null);
        Guid a = _vm.Vacancies.Single(v => v.Title == "A").Id;

        _messenger.Send(new VacancySaveChangedMessage(a, IsSaved: false));
        _messenger.Send(new VacancySaveChangedMessage(Guid.NewGuid(), IsSaved: true));

        for (int i = 0; i < 60 && _vm.Vacancies.Count > 1; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(["B"], _vm.Vacancies.Select(v => v.Title));
        Assert.Equal("Збережено вакансій: 1", _vm.TotalText);
    }

    [Fact]
    public async Task ResavingCardDuringDismiss_CancelsDismissAndKeepsCard()
    {
        _gateway.Saved = () => [Saved("A", 0)];
        await _vm.LoadCommand.ExecuteAsync(null);
        Guid a = _vm.Vacancies[0].Id;

        _messenger.Send(new VacancySaveChangedMessage(a, IsSaved: false));
        Assert.True(_vm.Vacancies[0].IsDismissing);

        _messenger.Send(new VacancySaveChangedMessage(a, IsSaved: true));
        Assert.False(_vm.Vacancies[0].IsDismissing);

        await Task.Delay(400);

        VacancyItemViewModel card = Assert.Single(_vm.Vacancies);
        Assert.True(card.IsSaved);
        Assert.False(card.IsDismissing);
        Assert.Equal("Збережено вакансій: 1", _vm.TotalText);
    }

    [Fact]
    public async Task Failure_KeepsPreviousCards_ShowsBanner_RetryRecovers()
    {
        _gateway.Saved = () => [Saved("A", 0)];
        await _vm.LoadCommand.ExecuteAsync(null);

        _gateway.Saved = () => throw new ApiException(null, null, "Не вдалося з'єднатися з сервером.");
        await _vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Не вдалося з'єднатися з сервером.", _vm.ErrorMessage);
        Assert.Single(_vm.Vacancies);
        Assert.False(_vm.ShowTotal);
        Assert.False(_vm.IsLoading);

        _gateway.Saved = () => [];
        await _vm.LoadCommand.ExecuteAsync(null);

        Assert.False(_vm.HasError);
        Assert.True(_vm.IsEmpty);
    }

    [Fact]
    public async Task Refresh_ResetsRefreshingFlag()
    {
        _vm.IsRefreshing = true;

        await _vm.RefreshCommand.ExecuteAsync(null);

        Assert.False(_vm.IsRefreshing);
        Assert.True(_vm.HasLoaded);
    }

    [Fact]
    public async Task SupersededLoad_CancelledSilently_NewResultShown()
    {
        // Перше завантаження висить; повторне його витісняє: скасування — не помилка,
        // банер не з'являється, показуються дані новішого запиту, прапорець скинуто.
        _gateway.DeferSavedCalls = true;
        Task stale = _vm.LoadCommand.ExecuteAsync(null);
        await _gateway.WaitForSavedCallAsync(1);
        Assert.True(_vm.IsLoading);

        Task fresh = _vm.LoadCommand.ExecuteAsync(null);
        FakeGateway.SavedCall second = await _gateway.WaitForSavedCallAsync(2);
        Assert.True(_gateway.SavedPendingCalls[0].Ct.IsCancellationRequested);
        Assert.Null(_vm.ErrorMessage);

        second.Response.SetResult([Saved("B", 5)]);
        await Task.WhenAll(stale, fresh);

        Assert.Equal(["B"], _vm.Vacancies.Select(v => v.Title));
        Assert.False(_vm.HasError);
        Assert.False(_vm.IsLoading);
        Assert.True(_vm.ShowTotal);
    }

    [Fact]
    public async Task EnsureLoaded_SkipsWhenClean_ReloadsAfterSaveOrAuthChange()
    {
        _gateway.Saved = () => [Saved("A", 0)];
        await _vm.EnsureLoadedCommand.ExecuteAsync(null);
        await _vm.EnsureLoadedCommand.ExecuteAsync(null);
        Assert.Equal(1, _gateway.SavedCalls);

        _messenger.Send(new VacancySaveChangedMessage(Guid.NewGuid(), IsSaved: true));
        _gateway.Saved = () => [Saved("A", 0), Saved("B", 5)];
        await _vm.EnsureLoadedCommand.ExecuteAsync(null);
        Assert.Equal(2, _gateway.SavedCalls);
        Assert.Equal(["B", "A"], _vm.Vacancies.Select(v => v.Title));

        _messenger.Send(new UserAuthStateChangedMessage(true, "other@test.com"));
        await _vm.EnsureLoadedCommand.ExecuteAsync(null);
        Assert.Equal(3, _gateway.SavedCalls);
    }

    [Fact]
    public async Task EnsureLoaded_AfterProgressImport_ReloadsSavedVacancies()
    {
        _gateway.Saved = () => [Saved("A", 0)];
        await _vm.EnsureLoadedCommand.ExecuteAsync(null);
        await _vm.EnsureLoadedCommand.ExecuteAsync(null);
        Assert.Equal(1, _gateway.SavedCalls);

        _messenger.Send(new UserProgressImportedMessage(SavedImported: 1, SearchesImported: 0, ViewsImported: 0));
        _gateway.Saved = () => [Saved("A", 0), Saved("B", 5)];
        await _vm.EnsureLoadedCommand.ExecuteAsync(null);

        Assert.Equal(2, _gateway.SavedCalls);
        Assert.Equal(["B", "A"], _vm.Vacancies.Select(v => v.Title));
    }

    [Fact]
    public async Task EnsureLoaded_AfterImportWithNoSavedVacancies_SkipsReload()
    {
        _gateway.Saved = () => [Saved("A", 0)];
        await _vm.EnsureLoadedCommand.ExecuteAsync(null);

        _messenger.Send(new UserProgressImportedMessage(SavedImported: 0, SearchesImported: 2, ViewsImported: 1));
        await _vm.EnsureLoadedCommand.ExecuteAsync(null);

        Assert.Equal(1, _gateway.SavedCalls);
    }

    [Fact]
    public async Task Load_PropagatesNotesToVacancyCard()
    {
        _gateway.Saved = () =>
        [
            new SavedVacancyDto
            {
                Id = Guid.NewGuid(),
                SavedAt = T0,
                Notes = "  Цікавий проєкт з AI  ",
                Vacancy = new VacancyDto { Id = Guid.NewGuid(), Title = "ML Engineer" }
            }
        ];

        await _vm.LoadCommand.ExecuteAsync(null);

        VacancyItemViewModel card = Assert.Single(_vm.Vacancies);
        Assert.True(card.HasNotes);
        Assert.Equal("Нотатка: Цікавий проєкт з AI", card.NotesDisplay);
    }

    [Fact]
    public async Task EditingNote_MarksFavoritesDirty_AndReloadsUpdatedNote()
    {
        Guid vacancyId = Guid.NewGuid();
        _gateway.Saved = () =>
        [
            new SavedVacancyDto
            {
                Id = vacancyId,
                SavedAt = T0,
                Notes = "Old note",
                Vacancy = new VacancyDto { Id = vacancyId, Title = "ML Engineer", IsSaved = true }
            }
        ];

        await _vm.LoadCommand.ExecuteAsync(null);
        VacancyItemViewModel card = Assert.Single(_vm.Vacancies);
        await card.EditNotesCommand.ExecuteAsync("New note");

        _gateway.Saved = () =>
        [
            new SavedVacancyDto
            {
                Id = vacancyId,
                SavedAt = T0,
                Notes = "New note",
                Vacancy = new VacancyDto { Id = vacancyId, Title = "ML Engineer", IsSaved = true }
            }
        ];
        int callsBeforeReload = _gateway.SavedCalls;
        await _vm.EnsureLoadedCommand.ExecuteAsync(null);

        Assert.True(_gateway.SavedCalls > callsBeforeReload);
        Assert.Equal("Нотатка: New note", Assert.Single(_vm.Vacancies).NotesDisplay);
    }

    [Fact]
    public async Task Load_WithoutLocalStore_FallsBackToServer()
    {
        _gateway.Saved = () => [Saved("A", 0)];

        await _vm.LoadCommand.ExecuteAsync(null);

        Assert.Single(_vm.Vacancies);
        Assert.False(_vm.HasUnsyncedItems);
        Assert.Null(_vm.SyncHintText);
        Assert.Null(_vm.ErrorMessage);
        Assert.True(_vm.HasLoaded);
    }

    [Fact]
    public async Task Load_WithoutLocalStore_ServerError_ShowsMessage()
    {
        _gateway.Saved = () => throw new ApiException(null, null, "Немає інтернету");

        await _vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Немає інтернету", _vm.ErrorMessage);
        Assert.False(_vm.HasLoaded);
    }

    private static string NewTempDbPath() => Path.Combine(Path.GetTempPath(), $"wf-fav-{Guid.NewGuid():N}.db");

    private static void DeleteTempDb(string dbPath)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(dbPath))
        {
            File.Delete(dbPath);
        }
    }
    private static VacancyDto StoredDto(Guid id, string title) => new()
    {
        Id = id,
        Title = title,
        Company = "Acme",
        Category = ".NET",
        SourceUrl = $"https://djinni.co/jobs/{id:N}"
    };

    private (EfLocalSavedVacancyStore Store, EfLocalVacancyStore Vacancies, SavedFavoritesSyncService Sync, InMemoryTokenStore Tokens) LocalStack(
        string dbPath)
    {
        InMemoryTokenStore tokens = new();
        EfLocalSavedVacancyStore store = new(dbPath);
        EfLocalVacancyStore vacStore = new(dbPath);
        SavedFavoritesSyncService sync = new(_gateway, store, vacStore, tokens);
        return (store, vacStore, sync, tokens);
    }

    private sealed class StubFavoritesSync(string ownerKey) : ISavedFavoritesSyncService
    {
        public bool IsSyncing => false;

        public Task<string> ResolveOwnerKeyAsync(CancellationToken ct = default) => Task.FromResult(ownerKey);

        public Task<SavedFavoritesSyncResult> SyncAsync(CancellationToken ct = default) =>
            Task.FromResult(new SavedFavoritesSyncResult(true));

        public Task<SavedFavoritesSyncResult> RekeyAndSyncGuestAsync(string userOwnerKey, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task Load_LoggedInWithPending_ShowsNetworkHint()
    {
        string dbPath = NewTempDbPath();
        try
        {
            EfLocalSavedVacancyStore store = new(dbPath);
            EfLocalVacancyStore vacStore = new(dbPath);
            Guid id = Guid.NewGuid();
            await vacStore.SaveVacanciesAsync([StoredDto(id, "Work")], isSynced: true);
            await store.UpsertLocalSaveAsync("user-1", id, "нотатка");

            FavoritesViewModel vm = new(
                _gateway, _messenger, savedStore: store, favoritesSync: new StubFavoritesSync("user-1"), localVacancyStore: vacStore);
            await vm.LoadCommand.ExecuteAsync(null);

            Assert.True(vm.HasUnsyncedItems);
            Assert.Equal("Є несинхронізовані зміни — вони надішлються автоматично, коли з'явиться мережа.", vm.SyncHintText);
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }

    [Fact]
    public async Task Load_OfflineWithLocalStore_ShowsLocalEntriesWithPendingBadge()
    {
        string dbPath = NewTempDbPath();
        try
        {
            (EfLocalSavedVacancyStore store, EfLocalVacancyStore vacStore, SavedFavoritesSyncService sync, _) =
                LocalStack(dbPath);
            Guid firstId = Guid.NewGuid();
            Guid secondId = Guid.NewGuid();
            await vacStore.SaveVacanciesAsync([StoredDto(firstId, "Old"), StoredDto(secondId, "New")], isSynced: true);
            await store.UpsertLocalSaveAsync(ClientSavedVacancyDB.GuestOwnerKey, firstId, "нотатка", T0);
            await store.UpsertLocalSaveAsync(ClientSavedVacancyDB.GuestOwnerKey, secondId, null, T0.AddMinutes(5));
            _gateway.Saved = () => throw new ApiException(null, null, "Немає інтернету");

            FavoritesViewModel vm = new(_gateway, _messenger, savedStore: store, favoritesSync: sync, localVacancyStore: vacStore);
            await vm.LoadCommand.ExecuteAsync(null);

            Assert.Null(vm.ErrorMessage);
            Assert.True(vm.HasLoaded);
            Assert.Equal(["New", "Old"], vm.Vacancies.Select(v => v.Title));
            Assert.All(vm.Vacancies, v => Assert.True(v.IsSaved));
            Assert.True(vm.HasUnsyncedItems);
            Assert.Equal("Обране ще не синхронізовано із сервером. Увійдіть, щоб синхронізувати.", vm.SyncHintText);
            Assert.Equal("Нотатка: нотатка", vm.Vacancies.Single(v => v.Title == "Old").NotesDisplay);
            Assert.Equal(0, _gateway.SavedCalls);
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }

    [Fact]
    public async Task Load_LocalEmpty_Offline_ShowsEmptyWithoutError()
    {
        string dbPath = NewTempDbPath();
        try
        {
            (EfLocalSavedVacancyStore store, EfLocalVacancyStore vacStore, SavedFavoritesSyncService sync, _) =
                LocalStack(dbPath);
            _gateway.Saved = () => throw new ApiException(null, null, "Немає інтернету");

            FavoritesViewModel vm = new(_gateway, _messenger, savedStore: store, favoritesSync: sync, localVacancyStore: vacStore);
            await vm.LoadCommand.ExecuteAsync(null);

            Assert.Null(vm.ErrorMessage);
            Assert.True(vm.HasLoaded);
            Assert.True(vm.IsEmpty);
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }

    [Fact]
    public async Task FavoritesSyncedMessage_MarksDirtyAndReloadsOnOpen()
    {
        string dbPath = NewTempDbPath();
        try
        {
            (EfLocalSavedVacancyStore store, EfLocalVacancyStore vacStore, SavedFavoritesSyncService sync, _) =
                LocalStack(dbPath);
            Guid id = Guid.NewGuid();
            await vacStore.SaveVacanciesAsync([StoredDto(id, "Synced")], isSynced: true);
            await store.UpsertLocalSaveAsync(ClientSavedVacancyDB.GuestOwnerKey, id);
            await store.MarkSyncedAsync(ClientSavedVacancyDB.GuestOwnerKey, [id]);

            FavoritesViewModel vm = new(_gateway, _messenger, savedStore: store, favoritesSync: sync, localVacancyStore: vacStore);
            await vm.LoadCommand.ExecuteAsync(null);
            Assert.Single(vm.Vacancies);
            Assert.False(vm.HasUnsyncedItems);
            Assert.Null(vm.SyncHintText);

            Guid freshId = Guid.NewGuid();
            await vacStore.SaveVacanciesAsync([StoredDto(freshId, "Fresh")], isSynced: true);
            await store.UpsertLocalSaveAsync(ClientSavedVacancyDB.GuestOwnerKey, freshId);
            _messenger.Send(new FavoritesSyncedMessage());
            await vm.EnsureLoadedCommand.ExecuteAsync(null);

            Assert.Equal(2, vm.Vacancies.Count);
            Assert.True(vm.HasUnsyncedItems);
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }
}
