// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: обробка невідомого кодування відповіді (InvalidOperationException) замість недосяжного NotSupportedException (Lab 06); перевірено: регресійні тести HttpGatewayServiceTests, що падали до виправлення.
// AI: SSE-потік ШІ-консультанта (SseParser, типізовані події, коди помилок до початку потоку); перевірено: AiConsultantGatewayTests, dotnet test.

using System.Net;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.Ai;
using Waterfall.Client.Models.Analytics;
using Waterfall.Client.Models.Auth;
using Waterfall.Client.Models.Common;
using Waterfall.Client.Models.Geo;
using Waterfall.Client.Models.Profile;
using Waterfall.Client.Models.SavedVacancies;
using Waterfall.Client.Models.SiteSearch;
using Waterfall.Client.Models.SystemSettings;
using Waterfall.Client.Models.Vacancies;

namespace Waterfall.Client.Services;

/// <summary>
/// Реалізація <see cref="IHttpGatewayService"/> поверх типізованого HttpClient.
/// Відносні шляхи розв'язуються динамічно проти <see cref="IApiEndpointStore.BaseAddress"/>,
/// тож зміна адреси сервера працює одразу без перезапуску застосунку.
/// </summary>
public sealed class HttpGatewayService : IHttpGatewayService
{
    private static readonly TimeSpan HealthCheckTimeout = TimeSpan.FromSeconds(8);

    // Серіалізація лише через згенеровані JsonTypeInfo (ClientJsonContext): без рефлексії, безпечно для trimming/AOT.
    private static readonly ClientJsonContext Json = ClientJsonContext.Default;

    private readonly HttpClient _http;
    private readonly IAuthTokenStore _tokens;
    private readonly IApiEndpointStore? _endpoints;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public HttpGatewayService(HttpClient http, IAuthTokenStore tokens, IApiEndpointStore? endpoints = null)
    {
        _http = http;
        _tokens = tokens;
        _endpoints = endpoints;
    }

    public Task<PagedResult<VacancyDto>> GetVacanciesAsync(string? search, int page, int pageSize, CancellationToken ct = default)
    {
        string url = $"api/v1/vacancies?page={page}&pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(search))
        {
            url += "&search=" + Uri.EscapeDataString(search.Trim());
        }

        return SendAsync(new HttpRequestMessage(HttpMethod.Get, url), Json.PagedResultVacancyDto, ct);
    }

    public Task<PagedResult<VacancyDto>> GetVacanciesAsync(VacancyQueryOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        List<string> query =
        [
            $"page={options.Page}",
            $"pageSize={options.PageSize}",
            $"onlyActive={(options.OnlyActive ? "true" : "false")}"
        ];

        if (!string.IsNullOrWhiteSpace(options.Search)) query.Add("search=" + Uri.EscapeDataString(options.Search.Trim()));
        if (!string.IsNullOrWhiteSpace(options.Category)) query.Add("category=" + Uri.EscapeDataString(options.Category.Trim()));
        if (!string.IsNullOrWhiteSpace(options.CategoryGroup)) query.Add("categoryGroup=" + Uri.EscapeDataString(options.CategoryGroup.Trim()));
        if (!string.IsNullOrWhiteSpace(options.Location)) query.Add("location=" + Uri.EscapeDataString(options.Location.Trim()));
        if (options.Source is { } source && source != JobSource.Unknown) query.Add("source=" + Uri.EscapeDataString(source.ToString()));
        if (options.WorkFormat is { } wf && wf != Waterfall.Repository.Entities.WorkFormat.None) query.Add("workFormat=" + (int)wf);
        if (options.MaxExperienceMonths is { } maxExp) query.Add("maxExperienceMonths=" + maxExp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (options.MinSalary is { } minSal) query.Add("minSalary=" + minSal.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (options.MaxSalary is { } maxSal) query.Add("maxSalary=" + maxSal.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(options.SortBy)) query.Add("sortBy=" + Uri.EscapeDataString(options.SortBy.Trim()));
        if (!string.IsNullOrWhiteSpace(options.SortOrder)) query.Add("sortOrder=" + Uri.EscapeDataString(options.SortOrder.Trim()));

        string url = "api/v1/vacancies?" + string.Join('&', query);
        return SendAsync(new HttpRequestMessage(HttpMethod.Get, url), Json.PagedResultVacancyDto, ct);
    }

    public Task<VacancySyncResponseDto> SyncVacanciesAsync(VacancySyncRequestDto request, CancellationToken ct = default) =>
        SendAsync(Post("api/v1/vacancies/sync", request, Json.VacancySyncRequestDto), Json.VacancySyncResponseDto, ct);

    public Task<RecommendationsResultDto> GetRecommendationsAsync(int limit = 20, CancellationToken ct = default) =>
        SendAsync(
            new HttpRequestMessage(HttpMethod.Get, $"api/v1/vacancies/recommendations?limit={limit}"),
            Json.RecommendationsResultDto,
            ct);

    public Task<MarketAnalyticsDto> GetMarketAnalyticsAsync(string? category = null, int months = 3, CancellationToken ct = default)
    {
        string url = $"api/v1/analytics?months={months}";
        if (!string.IsNullOrWhiteSpace(category))
        {
            url += "&category=" + Uri.EscapeDataString(category.Trim());
        }

        return SendAsync(new HttpRequestMessage(HttpMethod.Get, url), Json.MarketAnalyticsDto, ct);
    }

    public Task<SystemSettingsDto> GetSystemSettingsAsync(CancellationToken ct = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, "api/v1/admin/settings"), Json.SystemSettingsDto, ct);

    public Task<SystemSettingsDto> UpdateSystemSettingsAsync(UpdateSystemSettingsRequest request, CancellationToken ct = default) =>
        SendAsync(
            new HttpRequestMessage(HttpMethod.Put, "api/v1/admin/settings") { Content = JsonContent.Create(request, Json.UpdateSystemSettingsRequest) },
            Json.SystemSettingsDto,
            ct);

    public Task<VacancyDto> GetVacancyAsync(Guid id, CancellationToken ct = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, $"api/v1/vacancies/{id}"), Json.VacancyDto, ct);

    public Task<SiteSearchStatusDto> StartSiteSearchAsync(SiteSearchRequest request, CancellationToken ct = default) =>
        SendAsync(Post("api/v1/site-searches", request, Json.SiteSearchRequest), Json.SiteSearchStatusDto, ct);

    public Task<SiteSearchStatusDto> GetSiteSearchAsync(Guid id, CancellationToken ct = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, $"api/v1/site-searches/{id}"), Json.SiteSearchStatusDto, ct);

    public Task<MultiSiteSearchStatusDto> StartMultiSiteSearchAsync(MultiSiteSearchRequest request, CancellationToken ct = default) =>
        SendAsync(Post("api/v1/site-searches/batch", request, Json.MultiSiteSearchRequest), Json.MultiSiteSearchStatusDto, ct);

    public Task<MultiSiteSearchStatusDto> GetMultiSiteSearchAsync(Guid id, CancellationToken ct = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, $"api/v1/site-searches/batch/{id}"), Json.MultiSiteSearchStatusDto, ct);

    public async Task<IReadOnlyList<SavedVacancyDto>> GetSavedVacanciesAsync(CancellationToken ct = default) =>
        await SendAsync(new HttpRequestMessage(HttpMethod.Get, "api/v1/saved-vacancies"), Json.ListSavedVacancyDto, ct);

    public Task<SavedVacancyDto> SaveVacancyAsync(Guid vacancyId, string? notes = null, CancellationToken ct = default) =>
        SendAsync(
            Post("api/v1/saved-vacancies", new SaveVacancyRequest { VacancyId = vacancyId, Notes = notes }, Json.SaveVacancyRequest),
            Json.SavedVacancyDto,
            ct);

    public Task<SavedVacancyDto> UpdateSavedNotesAsync(Guid vacancyId, string? notes, CancellationToken ct = default) =>
        SendAsync(
            new HttpRequestMessage(HttpMethod.Put, $"api/v1/saved-vacancies/{vacancyId}")
            {
                Content = JsonContent.Create(
                    new UpdateSavedNotesRequest { Notes = notes },
                    Json.UpdateSavedNotesRequest)
            },
            Json.SavedVacancyDto,
            ct);

    public async Task UnsaveVacancyAsync(Guid vacancyId, CancellationToken ct = default)
    {
        using HttpResponseMessage response = await SendCoreAsync(new HttpRequestMessage(HttpMethod.Delete, $"api/v1/saved-vacancies/{vacancyId}"), ct);
    }

    public Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default) =>
        AuthenticateAsync(Post("api/v1/auth/login", request, Json.LoginRequest), ct);

    public Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default) =>
        AuthenticateAsync(Post("api/v1/auth/register", request, Json.RegisterRequest), ct);

    public Task<AuthResponse> RefreshTokenAsync(string refreshToken, CancellationToken ct = default) =>
        AuthenticateAsync(Post("api/v1/auth/refresh", new RefreshRequest { RefreshToken = refreshToken }, Json.RefreshRequest), ct);

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        try
        {
            string? refreshToken = await _tokens.GetRefreshTokenAsync(ct);
            if (!string.IsNullOrWhiteSpace(refreshToken))
            {
                using HttpRequestMessage logoutRequest = Post(
                    "api/v1/auth/logout",
                    new RefreshRequest { RefreshToken = refreshToken },
                    Json.RefreshRequest);
                ResolveRequestUri(logoutRequest);
                using HttpResponseMessage response = await _http.SendAsync(logoutRequest, ct);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ApiException)
        {
            // Best-effort: локальний вихід відбувається навіть без мережі чи при простроченому токені.
        }
        finally
        {
            await _tokens.ClearAsync(ct);
        }
    }

    public async Task<string?> GetProfileAddressAsync(CancellationToken ct = default)
    {
        try
        {
            UserAddressDto dto = await SendAsync(new HttpRequestMessage(HttpMethod.Get, "api/v1/profile/address"), Json.UserAddressDto, ct);
            return dto.Address;
        }
        catch (ApiException)
        {
            return null;
        }
    }

    public async Task SaveProfileAddressAsync(string address, CancellationToken ct = default)
    {
        HttpRequestMessage request = new(HttpMethod.Put, "api/v1/profile/address")
        {
            Content = JsonContent.Create(new UserAddressDto { Address = address }, Json.UserAddressDto)
        };
        await SendAsync(request, Json.UserAddressDto, ct);
    }

    public async Task<CoordinatesDto?> GetCoordinatesAsync(string address, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        try
        {
            string url = "api/v1/geo/coordinates?address=" + Uri.EscapeDataString(address.Trim());
            return await SendAsync(new HttpRequestMessage(HttpMethod.Get, url), Json.CoordinatesDto, ct);
        }
        catch (ApiException)
        {
            return null;
        }
    }

    public async Task<GeoSyncResponseDto?> SyncGeoCacheAsync(GeoSyncRequestDto request, CancellationToken ct = default)
    {
        try
        {
            HttpRequestMessage msg = Post("api/v1/geo/sync", request, Json.GeoSyncRequestDto);
            return await SendAsync(msg, Json.GeoSyncResponseDto, ct);
        }
        catch (ApiException)
        {
            return null;
        }
    }

    public Task<UserProgressBackupDto> ExportProgressAsync(CancellationToken ct = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, "api/v1/profile/progress"), Json.UserProgressBackupDto, ct);

    public Task<ImportProgressResultDto> ImportProgressAsync(UserProgressBackupDto backup, CancellationToken ct = default) =>
        SendAsync(
            Post("api/v1/profile/progress", backup, Json.UserProgressBackupDto),
            Json.ImportProgressResultDto,
            ct);

    public async Task<UserStatsDto?> GetPersonalStatsAsync(CancellationToken ct = default)
    {
        try
        {
            return await SendAsync(new HttpRequestMessage(HttpMethod.Get, "api/v1/profile/stats"), Json.UserStatsDto, ct);
        }
        catch (ApiException)
        {
            return null;
        }
    }

    public async Task<bool> RecordSearchAsync(string query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return false;
        }

        try
        {
            using HttpResponseMessage response = await SendCoreAsync(
                Post("api/v1/profile/searches", new RecordSearchRequest { Query = query.Trim() }, Json.RecordSearchRequest),
                ct);
            return response.IsSuccessStatusCode;
        }
        catch (ApiException)
        {
            return false;
        }
    }

    public async Task<bool> ClearSearchHistoryAsync(CancellationToken ct = default)
    {
        try
        {
            using HttpResponseMessage response = await SendCoreAsync(new HttpRequestMessage(HttpMethod.Delete, "api/v1/profile/searches"), ct);
            return response.IsSuccessStatusCode;
        }
        catch (ApiException)
        {
            return false;
        }
    }

    public async Task<bool> RecordVacancyViewAsync(Guid vacancyId, CancellationToken ct = default)
    {
        if (vacancyId == Guid.Empty)
        {
            return false;
        }

        try
        {
            using HttpResponseMessage response = await SendCoreAsync(
                Post("api/v1/profile/views", new RecordVacancyViewRequest { VacancyId = vacancyId }, Json.RecordVacancyViewRequest),
                ct);
            return response.IsSuccessStatusCode;
        }
        catch (ApiException)
        {
            return false;
        }
    }

    public async Task<bool> UnmarkVacancyViewAsync(Guid vacancyId, CancellationToken ct = default)
    {
        if (vacancyId == Guid.Empty)
        {
            return false;
        }

        try
        {
            using HttpResponseMessage response = await SendCoreAsync(
                new HttpRequestMessage(HttpMethod.Delete, $"api/v1/profile/views/{vacancyId}"),
                ct);
            return response.IsSuccessStatusCode;
        }
        catch (ApiException)
        {
            return false;
        }
    }

    public async IAsyncEnumerable<AiStreamEvent> SendAiMessageAsync(Guid? sessionId, string text, [EnumeratorCancellation] CancellationToken ct = default)
    {
        HttpRequestMessage request = Post(
            "api/v1/ai-consultant/messages",
            new AiMessageRequest { SessionId = sessionId, Text = text },
            Json.AiMessageRequest);

        await foreach (AiStreamEvent streamEvent in ReadEventsAsync(request, ct))
        {
            yield return streamEvent;
        }
    }

    public async Task DeleteAiSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        using HttpResponseMessage response = await SendCoreAsync(new HttpRequestMessage(HttpMethod.Delete, $"api/v1/ai-consultant/sessions/{sessionId}"), ct);
    }

    public async IAsyncEnumerable<AiStreamEvent> AnalyzeVacanciesAsync(IReadOnlyList<Guid> vacancyIds, [EnumeratorCancellation] CancellationToken ct = default)
    {
        HttpRequestMessage request = Post(
            "api/v1/ai-consultant/analyze",
            new AiAnalyzeRequest { VacancyIds = vacancyIds },
            Json.AiAnalyzeRequest);

        await foreach (AiStreamEvent streamEvent in ReadEventsAsync(request, ct))
        {
            yield return streamEvent;
        }
    }

    public async Task<ServerHealthCheckResult> CheckServerHealthAsync(Uri baseAddress, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        Uri normalized = ApiEndpointUrl.EnsureTrailingSlash(baseAddress);
        Uri probeUri = new(normalized, "api/v1/vacancies?page=1&pageSize=1");

        using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(HealthCheckTimeout);

        using HttpRequestMessage request = new(HttpMethod.Get, probeUri);
        request.Options.Set(AuthHeaderHandler.SkipAuthOptionKey, true);
        request.Headers.Accept.ParseAdd("application/json");

        try
        {
            using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeoutCts.Token);
            if (!response.IsSuccessStatusCode)
            {
                return new ServerHealthCheckResult(false, $"Сервер відповів із кодом {(int)response.StatusCode}. За цією адресою не знайдено Waterfall API.");
            }

            string? mediaType = response.Content.Headers.ContentType?.MediaType;
            if (!string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            {
                return new ServerHealthCheckResult(false, "За цією адресою не знайдено Waterfall API (отримано не JSON-відповідь).");
            }

            await using Stream body = await response.Content.ReadAsStreamAsync(timeoutCts.Token);
            using JsonDocument doc = await JsonDocument.ParseAsync(body, cancellationToken: timeoutCts.Token);
            JsonElement root = doc.RootElement;
            bool looksLikeWaterfallApi =
                root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("items", out JsonElement items) && items.ValueKind == JsonValueKind.Array &&
                root.TryGetProperty("totalCount", out JsonElement totalCount) && totalCount.ValueKind == JsonValueKind.Number &&
                root.TryGetProperty("page", out JsonElement page) && page.ValueKind == JsonValueKind.Number;

            if (!looksLikeWaterfallApi)
            {
                return new ServerHealthCheckResult(false, "Сервер повернув невідомий формат відповіді — це не Waterfall API.");
            }

            return new ServerHealthCheckResult(true, "Сервер доступний.");
        }
        catch (JsonException)
        {
            return new ServerHealthCheckResult(false, "За цією адресою не знайдено Waterfall API (некоректний JSON).");
        }
        catch (HttpRequestException)
        {
            return new ServerHealthCheckResult(false, "Не вдалося з'єднатися з сервером. Перевірте адресу та чи запущено API.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ServerHealthCheckResult(false, "Сервер не відповів вчасно.");
        }
    }

    /// <summary>
    /// Читає SSE-потік (text/event-stream) і перетворює кожну подію на типізовану модель.
    /// </summary>
    private async IAsyncEnumerable<AiStreamEvent> ReadEventsAsync(HttpRequestMessage request, [EnumeratorCancellation] CancellationToken ct)
    {
        using HttpResponseMessage response = await SendStreamingCoreAsync(request, ct).ConfigureAwait(false);
        using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);

        // SseParser (System.Net.ServerSentEvents) сам дотримується фреймінгу: багаторядкові data:,
        // коментарі (": keep-alive") ігноруються, подія віддається на порожньому рядку.
        SseParser<string> parser = SseParser.Create(stream);
        await foreach (SseItem<string> item in parser.EnumerateAsync(ct).ConfigureAwait(false))
        {
            AiStreamEvent? streamEvent = ParseEvent(item, response.StatusCode);
            if (streamEvent is not null)
            {
                yield return streamEvent;
            }
        }
    }

    /// <summary>
    /// Розбирає подію за назвою; невідомі типи пропускаються (новий сервер — старий клієнт).
    /// </summary>
    private static AiStreamEvent? ParseEvent(SseItem<string> item, HttpStatusCode status)
    {
        try
        {
            return item.EventType switch
            {
                "meta" => JsonSerializer.Deserialize(item.Data, Json.AiMetaEvent),
                "vacancies" => JsonSerializer.Deserialize(item.Data, Json.AiVacanciesEvent),
                "delta" => JsonSerializer.Deserialize(item.Data, Json.AiDeltaEvent),
                "done" => JsonSerializer.Deserialize(item.Data, Json.AiDoneEvent),
                "error" => JsonSerializer.Deserialize(item.Data, Json.AiErrorEvent),
                "relevance" => JsonSerializer.Deserialize(item.Data, Json.AiRelevanceEvent),
                _ => null
            };
        }
        catch (JsonException ex)
        {
            throw new ApiException(status, null, "Сервер повернув некоректну відповідь.", ex);
        }
    }

    /// <summary>
    /// Як <see cref="SendCoreAsync"/>, але з <see cref="HttpCompletionOption.ResponseHeadersRead"/>,
    /// щоб тіло SSE читалося в міру надходження, а не після завершення відповіді.
    /// </summary>
    private async Task<HttpResponseMessage> SendStreamingCoreAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (_endpoints?.IsOfflineMode == true)
        {
            request.Dispose();
            throw new ApiException(null, null, "Увімкнено офлайн-режим (без підключення до сервера).");
        }

        ResolveRequestUri(request);
        HttpResponseMessage response;
        try
        {
            using (request)
            {
                response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            }
        }
        catch (HttpRequestException ex)
        {
            throw new ApiException(null, null, "Не вдалося з'єднатися з сервером. Перевірте, чи запущено API.", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new ApiException(null, null, "Сервер не відповів вчасно.", ex);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            ApiError? error = await TryReadErrorAsync(response, ct);
            throw new AiConsultantException(
                response.StatusCode,
                error,
                !string.IsNullOrWhiteSpace(error?.Message) ? error.Message : DefaultAiMessage(response.StatusCode),
                string.IsNullOrWhiteSpace(error?.Code) ? DefaultAiCode(response.StatusCode) : error.Code);
        }
    }

    private static string? DefaultAiCode(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => "UNAUTHORIZED",
        HttpStatusCode.Forbidden => "FORBIDDEN",
        HttpStatusCode.NotFound => "NOT_FOUND",
        HttpStatusCode.TooManyRequests => AiConsultantException.RateLimitedCode,
        HttpStatusCode.ServiceUnavailable => AiConsultantException.LlmUnavailableCode,
        _ => null
    };

    private static string DefaultAiMessage(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => "Потрібно увійти в обліковий запис.",
        HttpStatusCode.Forbidden => "ШІ-консультант доступний лише користувачам із роллю «Шукач роботи».",
        HttpStatusCode.NotFound => "Сесію діалогу не знайдено.",
        HttpStatusCode.TooManyRequests => "Перевищено ліміт запитів до ШІ-консультанта. Спробуйте пізніше.",
        HttpStatusCode.ServiceUnavailable => "ШІ-консультант тимчасово недоступний. Скористайтеся звичайним пошуком у каталозі.",
        _ => $"Сервер повернув помилку {(int)status}."
    };

    private async Task<AuthResponse> AuthenticateAsync(HttpRequestMessage request, CancellationToken ct)
    {
        AuthResponse response = await SendAsync(request, Json.AuthResponse, ct);
        await _tokens.SetTokenAsync(response.Token, ct);
        if (!string.IsNullOrWhiteSpace(response.RefreshToken))
        {
            await _tokens.SetRefreshTokenAsync(response.RefreshToken, ct);
        }

        return response;
    }

    private static HttpRequestMessage Post<TBody>(string url, TBody body, JsonTypeInfo<TBody> typeInfo) =>
        new(HttpMethod.Post, url) { Content = JsonContent.Create(body, typeInfo) };

    private async Task<T> SendAsync<T>(HttpRequestMessage request, JsonTypeInfo<T> typeInfo, CancellationToken ct)
    {
        using HttpResponseMessage response = await SendCoreAsync(request, ct);
        try
        {
            return await response.Content.ReadFromJsonAsync(typeInfo, ct)
                ?? throw new ApiException(response.StatusCode, null, "Сервер повернув порожню відповідь.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // InvalidOperationException — невідоме кодування в Content-Type (напр. сторінка captive portal).
            throw new ApiException(response.StatusCode, null, "Сервер повернув некоректну відповідь.", ex);
        }
    }

    /// <summary>
    /// Надсилає запит і повертає лише успішну відповідь; усе інше перетворює на <see cref="ApiException"/>.
    /// На 401 від не-auth ендпоінта один раз оновлює access-JWT за refresh-токеном (THR-02)
    /// і повторює вихідний запит; після невдачі токени очищуються.
    /// Скасування через <paramref name="ct"/> не перехоплюється — це не помилка.
    /// </summary>
    private async Task<HttpResponseMessage> SendCoreAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (_endpoints?.IsOfflineMode == true)
        {
            request.Dispose();
            throw new ApiException(null, null, "Увімкнено офлайн-режим (без підключення до сервера).");
        }

        // Клонуємо заздалегідь: перша відправка володіє оригіналом і знищує його.
        HttpRequestMessage? retry = IsAuthEndpoint(request.RequestUri)
            ? null
            : await CloneRequestAsync(request, ct);

        HttpResponseMessage response = await SendOnceAsync(request, ct);
        if (response.IsSuccessStatusCode || response.StatusCode != HttpStatusCode.Unauthorized
            || retry is null)
        {
            retry?.Dispose();
            return await EnsureSuccessAsync(response, ct);
        }

        response.Dispose();
        if (!await TryRefreshAsync(ct))
        {
            retry.Dispose();
            throw new ApiException(HttpStatusCode.Unauthorized, null, DefaultMessage(HttpStatusCode.Unauthorized));
        }

        return await EnsureSuccessAsync(await SendOnceAsync(retry, ct), ct);
    }

    private async Task<HttpResponseMessage> SendOnceAsync(HttpRequestMessage request, CancellationToken ct)
    {
        ResolveRequestUri(request);
        try
        {
            using (request)
            {
                return await _http.SendAsync(request, ct);
            }
        }
        catch (HttpRequestException ex)
        {
            throw new ApiException(null, null, "Не вдалося з'єднатися з сервером. Перевірте, чи запущено API.", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            // HttpClient.Timeout сигналізує через TaskCanceledException без скасування ct.
            throw new ApiException(null, null, "Сервер не відповів вчасно.", ex);
        }
    }

    private async Task<HttpResponseMessage> EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            ApiError? error = await TryReadErrorAsync(response, ct);
            string message = !string.IsNullOrWhiteSpace(error?.Message)
                ? error.Message
                : DefaultMessage(response.StatusCode);
            throw new ApiException(response.StatusCode, error, message);
        }
    }

    // Шляхи запитів відносні ("api/v1/..."), тож шукаємо без початкового слеша.
    private static bool IsAuthEndpoint(Uri? uri) =>
        uri?.OriginalString.Contains("api/v1/auth/", StringComparison.OrdinalIgnoreCase) == true;

    private static async Task<HttpRequestMessage> CloneRequestAsync(HttpRequestMessage request, CancellationToken ct)
    {
        HttpRequestMessage clone = new(request.Method, request.RequestUri);
        foreach (var header in request.Headers)
        {
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        if (request.Content is not null)
        {
            byte[] body = await request.Content.ReadAsByteArrayAsync(ct);
            clone.Content = new ByteArrayContent(body);
            foreach (var header in request.Content.Headers)
            {
                clone.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        clone.Version = request.Version;
        return clone;
    }

    private async Task<bool> TryRefreshAsync(CancellationToken ct)
    {
        await _refreshLock.WaitAsync(ct);
        try
        {
            string? refreshToken = await _tokens.GetRefreshTokenAsync(ct);
            if (string.IsNullOrWhiteSpace(refreshToken))
            {
                return false;
            }

            try
            {
                await AuthenticateAsync(
                    Post("api/v1/auth/refresh", new RefreshRequest { RefreshToken = refreshToken }, Json.RefreshRequest), ct);
                return true;
            }
            catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
            {
                await _tokens.ClearAsync(ct);
                return false;
            }
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private static async Task<ApiError?> TryReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            ApiErrorResponse? envelope = await response.Content.ReadFromJsonAsync(Json.ApiErrorResponse, ct);
            return envelope?.Error;
        }
        catch (JsonException)
        {
            // Порожнє тіло (напр. 401 від JwtBearer), HTML від проксі або не наш формат.
            return null;
        }
        catch (InvalidOperationException)
        {
            // Невідоме кодування в Content-Type (напр. сторінка проксі в windows-1251).
            return null;
        }
    }

    private void ResolveRequestUri(HttpRequestMessage request)
    {
        if (request.RequestUri is { IsAbsoluteUri: false } relative && _endpoints is not null)
        {
            request.RequestUri = new Uri(_endpoints.BaseAddress, relative);
        }
    }

    private static string DefaultMessage(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => "Потрібно увійти в обліковий запис.",
        HttpStatusCode.Forbidden => "Недостатньо прав для цієї дії.",
        HttpStatusCode.NotFound => "Ресурс не знайдено.",
        HttpStatusCode.TooManyRequests => "Забагато спроб. Спробуйте пізніше.",
        _ => $"Сервер повернув помилку {(int)status}."
    };
}
