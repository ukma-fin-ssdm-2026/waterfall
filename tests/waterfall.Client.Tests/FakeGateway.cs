// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: відкладені виклики «Обраного» і входу через TaskCompletionSource (Lab 06); перевірено: тести, що на них спираються, dotnet test.

using System.Runtime.CompilerServices;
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

namespace Waterfall.Client.Tests;

/// <summary>
/// Шлюз-заглушка: кожен виклик каталогу записується з власним TaskCompletionSource,
/// тож тест сам вирішує, коли й чим завершити запит (зокрема в «неправильному» порядку).
/// </summary>
internal sealed class FakeGateway : IHttpGatewayService
{
    public sealed record CatalogCall(string? Search, int Page, CancellationToken Ct)
    {
        public TaskCompletionSource<PagedResult<VacancyDto>> Response { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public sealed record RecommendationCall(int Limit, CancellationToken Ct)
    {
        public TaskCompletionSource<RecommendationsResultDto> Response { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public sealed record AnalyticsCall(string? Category, int Months, CancellationToken Ct)
    {
        public TaskCompletionSource<MarketAnalyticsDto> Response { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public sealed record SavedCall(CancellationToken Ct)
    {
        public TaskCompletionSource<IReadOnlyList<SavedVacancyDto>> Response { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly SemaphoreSlim _callSignal = new(0);

    private readonly SemaphoreSlim _recommendationSignal = new(0);

    private readonly SemaphoreSlim _analyticsSignal = new(0);

    private readonly SemaphoreSlim _savedSignal = new(0);

    public List<CatalogCall> CatalogCalls { get; } = [];

    public List<RecommendationCall> RecommendationCalls { get; } = [];

    public List<AnalyticsCall> AnalyticsCalls { get; } = [];

    /// <summary>Системні налаштування сервера, які віддає GET /admin/settings.</summary>
    public SystemSettingsDto SystemSettings { get; set; } = new()
    {
        Interval = TimeSpan.FromMinutes(30),
        DjinniPages = 3,
        WorkUaPages = 3,
        RobotaUaPages = 1,
        DouPages = 1,
        RequestDelay = TimeSpan.FromSeconds(2)
    };

    /// <summary>Помилка для запитів системних налаштувань (наприклад, 403 для не-адміна).</summary>
    public Exception? SystemSettingsError { get; set; }

    public List<UpdateSystemSettingsRequest> SystemSettingsUpdates { get; } = [];

    /// <summary>
    /// Відповідь на SaveVacancyAsync / UnsaveVacancyAsync; null — успіх.
    /// </summary>
    public Exception? ToggleError { get; set; }

    public List<(string Action, Guid Id)> ToggleCalls { get; } = [];

    /// <summary>Виклики PUT /saved-vacancies/{vacancyId}: (vacancyId, notes).</summary>
    public List<(Guid VacancyId, string? Notes)> UpdateNotesCalls { get; } = [];

    public Exception? UpdateNotesError { get; set; }

    /// <summary>Власна відповідь сервера, наприклад з іншими нотатками після trim/очищення.</summary>
    public Func<Guid, string?, SavedVacancyDto>? UpdateNotesHandler { get; set; }

    public Task<SavedVacancyDto> UpdateSavedNotesAsync(Guid vacancyId, string? notes, CancellationToken ct = default)
    {
        UpdateNotesCalls.Add((vacancyId, notes));
        if (UpdateNotesError is not null)
        {
            return Task.FromException<SavedVacancyDto>(UpdateNotesError);
        }

        SavedVacancyDto result = UpdateNotesHandler?.Invoke(vacancyId, notes)
            ?? new SavedVacancyDto
            {
                VacancyId = vacancyId,
                Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim()
            };
        return Task.FromResult(result);
    }

    public Task<PagedResult<VacancyDto>> GetVacanciesAsync(string? search, int page, int pageSize, CancellationToken ct = default)
    {
        CatalogCall call = new(search, page, ct);
        ct.Register(() => call.Response.TrySetCanceled(ct));
        lock (CatalogCalls)
        {
            CatalogCalls.Add(call);
        }

        _callSignal.Release();
        return call.Response.Task;
    }

    public Func<VacancyQueryOptions, CancellationToken, Task<PagedResult<VacancyDto>>>? VacanciesQueryHandler { get; set; }

    public List<VacancyQueryOptions> VacancyQueries { get; } = [];

    public Task<PagedResult<VacancyDto>> GetVacanciesAsync(VacancyQueryOptions options, CancellationToken ct = default)
    {
        lock (VacancyQueries)
        {
            VacancyQueries.Add(options);
        }

        if (VacanciesQueryHandler is not null)
        {
            return VacanciesQueryHandler(options, ct);
        }

        return GetVacanciesAsync(options.Search, options.Page, options.PageSize, ct);
    }

    public List<VacancySyncRequestDto> VacancySyncRequests { get; } = [];
    public Func<VacancySyncRequestDto, VacancySyncResponseDto>? VacancySyncHandler { get; set; }
    public Exception? VacancySyncError { get; set; }

    /// <summary>Чи «сервер» приймає вакансії клієнта (VacancySync:AcceptClientVacancies) у типовій відповіді.</summary>
    public bool VacanciesAcceptedByServer { get; set; } = true;

    public Task<VacancySyncResponseDto> SyncVacanciesAsync(VacancySyncRequestDto request, CancellationToken ct = default)
    {
        VacancySyncRequests.Add(request);
        if (VacancySyncError is not null)
        {
            return Task.FromException<VacancySyncResponseDto>(VacancySyncError);
        }

        return Task.FromResult(VacancySyncHandler is not null
            ? VacancySyncHandler(request)
            : new VacancySyncResponseDto
            {
                ReceivedFromClient = VacanciesAcceptedByServer ? request.ClientVacancies.Count : 0,
                ClientVacanciesAccepted = VacanciesAcceptedByServer,
                ServerTime = DateTimeOffset.UtcNow
            });
    }

    public Task<RecommendationsResultDto> GetRecommendationsAsync(int limit = 20, CancellationToken ct = default)
    {
        RecommendationCall call = new(limit, ct);
        ct.Register(() => call.Response.TrySetCanceled(ct));
        lock (RecommendationCalls)
        {
            RecommendationCalls.Add(call);
        }

        _recommendationSignal.Release();
        return call.Response.Task;
    }

    public async Task<RecommendationCall> WaitForRecommendationCallAsync(int count)
    {
        while (RecommendationCalls.Count < count)
        {
            if (!await _recommendationSignal.WaitAsync(TimeSpan.FromSeconds(5)))
            {
                throw new TimeoutException($"Очікувалось {count} викликів рекомендацій, отримано {RecommendationCalls.Count}.");
            }
        }

        return RecommendationCalls[count - 1];
    }

    public Task<SystemSettingsDto> GetSystemSettingsAsync(CancellationToken ct = default) =>
        SystemSettingsError is null ? Task.FromResult(SystemSettings) : Task.FromException<SystemSettingsDto>(SystemSettingsError);

    public Task<SystemSettingsDto> UpdateSystemSettingsAsync(UpdateSystemSettingsRequest request, CancellationToken ct = default)
    {
        if (SystemSettingsError is not null)
        {
            return Task.FromException<SystemSettingsDto>(SystemSettingsError);
        }

        SystemSettingsUpdates.Add(request);
        SystemSettings = SystemSettings with { BackgroundParsingEnabled = request.BackgroundParsingEnabled, Interval = request.Interval };
        return Task.FromResult(SystemSettings);
    }

    public Task<MarketAnalyticsDto> GetMarketAnalyticsAsync(string? category = null, int months = 3, CancellationToken ct = default)
    {
        AnalyticsCall call = new(category, months, ct);
        ct.Register(() => call.Response.TrySetCanceled(ct));
        lock (AnalyticsCalls)
        {
            AnalyticsCalls.Add(call);
        }

        _analyticsSignal.Release();
        return call.Response.Task;
    }

    public async Task<AnalyticsCall> WaitForAnalyticsCallAsync(int count)
    {
        while (AnalyticsCalls.Count < count)
        {
            if (!await _analyticsSignal.WaitAsync(TimeSpan.FromSeconds(5)))
            {
                throw new TimeoutException($"Очікувалось {count} викликів аналітики, отримано {AnalyticsCalls.Count}.");
            }
        }

        return AnalyticsCalls[count - 1];
    }

    /// <summary>
    /// Чекає, доки кількість викликів каталогу досягне <paramref name="count"/>.
    /// </summary>
    public async Task<CatalogCall> WaitForCatalogCallAsync(int count)
    {
        while (CatalogCalls.Count < count)
        {
            if (!await _callSignal.WaitAsync(TimeSpan.FromSeconds(5)))
            {
                throw new TimeoutException($"Очікувалось {count} викликів каталогу, отримано {CatalogCalls.Count}.");
            }
        }

        return CatalogCalls[count - 1];
    }

    public static PagedResult<VacancyDto> Page(int page, int totalCount, bool hasNext, params string[] titles) => new()
    {
        Items = titles.Select(t => new VacancyDto { Id = Guid.NewGuid(), Title = t }).ToList(),
        Page = page,
        PageSize = 20,
        TotalCount = totalCount,
        HasNextPage = hasNext
    };

    public Task<SavedVacancyDto> SaveVacancyAsync(Guid vacancyId, string? notes = null, CancellationToken ct = default)
    {
        ToggleCalls.Add(("save", vacancyId));
        return ToggleError is null
            ? Task.FromResult(new SavedVacancyDto { VacancyId = vacancyId })
            : Task.FromException<SavedVacancyDto>(ToggleError);
    }

    public Task UnsaveVacancyAsync(Guid vacancyId, CancellationToken ct = default)
    {
        ToggleCalls.Add(("unsave", vacancyId));
        return ToggleError is null ? Task.CompletedTask : Task.FromException(ToggleError);
    }

    public Task<VacancyDto> GetVacancyAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Запити пошуку на сайтах, що надіслав каталог.</summary>
    public List<SiteSearchRequest> SiteSearchRequests { get; } = [];

    /// <summary>Відповіді на запуск і наступні опитування пошуку на сайті — по черзі; остання повторюється.</summary>
    public Queue<SiteSearchStatusDto> SiteSearchStatuses { get; } = new();

    /// <summary>Виняток замість запуску пошуку на сайті (наприклад, 401 чи 429).</summary>
    public Exception? SiteSearchError { get; set; }

    public int SiteSearchPolls { get; private set; }

    public Task<SiteSearchStatusDto> StartSiteSearchAsync(SiteSearchRequest request, CancellationToken ct = default)
    {
        SiteSearchRequests.Add(request);
        return SiteSearchError is null ? Task.FromResult(NextSiteSearchStatus()) : Task.FromException<SiteSearchStatusDto>(SiteSearchError);
    }

    public Task<SiteSearchStatusDto> GetSiteSearchAsync(Guid id, CancellationToken ct = default)
    {
        SiteSearchPolls++;
        return Task.FromResult(NextSiteSearchStatus());
    }

    public List<MultiSiteSearchRequest> MultiSiteSearchRequests { get; } = [];
    public Queue<MultiSiteSearchStatusDto> MultiSiteSearchStatuses { get; } = new();
    public Exception? MultiSiteSearchError { get; set; }
    public int MultiSiteSearchPolls { get; private set; }

    public Task<MultiSiteSearchStatusDto> StartMultiSiteSearchAsync(MultiSiteSearchRequest request, CancellationToken ct = default)
    {
        MultiSiteSearchRequests.Add(request);
        Exception? err = MultiSiteSearchError ?? SiteSearchError;
        return err is null
            ? Task.FromResult(NextMultiSiteSearchStatus())
            : Task.FromException<MultiSiteSearchStatusDto>(err);
    }

    public Task<MultiSiteSearchStatusDto> GetMultiSiteSearchAsync(Guid id, CancellationToken ct = default)
    {
        MultiSiteSearchPolls++;
        return Task.FromResult(NextMultiSiteSearchStatus());
    }

    private MultiSiteSearchStatusDto NextMultiSiteSearchStatus() =>
        MultiSiteSearchStatuses.Count > 1 ? MultiSiteSearchStatuses.Dequeue() : MultiSiteSearchStatuses.Peek();

    private SiteSearchStatusDto NextSiteSearchStatus() =>
        SiteSearchStatuses.Count > 1 ? SiteSearchStatuses.Dequeue() : SiteSearchStatuses.Peek();
    /// <summary>
    /// Відповідь на GetSavedVacanciesAsync: список або виняток.
    /// </summary>
    public Func<IReadOnlyList<SavedVacancyDto>> Saved { get; set; } = () => [];

    public int SavedCalls { get; private set; }

    /// <summary>
    /// Якщо true, GetSavedVacanciesAsync повертає керований TaskCompletionSource (як у каталогу):
    /// тест сам вирішує, коли завершити запит, а скасування токена скасовує очікування.
    /// </summary>
    public bool DeferSavedCalls { get; set; }

    public List<SavedCall> SavedPendingCalls { get; } = [];

    public Task<IReadOnlyList<SavedVacancyDto>> GetSavedVacanciesAsync(CancellationToken ct = default)
    {
        SavedCalls++;
        if (DeferSavedCalls)
        {
            SavedCall call = new(ct);
            ct.Register(() => call.Response.TrySetCanceled(ct));
            lock (SavedPendingCalls)
            {
                SavedPendingCalls.Add(call);
            }

            _savedSignal.Release();
            return call.Response.Task;
        }

        try
        {
            return Task.FromResult(Saved());
        }
        catch (Exception ex)
        {
            return Task.FromException<IReadOnlyList<SavedVacancyDto>>(ex);
        }
    }

    /// <summary>
    /// Чекає, доки кількість відкладених викликів «Обраного» досягне <paramref name="count"/>.
    /// </summary>
    public async Task<SavedCall> WaitForSavedCallAsync(int count)
    {
        while (true)
        {
            lock (SavedPendingCalls)
            {
                if (SavedPendingCalls.Count >= count)
                {
                    return SavedPendingCalls[count - 1];
                }
            }

            if (!await _savedSignal.WaitAsync(TimeSpan.FromSeconds(5)))
            {
                throw new TimeoutException($"Очікувалось {count} викликів «Обраного», отримано {SavedPendingCalls.Count}.");
            }
        }
    }
    /// <summary>
    /// Відповідь на LoginAsync / RegisterAsync: результат або виняток.
    /// </summary>
    public Func<AuthResponse> Auth { get; set; } = () => throw new NotSupportedException();

    public List<object> AuthRequests { get; } = [];

    /// <summary>
    /// Якщо задано, LoginAsync/RegisterAsync чекають на нього — тест сам завершує вхід вручну,
    /// тож видно проміжний стан (IsBusy, CanExecute) під час очікування відповіді.
    /// </summary>
    public TaskCompletionSource<AuthResponse>? DeferredAuth { get; set; }

    public int LogoutCalls { get; private set; }

    public Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default) => Authenticate(request);

    public Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default) => Authenticate(request);

    public Func<Uri, CancellationToken, Task<ServerHealthCheckResult>>? HealthCheckHandler { get; set; }

    public List<Uri> HealthCheckCalls { get; } = [];

    public Task<ServerHealthCheckResult> CheckServerHealthAsync(Uri baseAddress, CancellationToken ct = default)
    {
        HealthCheckCalls.Add(baseAddress);
        if (HealthCheckHandler is not null)
        {
            return HealthCheckHandler(baseAddress, ct);
        }

        return Task.FromResult(new ServerHealthCheckResult(true, "Сервер доступний."));
    }

    public int RefreshCalls { get; private set; }

    public Func<string, AuthResponse>? RefreshFunc { get; set; }

    /// <summary>
    /// Сховище, у яке фейк зберігає токени після успішної автентифікації (як справжній шлюз).
    /// За замовчуванням null — тоді токени не зберігаються.
    /// </summary>
    public IAuthTokenStore? TokenStore { get; set; }

    public async Task<AuthResponse> RefreshTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        RefreshCalls++;
        AuthResponse response;
        if (RefreshFunc is not null)
        {
            response = RefreshFunc(refreshToken);
        }
        else
        {
            response = await Authenticate(refreshToken);
            return response;
        }

        await PersistTokensAsync(response);
        return response;
    }

    public Task LogoutAsync(CancellationToken ct = default)
    {
        LogoutCalls++;
        return Task.CompletedTask;
    }

    private async Task<AuthResponse> Authenticate(object request)
    {
        AuthRequests.Add(request);
        if (DeferredAuth is not null)
        {
            AuthResponse deferred = await DeferredAuth.Task;
            await PersistTokensAsync(deferred);
            return deferred;
        }

        try
        {
            AuthResponse response = Auth();
            await PersistTokensAsync(response);
            return response;
        }
        catch (Exception ex)
        {
            return await Task.FromException<AuthResponse>(ex);
        }
    }

    private async Task PersistTokensAsync(AuthResponse response)
    {
        if (TokenStore is null)
        {
            return;
        }

        await TokenStore.SetTokenAsync(response.Token);
        if (!string.IsNullOrWhiteSpace(response.RefreshToken))
        {
            await TokenStore.SetRefreshTokenAsync(response.RefreshToken);
        }
    }

    public string? ProfileAddress { get; set; } = "вул. Хрещатик, 22, Київ";

    public List<string> SavedProfileAddresses { get; } = [];

    public Task<string?> GetProfileAddressAsync(CancellationToken ct = default) =>
        Task.FromResult(ProfileAddress);

    public Task SaveProfileAddressAsync(string address, CancellationToken ct = default)
    {
        ProfileAddress = address;
        SavedProfileAddresses.Add(address);
        return Task.CompletedTask;
    }

    public Func<string, Waterfall.Client.Models.Geo.CoordinatesDto?>? CoordinatesHandler { get; set; }

    public Task<Waterfall.Client.Models.Geo.CoordinatesDto?> GetCoordinatesAsync(string address, CancellationToken ct = default) =>
        Task.FromResult(CoordinatesHandler != null ? CoordinatesHandler(address) : null);

    public Func<Waterfall.Client.Models.Geo.GeoSyncRequestDto, Waterfall.Client.Models.Geo.GeoSyncResponseDto?>? SyncHandler { get; set; }

    public Task<Waterfall.Client.Models.Geo.GeoSyncResponseDto?> SyncGeoCacheAsync(Waterfall.Client.Models.Geo.GeoSyncRequestDto request, CancellationToken ct = default) =>
        Task.FromResult(SyncHandler != null ? SyncHandler(request) : new Waterfall.Client.Models.Geo.GeoSyncResponseDto());

    public Waterfall.Client.Models.Profile.UserStatsDto? PersonalStats { get; set; } = new()
    {
        SavedVacanciesCount = 3,
        TotalSearches = 5,
        TopTechnologies = [new() { Name = "Python", Count = 10 }, new() { Name = "Java", Count = 2 }],
        TopCategories = [new() { Name = "Backend", Count = 12 }],
        RecentSearches = ["Python", ".NET", "Junior", "Remote", "React"]
    };

    public List<string> RecordedSearches { get; } = [];
    public List<Guid> RecordedVacancyViews { get; } = [];
    public List<Guid> UnmarkedVacancyViews { get; } = [];
    public int ClearSearchHistoryCalls { get; private set; }
    public int PersonalStatsCalls { get; private set; }

    public Task<Waterfall.Client.Models.Profile.UserStatsDto?> GetPersonalStatsAsync(CancellationToken ct = default)
    {
        PersonalStatsCalls++;
        return Task.FromResult(PersonalStats);
    }

    /// <summary>Знімок, який повертає ExportProgressAsync.</summary>
    public UserProgressBackupDto ProgressBackup { get; set; } = new();

    /// <summary>Результат, який повертає ImportProgressAsync.</summary>
    public ImportProgressResultDto ImportResult { get; set; } = new()
    {
        SavedImported = 1,
        SearchesImported = 1,
        ViewsImported = 1,
        TotalImported = 3
    };

    public Exception? ProgressError { get; set; }
    public int ExportProgressCalls { get; private set; }
    public int ImportProgressCalls { get; private set; }
    public UserProgressBackupDto? ImportedBackup { get; private set; }

    public Task<UserProgressBackupDto> ExportProgressAsync(CancellationToken ct = default)
    {
        ExportProgressCalls++;
        return ProgressError is not null
            ? Task.FromException<UserProgressBackupDto>(ProgressError)
            : Task.FromResult(ProgressBackup);
    }

    public Task<ImportProgressResultDto> ImportProgressAsync(UserProgressBackupDto backup, CancellationToken ct = default)
    {
        ImportProgressCalls++;
        ImportedBackup = backup;
        return ProgressError is not null
            ? Task.FromException<ImportProgressResultDto>(ProgressError)
            : Task.FromResult(ImportResult);
    }

    public Task<bool> RecordSearchAsync(string query, CancellationToken ct = default)
    {
        RecordedSearches.Add(query);
        return Task.FromResult(true);
    }

    public Task<bool> ClearSearchHistoryAsync(CancellationToken ct = default)
    {
        ClearSearchHistoryCalls++;
        if (PersonalStats is not null)
        {
            PersonalStats.RecentSearches = [];
            PersonalStats.TotalSearches = 0;
        }
        return Task.FromResult(true);
    }

    public Task<bool> RecordVacancyViewAsync(Guid vacancyId, CancellationToken ct = default)
    {
        RecordedVacancyViews.Add(vacancyId);
        return Task.FromResult(true);
    }

    public Task<bool> UnmarkVacancyViewAsync(Guid vacancyId, CancellationToken ct = default)
    {
        UnmarkedVacancyViews.Add(vacancyId);
        return Task.FromResult(true);
    }
    /// <summary>
    /// Події SSE-потоку чату в тому порядку, який задав тест.
    /// </summary>
    public Func<Guid?, string, CancellationToken, IAsyncEnumerable<AiStreamEvent>> AiChatStream { get; set; } =
        static (_, _, _) => AiStreams.Of();

    /// <summary>
    /// (session_id, текст) кожного запиту до чату — session_id null для нового діалогу.
    /// </summary>
    public List<(Guid? SessionId, string Text)> AiChatRequests { get; } = [];

    /// <summary>
    /// Сигналізує, що запит чату вже надіслано (тест може скасувати потік саме в цей момент).
    /// </summary>
    public TaskCompletionSource ChatStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Func<IReadOnlyList<Guid>, CancellationToken, IAsyncEnumerable<AiStreamEvent>> AiAnalyzeStream { get; set; } =
        static (_, _) => AiStreams.Of();

    public List<IReadOnlyList<Guid>> AnalyzeRequests { get; } = [];

    public List<Guid> DeletedSessions { get; } = [];

    /// <summary>
    /// Відповідь на DeleteAiSessionAsync; null — успіх.
    /// </summary>
    public Exception? DeleteSessionError { get; set; }

    public async IAsyncEnumerable<AiStreamEvent> SendAiMessageAsync(
        Guid? sessionId,
        string text,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        AiChatRequests.Add((sessionId, text));
        ChatStarted.TrySetResult();
        await foreach (AiStreamEvent streamEvent in AiChatStream(sessionId, text, ct))
        {
            yield return streamEvent;
        }
    }

    public Task DeleteAiSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        DeletedSessions.Add(sessionId);
        return DeleteSessionError is null ? Task.CompletedTask : Task.FromException(DeleteSessionError);
    }

    public async IAsyncEnumerable<AiStreamEvent> AnalyzeVacanciesAsync(
        IReadOnlyList<Guid> vacancyIds,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        AnalyzeRequests.Add(vacancyIds);
        await foreach (AiStreamEvent streamEvent in AiAnalyzeStream(vacancyIds, ct))
        {
            yield return streamEvent;
        }
    }
}
