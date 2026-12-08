using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Data.Sqlite;
using Waterfall.Client.Entities;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.Ai;
using Waterfall.Client.Models.Analytics;
using Waterfall.Client.Models.Auth;
using Waterfall.Client.Models.Common;
using Waterfall.Client.Models.Profile;
using Waterfall.Client.Models.SavedVacancies;
using Waterfall.Client.Models.SiteSearch;
using Waterfall.Client.Models.SystemSettings;
using Waterfall.Client.Models.Vacancies;
using Waterfall.Client.Services;
using Waterfall.Client.ViewModels;

namespace Waterfall.Client.Tests;

/// <summary>
/// Тести <see cref="SavedFavoritesSyncService"/>:
/// вивантаження збережень і часткові збої, конфлікт видалення на сервері vs локальне збереження,
/// повтор DELETE при 404, 409 Conflict + повтор PUT нотатки та перенесення гостьових записів.
/// </summary>
public sealed class SavedFavoritesSyncTests : IDisposable
{
    private const string UserId = "11111111-1111-1111-1111-111111111111";
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"wf-fav-sync-{Guid.NewGuid():N}.db");
    private readonly EfLocalSavedVacancyStore _savedStore;
    private readonly EfLocalVacancyStore _vacancyStore;
    private readonly InMemoryTokenStore _tokens = new();

    public SavedFavoritesSyncTests()
    {
        _savedStore = new EfLocalSavedVacancyStore(_dbPath);
        _vacancyStore = new EfLocalVacancyStore(_dbPath);
        _tokens.SetTokenAsync(BuildJwt(UserId)).GetAwaiter().GetResult();
    }

    [Fact]
    public async Task SyncAsync_PartialFailure_MarksOnlySucceededSynced_AndKeepsFailedPending()
    {
        Guid okId = Guid.NewGuid();
        Guid failId = Guid.NewGuid();
        await _savedStore.UpsertLocalSaveAsync(UserId, okId, "ok");
        await _savedStore.UpsertLocalSaveAsync(UserId, failId, "fail");

        StubFavoritesGateway gateway = new()
        {
            OnSaveAsync = (id, _, _) =>
            {
                if (id == failId)
                {
                    throw new ApiException(HttpStatusCode.InternalServerError, null, "boom");
                }

                return Task.FromResult(new SavedVacancyDto { VacancyId = id, Notes = "ok", SavedAt = DateTimeOffset.UtcNow });
            },
            OnGetSavedAsync = _ => Task.FromResult<IReadOnlyList<SavedVacancyDto>>(
            [
                new SavedVacancyDto { VacancyId = okId, Notes = "ok", SavedAt = DateTimeOffset.UtcNow }
            ])
        };

        using SavedFavoritesSyncService service = new(gateway, _savedStore, _vacancyStore, _tokens);
        SavedFavoritesSyncResult result = await service.SyncAsync();

        Assert.False(result.Succeeded);
        Assert.Equal(1, result.PushedSaves);
        Assert.Equal(1, result.FailedCount);

        IReadOnlyList<ClientSavedVacancyDB> stillPending = await _savedStore.GetPendingAsync(UserId);
        ClientSavedVacancyDB pendingItem = Assert.Single(stillPending);
        Assert.Equal(failId, pendingItem.VacancyId);
    }

    [Fact]
    public async Task SyncAsync_409Conflict_ReplaysNotePut_AndMarksSynced()
    {
        Guid vacancyId = Guid.NewGuid();
        await _savedStore.UpsertLocalSaveAsync(UserId, vacancyId, "Оновлена офлайн");

        string? putNotes = null;
        StubFavoritesGateway gateway = new()
        {
            OnSaveAsync = (_, _, _) => throw new ApiException(HttpStatusCode.Conflict, null, "already saved"),
            OnUpdateNotesAsync = (id, notes, _) =>
            {
                putNotes = notes;
                return Task.FromResult(new SavedVacancyDto { VacancyId = id, Notes = notes, SavedAt = DateTimeOffset.UtcNow });
            },
            OnGetSavedAsync = _ => Task.FromResult<IReadOnlyList<SavedVacancyDto>>(
            [
                new SavedVacancyDto { VacancyId = vacancyId, Notes = "Оновлена офлайн", SavedAt = DateTimeOffset.UtcNow }
            ])
        };

        using SavedFavoritesSyncService service = new(gateway, _savedStore, _vacancyStore, _tokens);
        SavedFavoritesSyncResult result = await service.SyncAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.PushedSaves);
        Assert.Equal("Оновлена офлайн", putNotes);
        Assert.Empty(await _savedStore.GetPendingAsync(UserId));
    }

    [Fact]
    public async Task SyncAsync_Delete404_TreatedAsSuccess_AndPrunesTombstone()
    {
        Guid deletedId = Guid.NewGuid();
        await _savedStore.UpsertLocalSaveAsync(UserId, deletedId);
        await _savedStore.MarkDeletedAsync(UserId, deletedId);

        StubFavoritesGateway gateway = new()
        {
            OnUnsaveAsync = (_, _) => throw new ApiException(HttpStatusCode.NotFound, null, "already gone"),
            OnGetSavedAsync = _ => Task.FromResult<IReadOnlyList<SavedVacancyDto>>([])
        };

        using SavedFavoritesSyncService service = new(gateway, _savedStore, _vacancyStore, _tokens);
        SavedFavoritesSyncResult result = await service.SyncAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.PushedDeletes);
        Assert.Empty(await _savedStore.GetPendingAsync(UserId));
    }

    [Fact]
    public async Task SyncAsync_ServerDeleteVsPendingSave_PendingSaveWins()
    {
        Guid cleanId = Guid.NewGuid();
        Guid pendingSaveId = Guid.NewGuid();

        await _savedStore.UpsertLocalSaveAsync(UserId, cleanId);
        await _savedStore.MarkSyncedAsync(UserId, [cleanId]);
        await _savedStore.UpsertLocalSaveAsync(UserId, pendingSaveId, "local");

        StubFavoritesGateway gateway = new()
        {
            // Локальне збереження тимчасово не змогло вивантажитися (наприклад, 404 вакансії на сервері до sync вакансій)
            OnSaveAsync = (_, _, _) => throw new ApiException(HttpStatusCode.NotFound, null, "vacancy not synced yet"),
            // Сервер не має жодного з двох записів
            OnGetSavedAsync = _ => Task.FromResult<IReadOnlyList<SavedVacancyDto>>([])
        };

        using SavedFavoritesSyncService service = new(gateway, _savedStore, _vacancyStore, _tokens);
        SavedFavoritesSyncResult result = await service.SyncAsync();

        Assert.Equal(1, result.PulledRemoved);
        IReadOnlyList<LocalSavedVacancyEntry> active = await _savedStore.GetByOwnerAsync(UserId);
        LocalSavedVacancyEntry kept = Assert.Single(active);
        Assert.Equal(pendingSaveId, kept.Favorite.VacancyId);
    }

    [Fact]
    public async Task RekeyAndSyncGuestAsync_MergesGuestRowsAndPushesToServer()
    {
        Guid guestVacancyId = Guid.NewGuid();
        await _savedStore.UpsertLocalSaveAsync(ClientSavedVacancyDB.GuestOwnerKey, guestVacancyId, "Збережено гостем");

        List<Guid> pushed = [];
        StubFavoritesGateway gateway = new()
        {
            OnSaveAsync = (id, notes, _) =>
            {
                pushed.Add(id);
                return Task.FromResult(new SavedVacancyDto { VacancyId = id, Notes = notes, SavedAt = DateTimeOffset.UtcNow });
            },
            OnGetSavedAsync = _ => Task.FromResult<IReadOnlyList<SavedVacancyDto>>(
            [
                new SavedVacancyDto
                {
                    VacancyId = guestVacancyId,
                    Notes = "Збережено гостем",
                    SavedAt = DateTimeOffset.UtcNow,
                    Vacancy = new VacancyDto
                    {
                        Id = guestVacancyId,
                        Title = "Backend Dev",
                        Company = "Acme",
                        Category = ".NET",
                        SourceUrl = "https://djinni.co/jobs/1"
                    }
                }
            ])
        };

        using SavedFavoritesSyncService service = new(gateway, _savedStore, _vacancyStore, _tokens);
        SavedFavoritesSyncResult result = await service.RekeyAndSyncGuestAsync(UserId);

        Assert.True(result.Succeeded);
        Assert.Single(pushed, guestVacancyId);
        Assert.Empty(await _savedStore.GetByOwnerAsync(ClientSavedVacancyDB.GuestOwnerKey));
        LocalSavedVacancyEntry item = Assert.Single(await _savedStore.GetByOwnerAsync(UserId));
        Assert.True(item.Favorite.IsSynced);
        Assert.NotNull(item.Vacancy);
        Assert.Equal("Backend Dev", item.Vacancy.Title);
    }

    private static string BuildJwt(string sub)
    {
        string header = Base64Url("""{"alg":"none"}""");
        string payload = Base64Url($$"""{"sub":"{{sub}}"}""");
        return $"{header}.{payload}.sig";
    }

    private static string Base64Url(string json) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [Fact]
    public async Task SyncAsync_WithoutToken_ReturnsNotLoggedIn()
    {
        using SavedFavoritesSyncService service = new(
            new StubFavoritesGateway(),
            _savedStore,
            _vacancyStore,
            new InMemoryTokenStore());

        SavedFavoritesSyncResult result = await service.SyncAsync();

        Assert.False(result.Succeeded);
        Assert.NotNull(result.ErrorMessage);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-jwt")]
    [InlineData("a.b")]
    [InlineData("a.a.a")]
    public async Task ResolveOwnerKeyAsync_InvalidOrMissingToken_ReturnsGuest(string? token)
    {
        InMemoryTokenStore tokens = new();
        if (token is not null)
        {
            await tokens.SetTokenAsync(token);
        }

        using SavedFavoritesSyncService service = new(
            new StubFavoritesGateway(),
            _savedStore,
            _vacancyStore,
            tokens);

        Assert.Equal(ClientSavedVacancyDB.GuestOwnerKey, await service.ResolveOwnerKeyAsync());
    }

    [Fact]
    public async Task ResolveOwnerKeyAsync_TokenWithoutSub_ReturnsGuest()
    {
        InMemoryTokenStore tokens = new();
        await tokens.SetTokenAsync(Base64Url("""{"alg":"none"}""") + "." + Base64Url("""{"role":"JobSeeker"}""") + ".sig");

        using SavedFavoritesSyncService service = new(
            new StubFavoritesGateway(),
            _savedStore,
            _vacancyStore,
            tokens);

        Assert.Equal(ClientSavedVacancyDB.GuestOwnerKey, await service.ResolveOwnerKeyAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("guest")]
    public async Task RekeyAndSyncGuestAsync_InvalidOwnerKey_ReturnsError(string? ownerKey)
    {
        using SavedFavoritesSyncService service = new(
            new StubFavoritesGateway(),
            _savedStore,
            _vacancyStore,
            _tokens);

        SavedFavoritesSyncResult result = await service.RekeyAndSyncGuestAsync(ownerKey!);

        Assert.False(result.Succeeded);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public async Task SyncAsync_PushSaveFails_KeepsPendingAndCountsFailure()
    {
        Guid id = Guid.NewGuid();
        await _savedStore.UpsertLocalSaveAsync(UserId, id, "local");

        StubFavoritesGateway gateway = new()
        {
            OnSaveAsync = (_, _, _) => throw new ApiException(HttpStatusCode.InternalServerError, null, "boom"),
            OnGetSavedAsync = _ => Task.FromResult<IReadOnlyList<SavedVacancyDto>>([])
        };

        using SavedFavoritesSyncService service = new(gateway, _savedStore, _vacancyStore, _tokens);
        SavedFavoritesSyncResult result = await service.SyncAsync();

        Assert.False(result.Succeeded);
        Assert.Equal(1, result.FailedCount);
        Assert.Single(await _savedStore.GetPendingAsync(UserId));
    }

    [Fact]
    public async Task SyncAsync_PushDeleteFails_KeepsTombstone()
    {
        Guid id = Guid.NewGuid();
        await _savedStore.UpsertLocalSaveAsync(UserId, id);
        await _savedStore.MarkSyncedAsync(UserId, [id]);
        await _savedStore.MarkDeletedAsync(UserId, id);

        StubFavoritesGateway gateway = new()
        {
            OnUnsaveAsync = (_, _) => throw new ApiException(HttpStatusCode.InternalServerError, null, "boom"),
            OnGetSavedAsync = _ => Task.FromResult<IReadOnlyList<SavedVacancyDto>>([])
        };

        using SavedFavoritesSyncService service = new(gateway, _savedStore, _vacancyStore, _tokens);
        SavedFavoritesSyncResult result = await service.SyncAsync();

        Assert.False(result.Succeeded);
        Assert.Equal(1, result.FailedCount);
        ClientSavedVacancyDB tombstone = Assert.Single(await _savedStore.GetPendingAsync(UserId));
        Assert.True(tombstone.IsDeleted);
    }

    [Fact]
    public async Task SyncAsync_NotePutFailsAfterConflict_KeepsPending()
    {
        Guid id = Guid.NewGuid();
        await _savedStore.UpsertLocalSaveAsync(UserId, id, "offline note");

        StubFavoritesGateway gateway = new()
        {
            OnSaveAsync = (_, _, _) => throw new ApiException(HttpStatusCode.Conflict, null, "saved"),
            OnUpdateNotesAsync = (_, _, _) => throw new ApiException(HttpStatusCode.InternalServerError, null, "boom"),
            OnGetSavedAsync = _ => Task.FromResult<IReadOnlyList<SavedVacancyDto>>([])
        };

        using SavedFavoritesSyncService service = new(gateway, _savedStore, _vacancyStore, _tokens);
        SavedFavoritesSyncResult result = await service.SyncAsync();

        Assert.False(result.Succeeded);
        Assert.Single(await _savedStore.GetPendingAsync(UserId));
    }

    [Fact]
    public async Task SyncAsync_SendsFavoritesSyncedMessageOnlyWhenStateChanged()
    {
        List<FavoritesSyncedMessage> received = [];
        StrongReferenceMessenger messenger = new();
        messenger.Register<FavoritesSyncedMessage>(this, (_, m) => received.Add(m));

        Guid syncedId = Guid.NewGuid();
        DateTimeOffset savedAt = DateTimeOffset.UtcNow;
        await _savedStore.UpsertLocalSaveAsync(UserId, syncedId, savedAt: savedAt);
        await _savedStore.MarkSyncedAsync(UserId, [syncedId]);

        StubFavoritesGateway gateway = new()
        {
            OnGetSavedAsync = _ => Task.FromResult<IReadOnlyList<SavedVacancyDto>>(
            [
                new SavedVacancyDto { VacancyId = syncedId, SavedAt = savedAt }
            ])
        };

        using (SavedFavoritesSyncService service = new(gateway, _savedStore, _vacancyStore, _tokens, messenger))
        {
            SavedFavoritesSyncResult result = await service.SyncAsync();

            Assert.True(result.Succeeded);
            Assert.Equal(0, result.PushedSaves);
            Assert.Equal(0, result.PulledUpdated);
        }

        Assert.Empty(received);
    }

    [Fact]
    public void SyncResult_SupportsWithExpressions()
    {
        SavedFavoritesSyncResult result = new SavedFavoritesSyncResult(true) with { PushedSaves = 2 };

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.PushedSaves);
        Assert.Equal(new SavedFavoritesSyncResult(true, PushedSaves: 2), result);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    private sealed class StubFavoritesGateway : IHttpGatewayService
    {
        public Func<CancellationToken, Task<IReadOnlyList<SavedVacancyDto>>>? OnGetSavedAsync { get; init; }
        public Func<Guid, string?, CancellationToken, Task<SavedVacancyDto>>? OnSaveAsync { get; init; }
        public Func<Guid, string?, CancellationToken, Task<SavedVacancyDto>>? OnUpdateNotesAsync { get; init; }
        public Func<Guid, CancellationToken, Task>? OnUnsaveAsync { get; init; }

        public Task<IReadOnlyList<SavedVacancyDto>> GetSavedVacanciesAsync(CancellationToken ct = default) =>
            OnGetSavedAsync?.Invoke(ct) ?? Task.FromResult<IReadOnlyList<SavedVacancyDto>>([]);

        public Task<SavedVacancyDto> SaveVacancyAsync(Guid vacancyId, string? notes = null, CancellationToken ct = default) =>
            OnSaveAsync?.Invoke(vacancyId, notes, ct) ?? Task.FromResult(new SavedVacancyDto { VacancyId = vacancyId, Notes = notes, SavedAt = DateTimeOffset.UtcNow });

        public Task<SavedVacancyDto> UpdateSavedNotesAsync(Guid vacancyId, string? notes, CancellationToken ct = default) =>
            OnUpdateNotesAsync?.Invoke(vacancyId, notes, ct) ?? Task.FromResult(new SavedVacancyDto { VacancyId = vacancyId, Notes = notes, SavedAt = DateTimeOffset.UtcNow });

        public Task UnsaveVacancyAsync(Guid vacancyId, CancellationToken ct = default) =>
            OnUnsaveAsync?.Invoke(vacancyId, ct) ?? Task.CompletedTask;

        public Task<PagedResult<VacancyDto>> GetVacanciesAsync(string? search, int page, int pageSize, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<PagedResult<VacancyDto>> GetVacanciesAsync(VacancyQueryOptions options, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<VacancySyncResponseDto> SyncVacanciesAsync(VacancySyncRequestDto request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<RecommendationsResultDto> GetRecommendationsAsync(int limit = 20, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<MarketAnalyticsDto> GetMarketAnalyticsAsync(string? category = null, int months = 3, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<SystemSettingsDto> GetSystemSettingsAsync(CancellationToken ct = default) => throw new NotImplementedException();
        public Task<SystemSettingsDto> UpdateSystemSettingsAsync(UpdateSystemSettingsRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<VacancyDto> GetVacancyAsync(Guid id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<SiteSearchStatusDto> StartSiteSearchAsync(SiteSearchRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<SiteSearchStatusDto> GetSiteSearchAsync(Guid id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<MultiSiteSearchStatusDto> StartMultiSiteSearchAsync(MultiSiteSearchRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<MultiSiteSearchStatusDto> GetMultiSiteSearchAsync(Guid id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AuthResponse> RefreshTokenAsync(string refreshToken, CancellationToken ct = default) => throw new NotImplementedException();
        public Task LogoutAsync(CancellationToken ct = default) => throw new NotImplementedException();
        public Task<string?> GetProfileAddressAsync(CancellationToken ct = default) => throw new NotImplementedException();
        public Task SaveProfileAddressAsync(string address, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Waterfall.Client.Models.Geo.CoordinatesDto?> GetCoordinatesAsync(string address, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Waterfall.Client.Models.Geo.GeoSyncResponseDto?> SyncGeoCacheAsync(Waterfall.Client.Models.Geo.GeoSyncRequestDto request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<UserStatsDto?> GetPersonalStatsAsync(CancellationToken ct = default) => throw new NotImplementedException();
        public Task<UserProgressBackupDto> ExportProgressAsync(CancellationToken ct = default) => throw new NotImplementedException();
        public Task<ImportProgressResultDto> ImportProgressAsync(UserProgressBackupDto backup, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> RecordSearchAsync(string query, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> ClearSearchHistoryAsync(CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> RecordVacancyViewAsync(Guid vacancyId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> UnmarkVacancyViewAsync(Guid vacancyId, CancellationToken ct = default) => throw new NotImplementedException();
        public async IAsyncEnumerable<AiStreamEvent> SendAiMessageAsync(Guid? sessionId, string text, [EnumeratorCancellation] CancellationToken ct = default) { await Task.CompletedTask; yield break; }
        public Task DeleteAiSessionAsync(Guid sessionId, CancellationToken ct = default) => throw new NotImplementedException();
        public async IAsyncEnumerable<AiStreamEvent> AnalyzeVacanciesAsync(IReadOnlyList<Guid> vacancyIds, [EnumeratorCancellation] CancellationToken ct = default) { await Task.CompletedTask; yield break; }
        public Task<ServerHealthCheckResult> CheckServerHealthAsync(Uri baseAddress, CancellationToken ct = default) => throw new NotImplementedException();
    }
}
