// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: тести GetVacancy, порожньої/зіпсованої відповіді, кодів помилок, тайм-ауту, префікса адреси API і невідомого кодування (Lab 06); перевірено: dotnet test, звіт покриття, тести кодування падали до виправлення.

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Waterfall.Client;
using Waterfall.Client.Extensions;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.Analytics;
using Waterfall.Client.Models.Auth;
using Waterfall.Client.Models.SiteSearch;
using Waterfall.Client.Models.Vacancies;

namespace Waterfall.Client.Tests;

/// <summary>
/// Тести шлюзу через справжню DI-реєстрацію (AddWaterfallClient); підмінено лише мережевий обробник.
/// </summary>
public class HttpGatewayServiceTests
{
    private readonly StubHandler _server = new();
    private readonly InMemoryTokenStore _tokens;
    private readonly IHttpGatewayService _gateway;

    public HttpGatewayServiceTests()
    {
        ServiceCollection services = new();
        // Без кінцевого "/" навмисно: реєстрація мусить його додати.
        services.AddWaterfallClient<InMemoryTokenStore>(new Uri("http://api.test:3000"));
        services.ConfigureAll<HttpClientFactoryOptions>(o =>
            o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = _server));

        ServiceProvider provider = services.BuildServiceProvider();
        _tokens = (InMemoryTokenStore)provider.GetRequiredService<IAuthTokenStore>();
        _gateway = provider.GetRequiredService<IHttpGatewayService>();
    }

    [Fact]
    public async Task GetVacancies_BuildsQueryAndParsesPageWithNumericEnums()
    {
        _server.Respond(HttpStatusCode.OK, """
            {
              "items": [{
                "id": "11111111-1111-1111-1111-111111111111",
                "title": "Senior .NET", "company": "Genesis",
                "source": 3, "skills": ["C#", "Kafka"],
                "isActive": false, "isSaved": true, "salaryMin": 4000
              }],
              "totalCount": 21, "page": 2, "pageSize": 10,
              "totalPages": 3, "hasPreviousPage": true, "hasNextPage": true
            }
            """);

        var page = await _gateway.GetVacanciesAsync("  C# & .NET  ", page: 2, pageSize: 10);

        Assert.Equal("http://api.test:3000/api/v1/vacancies?page=2&pageSize=10&search=C%23%20%26%20.NET",
            _server.Requests.Single().Uri);
        VacancyDto vacancy = Assert.Single(page.Items);
        Assert.Equal(JobSource.Djinni, vacancy.Source);
        Assert.Equal(["C#", "Kafka"], vacancy.Skills);
        Assert.False(vacancy.IsActive);
        Assert.True(vacancy.IsSaved);
        Assert.Equal(4000m, vacancy.SalaryMin);
        Assert.True(page.HasNextPage);
        Assert.Equal(21, page.TotalCount);
    }

    [Fact]
    public async Task GetVacancies_DeserializesStaleCacheMetadata()
    {
        _server.Respond(HttpStatusCode.OK, """
            {
              "items": [], "totalCount": 0, "page": 1, "pageSize": 20,
              "isStaleCache": true, "lastRefreshedAt": "2026-12-05T09:30:00+00:00"
            }
            """);

        var page = await _gateway.GetVacanciesAsync(null, page: 1, pageSize: 20);

        Assert.True(page.IsStaleCache);
        Assert.Equal(DateTimeOffset.Parse("2026-12-05T09:30:00+00:00"), page.LastRefreshedAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task GetVacancies_BlankSearch_OmitsSearchParameter(string? search)
    {
        _server.Respond(HttpStatusCode.OK, """{ "items": [] }""");

        await _gateway.GetVacanciesAsync(search, page: 1, pageSize: 20);

        Assert.Equal("http://api.test:3000/api/v1/vacancies?page=1&pageSize=20", _server.Requests.Single().Uri);
    }

    [Fact]
    public async Task GetRecommendations_DeserializesResultAndPassesLimit()
    {
        _server.Respond(HttpStatusCode.OK, """
            {
              "items": [{ "id": "11111111-1111-1111-1111-111111111111", "title": "Python Dev", "source": "Djinni" }],
              "savedCount": 2,
              "basisKeywords": ["Python"],
              "basisSearches": ["Django"]
            }
            """);

        RecommendationsResultDto result = await _gateway.GetRecommendationsAsync(limit: 15);

        Assert.Equal("http://api.test:3000/api/v1/vacancies/recommendations?limit=15", _server.Requests.Single().Uri);
        Assert.Equal(2, result.SavedCount);
        Assert.Equal(["Python"], result.BasisKeywords);
        Assert.Equal(["Django"], result.BasisSearches);
        Assert.Single(result.Items);
    }

    [Fact]
    public async Task GetMarketAnalytics_DeserializesResultAndPassesQueryParams()
    {
        _server.Respond(HttpStatusCode.OK, """
            {
              "totalVacancies": 15,
              "hasEnoughData": true,
              "primaryCurrency": "USD",
              "averageSalary": 3100,
              "salaryTransparencyPercent": 80.0,
              "entryLevelPercent": 26.7,
              "entryLevelCount": 4,
              "salariesByGrade": [{ "grade": "Middle (1–3 р.)", "averageSalary": 2800, "minSalary": 2000, "maxSalary": 3500, "vacanciesCount": 8, "currency": "USD" }],
              "topPayingTechnologies": [{ "name": "Go", "averageSalary": 4200, "vacanciesCount": 3, "currency": "USD" }],
              "workFormats": [{ "name": "Віддалено", "count": 10, "sharePercent": 66.7 }],
              "topCities": [{ "name": "Київ", "count": 9, "sharePercent": 60.0 }],
              "sources": [{ "name": "Djinni", "count": 8, "sharePercent": 53.3 }],
              "topCompanies": [{ "name": "Genesis", "count": 3, "sharePercent": 20.0 }],
              "publicationsByMonth": [{ "year": 2026, "month": 10, "count": 5 }, { "year": 2026, "month": 11, "count": 10 }],
              "mostDemandedTechnologies": [{ "name": "Python", "count": 11, "sharePercent": 73.3 }],
              "sampleTruncated": true,
              "availableCategories": ["Backend"]
            }
            """);

        MarketAnalyticsDto result = await _gateway.GetMarketAnalyticsAsync(category: "Backend", months: 6);

        Assert.Equal("http://api.test:3000/api/v1/analytics?months=6&category=Backend", _server.Requests.Single().Uri);
        Assert.True(result.HasEnoughData);
        Assert.Equal(15, result.TotalVacancies);
        Assert.Equal(3100m, result.AverageSalary);
        Assert.Equal(80.0, result.SalaryTransparencyPercent);
        Assert.Single(result.SalariesByGrade);
        Assert.Single(result.TopPayingTechnologies);
        Assert.Single(result.WorkFormats);
        Assert.Single(result.TopCities);
        Assert.Single(result.Sources);
        Assert.Single(result.TopCompanies);
        Assert.Equal(2, result.PublicationsByMonth.Count);
        Assert.Equal(10, result.PublicationsByMonth[1].Count);
        Assert.Single(result.MostDemandedTechnologies);
        Assert.Equal("Python", result.MostDemandedTechnologies[0].Name);
        Assert.True(result.SampleTruncated);
    }

    [Fact]
    public async Task ErrorEnvelope_BecomesApiExceptionWithServerMessage()
    {
        _server.Respond(HttpStatusCode.Conflict, """
            { "error": { "code": "CONFLICT", "message": "Вакансію вже збережено.", "details": [], "request_id": "req-1" } }
            """);

        ApiException ex = await Assert.ThrowsAsync<ApiException>(() =>
            _gateway.SaveVacancyAsync(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Conflict, ex.StatusCode);
        Assert.Equal("CONFLICT", ex.Error?.Code);
        Assert.Equal("req-1", ex.Error?.RequestId);
        Assert.Equal("Вакансію вже збережено.", ex.Message);
    }

    [Fact]
    public async Task ValidationError_ExposesFieldDetails()
    {
        _server.Respond(HttpStatusCode.BadRequest, """
            { "error": { "code": "VALIDATION_ERROR", "message": "Невалідні дані.",
              "details": [{ "field": "password", "message": "Мінімум 12 символів", "provided_value": null }] } }
            """);

        ApiException ex = await Assert.ThrowsAsync<ApiException>(() =>
            _gateway.RegisterAsync(new RegisterRequest { Email = "a@b.c", Password = "short" }));

        var detail = Assert.Single(ex.Error!.Details);
        Assert.Equal("password", detail.Field);
        Assert.Null(await _tokens.GetTokenAsync());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "", "Потрібно увійти в обліковий запис.")]
    [InlineData(HttpStatusCode.BadGateway, "<html>proxy</html>", "Сервер повернув помилку 502.")]
    [InlineData(HttpStatusCode.InternalServerError, "null", "Сервер повернув помилку 500.")]
    public async Task ErrorWithoutEnvelope_FallsBackToStatusMessage(HttpStatusCode status, string body, string expected)
    {
        _server.Respond(status, body, body.StartsWith('<') ? "text/html" : "application/json");

        ApiException ex = await Assert.ThrowsAsync<ApiException>(() => _gateway.GetSavedVacanciesAsync());

        Assert.Equal(status, ex.StatusCode);
        Assert.Null(ex.Error);
        Assert.Equal(expected, ex.Message);
    }

    [Fact]
    public async Task ServerUnreachable_BecomesApiExceptionWithoutStatus()
    {
        _server.Throw(new HttpRequestException("connection refused"));

        ApiException ex = await Assert.ThrowsAsync<ApiException>(() => _gateway.GetVacanciesAsync(null, 1, 10));

        Assert.Null(ex.StatusCode);
        Assert.IsType<HttpRequestException>(ex.InnerException);
    }

    [Fact]
    public async Task CallerCancellation_IsNotWrapped()
    {
        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _gateway.GetVacanciesAsync(null, 1, 10, cts.Token));
    }

    /// <summary>
    /// Сторінка помилки проксі з кодуванням, якого .NET не знає без CodePagesEncodingProvider:
    /// ReadFromJsonAsync кидає InvalidOperationException, і вона не повинна вилетіти повз ApiException
    /// (viewmodels ловлять лише ApiException, решта роняє команду).
    /// </summary>
    [Theory]
    [InlineData("text/html; charset=windows-1251")]
    [InlineData("application/json; charset=bogus")]
    public async Task ErrorBodyWithUnsupportedCharset_FallsBackToStatusMessage(string contentType)
    {
        _server.RespondRaw(HttpStatusCode.BadGateway, "<html>502 Bad Gateway</html>", contentType);

        ApiException ex = await Assert.ThrowsAsync<ApiException>(() => _gateway.GetVacanciesAsync(null, 1, 10));

        Assert.Equal(HttpStatusCode.BadGateway, ex.StatusCode);
        Assert.Equal("Сервер повернув помилку 502.", ex.Message);
    }

    [Fact]
    public async Task HttpClientTimeout_BecomesApiException_UnlikeCallerCancellation()
    {
        // HttpClient.Timeout кидає TaskCanceledException, хоча токен виклику не скасовано.
        _server.Throw(new TaskCanceledException("timeout"));

        ApiException ex = await Assert.ThrowsAsync<ApiException>(() => _gateway.GetVacanciesAsync(null, 1, 10));

        Assert.Null(ex.StatusCode);
        Assert.Equal("Сервер не відповів вчасно.", ex.Message);
    }

    [Fact]
    public async Task Login_StoresToken_SubsequentRequestsSendBearer_LogoutStops()
    {
        Assert.Null(await LastAuthHeaderAfterCatalogCall());

        _server.Respond(HttpStatusCode.OK, """
            { "token": "jwt-abc", "expiresAt": "2026-10-11T12:15:00Z",
              "userId": "22222222-2222-2222-2222-222222222222", "email": "kosta@ukma.edu.ua", "role": 1 }
            """);
        AuthResponse auth = await _gateway.LoginAsync(new LoginRequest { Email = "kosta@ukma.edu.ua", Password = "pw" });

        Assert.Equal(UserRole.Analyst, auth.Role);
        Assert.Equal("Bearer jwt-abc", await LastAuthHeaderAfterCatalogCall());

        await _gateway.LogoutAsync();
        Assert.Null(await LastAuthHeaderAfterCatalogCall());
    }

    [Fact]
    public async Task Login_StoresRefreshToken()
    {
        _server.Respond(HttpStatusCode.OK, """
            { "token": "jwt-1", "refreshToken": "rt-1",
              "userId": "22222222-2222-2222-2222-222222222222", "email": "kosta@ukma.edu.ua", "role": 1 }
            """);

        AuthResponse auth = await _gateway.LoginAsync(new LoginRequest { Email = "kosta@ukma.edu.ua", Password = "pw" });

        Assert.Equal("rt-1", auth.RefreshToken);
        Assert.Equal("rt-1", await _tokens.GetRefreshTokenAsync());
    }

    [Fact]
    public async Task Unauthorized_TriggersRefreshAndRetriesRequest()
    {
        _tokens.Token = "expired-jwt";
        _tokens.RefreshToken = "rt-1";
        _server.RespondSequence(
            StubHandler.Json(HttpStatusCode.Unauthorized, """{ "error": { "code": "UNAUTHORIZED", "message": "x" } }"""),
            StubHandler.Json(HttpStatusCode.OK, """{ "token": "jwt-2", "refreshToken": "rt-2" }"""),
            StubHandler.Json(HttpStatusCode.OK, """{ "items": [] }"""));

        var page = await _gateway.GetVacanciesAsync(null, 1, 10);

        Assert.Empty(page.Items);
        Assert.Equal(3, _server.Requests.Count);
        Assert.Equal("http://api.test:3000/api/v1/auth/refresh", _server.Requests[1].Uri);
        Assert.Contains("rt-1", _server.Requests[1].Body);
        Assert.Equal("Bearer jwt-2", _server.Requests[2].Authorization);
        Assert.Equal("jwt-2", _tokens.Token);
        Assert.Equal("rt-2", _tokens.RefreshToken);
    }

    [Fact]
    public async Task Unauthorized_WhenRefreshFails_ClearsTokensAndThrows()
    {
        _tokens.Token = "expired-jwt";
        _tokens.RefreshToken = "bad-rt";
        _server.RespondSequence(
            StubHandler.Json(HttpStatusCode.Unauthorized, """{ "error": { "code": "UNAUTHORIZED", "message": "x" } }"""),
            StubHandler.Json(HttpStatusCode.Unauthorized, """{ "error": { "code": "UNAUTHORIZED", "message": "bad" } }"""));

        ApiException ex = await Assert.ThrowsAsync<ApiException>(() => _gateway.GetVacanciesAsync(null, 1, 10));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
        Assert.Null(_tokens.Token);
        Assert.Null(_tokens.RefreshToken);
    }

    [Fact]
    public async Task Logout_SendsRefreshTokenAndClearsTokens()
    {
        _tokens.Token = "jwt-1";
        _tokens.RefreshToken = "rt-1";
        _server.Respond(HttpStatusCode.NoContent, string.Empty);

        await _gateway.LogoutAsync();

        StubHandler.Recorded request = Assert.Single(_server.Requests);
        Assert.Equal("http://api.test:3000/api/v1/auth/logout", request.Uri);
        Assert.Contains("rt-1", request.Body);
        Assert.Null(_tokens.Token);
        Assert.Null(_tokens.RefreshToken);
    }

    [Fact]
    public async Task Register_SendsRoleAsName()
    {
        // Сервер (JsonStringEnumConverter) приймає й віддає перелічення назвою: "Analyst", "Djinni".
        _server.Respond(HttpStatusCode.Created, """{ "token": "t", "role": "Analyst" }""");

        await _gateway.RegisterAsync(new RegisterRequest { Email = "a@b.c", Password = "longpassword1", Role = UserRole.Analyst });

        StubHandler.Recorded request = _server.Requests.Single();
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("http://api.test:3000/api/v1/auth/register", request.Uri);
        Assert.Contains("\"role\":\"Analyst\"", request.Body);
        Assert.Contains("\"email\":\"a@b.c\"", request.Body);
    }

    [Fact]
    public async Task GetVacancies_ParsesSourceAsName()
    {
        _server.Respond(HttpStatusCode.OK, """
            { "items": [{ "id": "11111111-1111-1111-1111-111111111111",
              "title": "Senior .NET", "company": "Genesis", "source": "Djinni" }],
              "totalCount": 1, "page": 1, "pageSize": 10,
              "totalPages": 1, "hasPreviousPage": false, "hasNextPage": false }
            """);

        var page = await _gateway.GetVacanciesAsync(null, 1, 10);

        Assert.Equal(JobSource.Djinni, Assert.Single(page.Items).Source);
    }

    [Fact]
    public async Task GetVacancy_ReturnsItem()
    {
        Guid id = Guid.Parse("44444444-4444-4444-4444-444444444444");
        _server.Respond(HttpStatusCode.OK, """
            { "id": "44444444-4444-4444-4444-444444444444",
              "title": "Senior .NET", "company": "Genesis", "source": "Djinni" }
            """);

        VacancyDto vacancy = await _gateway.GetVacancyAsync(id);

        Assert.Equal($"http://api.test:3000/api/v1/vacancies/{id}", _server.Requests.Single().Uri);
        Assert.Equal((id, "Senior .NET", JobSource.Djinni), (vacancy.Id, vacancy.Title, vacancy.Source));
    }

    [Fact]
    public async Task GetVacancy_NullBody_ThrowsEmptyResponse()
    {
        _server.Respond(HttpStatusCode.OK, "null");

        ApiException ex = await Assert.ThrowsAsync<ApiException>(() => _gateway.GetVacancyAsync(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.OK, ex.StatusCode);
        Assert.Null(ex.Error);
        Assert.Equal("Сервер повернув порожню відповідь.", ex.Message);
    }

    [Fact]
    public async Task GetVacancy_MalformedJson_ThrowsInvalidResponse()
    {
        _server.Respond(HttpStatusCode.OK, "{oops");

        ApiException ex = await Assert.ThrowsAsync<ApiException>(() => _gateway.GetVacancyAsync(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.OK, ex.StatusCode);
        Assert.Equal("Сервер повернув некоректну відповідь.", ex.Message);
        Assert.IsType<JsonException>(ex.InnerException);
    }

    /// <summary>
    /// Captive portal (Wi-Fi з авторизацією) відповідає 200 зі своєю HTML-сторінкою в будь-якому кодуванні.
    /// </summary>
    [Fact]
    public async Task SuccessBodyWithUnsupportedCharset_ThrowsInvalidResponse()
    {
        _server.RespondRaw(HttpStatusCode.OK, "<html>Увійдіть у Wi-Fi</html>", "text/html; charset=windows-1251");

        ApiException ex = await Assert.ThrowsAsync<ApiException>(() => _gateway.GetVacancyAsync(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.OK, ex.StatusCode);
        Assert.Equal("Сервер повернув некоректну відповідь.", ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "Недостатньо прав для цієї дії.")]
    [InlineData(HttpStatusCode.NotFound, "Ресурс не знайдено.")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "Сервер повернув помилку 503.")]
    public async Task ErrorStatus_MapsToDefaultMessage(HttpStatusCode status, string expected)
    {
        _server.Respond(status, "");

        ApiException ex = await Assert.ThrowsAsync<ApiException>(() => _gateway.GetSavedVacanciesAsync());

        Assert.Equal(status, ex.StatusCode);
        Assert.Null(ex.Error);
        Assert.Equal(expected, ex.Message);
    }

    /// <summary>
    /// API за зворотним проксі з префіксом шляху: без доданого "/" HttpClient відкинув би "waterfall"
    /// з BaseAddress і пішов би на http://api.test:3000/api/v1/...; зайвого "//" теж бути не повинно.
    /// </summary>
    [Theory]
    [InlineData("http://api.test:3000/waterfall")]
    [InlineData("http://api.test:3000/waterfall/")]
    public async Task BaseAddress_WithPathPrefix_KeepsPrefixWithSingleSlash(string baseAddress)
    {
        var server = new StubHandler();
        ServiceCollection services = new();
        services.AddWaterfallClient<InMemoryTokenStore>(new Uri(baseAddress));
        services.ConfigureAll<HttpClientFactoryOptions>(o =>
            o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = server));
        IHttpGatewayService gateway = services.BuildServiceProvider().GetRequiredService<IHttpGatewayService>();
        server.Respond(HttpStatusCode.OK, """{ "items": [] }""");

        await gateway.GetVacanciesAsync(null, page: 1, pageSize: 20);

        Assert.Equal("http://api.test:3000/waterfall/api/v1/vacancies?page=1&pageSize=20", server.Requests.Single().Uri);
    }

    [Fact]
    public async Task Unsave_DeletesByVacancyId()
    {
        Guid vacancyId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        _server.Respond(HttpStatusCode.NoContent, "");

        await _gateway.UnsaveVacancyAsync(vacancyId);

        StubHandler.Recorded request = _server.Requests.Single();
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.Equal($"http://api.test:3000/api/v1/saved-vacancies/{vacancyId}", request.Uri);
    }

    [Fact]
    public async Task UpdateSavedNotes_PutsJsonBodyAndParsesUpdatedDto()
    {
        Guid vacancyId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        _server.Respond(HttpStatusCode.OK, $$"""
            {
              "id": "{{vacancyId}}", "vacancyId": "{{vacancyId}}",
              "notes": "Updated note", "savedAt": "2026-01-02T03:04:05+00:00"
            }
            """);

        Waterfall.Client.Models.SavedVacancies.SavedVacancyDto dto =
            await _gateway.UpdateSavedNotesAsync(vacancyId, "  Updated note  ");

        StubHandler.Recorded request = _server.Requests.Single();
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal($"http://api.test:3000/api/v1/saved-vacancies/{vacancyId}", request.Uri);
        Assert.Equal("{\"notes\":\"  Updated note  \"}", request.Body);
        Assert.Equal("Updated note", dto.Notes);
        Assert.Equal(vacancyId, dto.VacancyId);
    }

    private async Task<string?> LastAuthHeaderAfterCatalogCall()
    {
        _server.Respond(HttpStatusCode.OK, """{ "items": [] }""");
        await _gateway.GetVacanciesAsync(null, 1, 10);
        return _server.Requests[^1].Authorization;
    }

    [Fact]
    public async Task DirtyToken_StillSendsCleanBearer()
    {
        // Токен із зайвими пробілами/переносом (SecureStorage, копіпаст): заголовок мусить бути чистим,
        // інакше Kestrel відхиляє запит порожнім 400 (немає тіла — лише статус).
        _tokens.Token = "jwt-abc \n";
        Assert.Equal("Bearer jwt-abc", await LastAuthHeaderAfterCatalogCall());
    }

    [Fact]
    public async Task GetPersonalStats_ReturnsParsedDto()
    {
        _server.Respond(HttpStatusCode.OK, """
        {
            "savedVacanciesCount": 3,
            "totalSearches": 7,
            "topTechnologies": [
                { "name": "Python", "count": 10 },
                { "name": "Docker", "count": 4 }
            ],
            "topCategories": [
                { "name": "Backend", "count": 14 }
            ],
            "recentSearches": ["Python", ".NET"]
        }
        """);

        Waterfall.Client.Models.Profile.UserStatsDto? stats = await _gateway.GetPersonalStatsAsync();

        Assert.NotNull(stats);
        Assert.Equal(3, stats.SavedVacanciesCount);
        Assert.Equal(7, stats.TotalSearches);
        Assert.Equal(2, stats.TopTechnologies.Count);
        Assert.Equal("Python", stats.TopTechnologies[0].Name);
        Assert.Equal(10, stats.TopTechnologies[0].Count);
        Assert.Equal(2, stats.RecentSearches.Count);
        Assert.Equal("api/v1/profile/stats", _server.Requests[^1].Uri.Split('/', 4)[^1]);
    }

    [Fact]
    public async Task RecordSearch_ValidQuery_SendsPostRequest()
    {
        _server.Respond(HttpStatusCode.Accepted, "");

        bool result = await _gateway.RecordSearchAsync("Python junior");

        Assert.True(result);
        Assert.Equal(HttpMethod.Post, _server.Requests[^1].Method);
        Assert.Contains("Python junior", _server.Requests[^1].Body);
    }

    [Fact]
    public async Task RecordSearch_EmptyQuery_ReturnsFalseWithoutRequest()
    {
        bool result = await _gateway.RecordSearchAsync("   ");

        Assert.False(result);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task ClearSearchHistory_SendsDeleteRequest()
    {
        _server.Respond(HttpStatusCode.NoContent, "");

        bool result = await _gateway.ClearSearchHistoryAsync();

        Assert.True(result);
        Assert.Equal(HttpMethod.Delete, _server.Requests[^1].Method);
        Assert.Equal("api/v1/profile/searches", _server.Requests[^1].Uri.Split('/', 4)[^1]);
    }

    [Fact]
    public async Task RecordVacancyView_ValidId_SendsPostRequest()
    {
        _server.Respond(HttpStatusCode.Accepted, "");
        Guid vacancyId = Guid.NewGuid();

        bool result = await _gateway.RecordVacancyViewAsync(vacancyId);

        Assert.True(result);
        Assert.Equal(HttpMethod.Post, _server.Requests[^1].Method);
        Assert.Contains(vacancyId.ToString(), _server.Requests[^1].Body);
    }

    [Fact]
    public async Task StartAndGetMultiSiteSearch_PostsToBatchEndpoint_AndParsesSites()
    {
        Guid batchId = Guid.NewGuid();
        _server.Respond(HttpStatusCode.Accepted, $$"""
            { "id": "{{batchId}}", "state": "running", "pagesDone": 1, "pagesTotal": 3, "found": 10,
              "sites": [{ "source": "Dou", "state": "completed", "pagesDone": 1, "pagesTotal": 1, "found": 10 }] }
            """);

        MultiSiteSearchStatusDto started = await _gateway.StartMultiSiteSearchAsync(new MultiSiteSearchRequest
        {
            Requests = [new SiteSearchRequest { Source = JobSource.Dou }, new SiteSearchRequest { Source = JobSource.Djinni, Pages = 2 }]
        });

        Assert.Equal(HttpMethod.Post, _server.Requests[^1].Method);
        Assert.EndsWith("/api/v1/site-searches/batch", _server.Requests[^1].Uri, StringComparison.Ordinal);
        Assert.Equal(batchId, started.Id);
        Assert.Single(started.Sites);

        _server.Respond(HttpStatusCode.OK, $$"""
            { "id": "{{batchId}}", "state": "completed", "pagesDone": 3, "pagesTotal": 3, "found": 2,
              "vacancies": [{ "id": "11111111-1111-1111-1111-111111111111", "title": "Dev", "source": "Djinni" }] }
            """);
        MultiSiteSearchStatusDto polled = await _gateway.GetMultiSiteSearchAsync(batchId);
        Assert.EndsWith($"/api/v1/site-searches/batch/{batchId}", _server.Requests[^1].Uri, StringComparison.Ordinal);
        Assert.Single(polled.Vacancies!);
    }

    [Fact]
    public async Task GetVacanciesWithQueryOptions_SerializesAllFiltersInUrl()
    {
        _server.Respond(HttpStatusCode.OK, """
            { "items": [], "totalCount": 0, "page": 2, "pageSize": 50, "totalPages": 1, "hasPreviousPage": true, "hasNextPage": false }
            """);

        await _gateway.GetVacanciesAsync(new VacancyQueryOptions
        {
            Page = 2,
            PageSize = 50,
            Search = "C#",
            CategoryGroup = "Software Development",
            Source = JobSource.Djinni,
            OnlyActive = false,
            MinSalary = 2000,
            SortBy = "publishedAt",
            SortOrder = "desc"
        });

        string uri = _server.Requests[^1].Uri;
        Assert.Contains("page=2", uri);
        Assert.Contains("pageSize=50", uri);
        Assert.Contains("onlyActive=false", uri);
        Assert.Contains("source=Djinni", uri);
        Assert.Contains("minSalary=2000", uri);
    }

    [Fact]
    public async Task SyncVacancies_CallsCorrectEndpoint()
    {
        _server.Respond(HttpStatusCode.OK, """
            { "serverVacancies": [], "receivedFromClient": 1, "createdOnServer": 1, "updatedOnServer": 0, "totalServerVacancies": 1 }
            """);
        VacancySyncResponseDto sync = await _gateway.SyncVacanciesAsync(new VacancySyncRequestDto
        {
            ClientVacancies = [new VacancySyncItemDto { Title = "Offline", Source = JobSource.Dou }],
            FullSync = true
        });
        Assert.Equal(HttpMethod.Post, _server.Requests[^1].Method);
        Assert.EndsWith("/api/v1/vacancies/sync", _server.Requests[^1].Uri, StringComparison.Ordinal);
        Assert.Equal(1, sync.CreatedOnServer);
    }

    [Fact]
    public async Task UnmarkVacancyViewAsync_WithEmptyGuid_ReturnsFalseWithoutSendingRequest()
    {
        bool ok = await _gateway.UnmarkVacancyViewAsync(Guid.Empty);

        Assert.False(ok);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task UnmarkVacancyViewAsync_WhenServerReturnsNoContent_SendsDeleteAndReturnsTrue()
    {
        Guid id = Guid.NewGuid();
        _server.Respond(HttpStatusCode.NoContent, string.Empty);

        bool ok = await _gateway.UnmarkVacancyViewAsync(id);

        Assert.True(ok);
        Assert.Single(_server.Requests);
        Assert.Equal(HttpMethod.Delete, _server.Requests[0].Method);
        Assert.EndsWith($"/api/v1/profile/views/{id}", _server.Requests[0].Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnmarkVacancyViewAsync_WhenServerReturnsError_ReturnsFalse()
    {
        _server.Respond(HttpStatusCode.InternalServerError, """{"error":{"code":"ERR","message":"fail"}}""");

        bool ok = await _gateway.UnmarkVacancyViewAsync(Guid.NewGuid());

        Assert.False(ok);
    }

    [Fact]
    public async Task SyncVacancies_ReadsClientVacanciesRefusalFromServer()
    {
        _server.Respond(HttpStatusCode.OK, """
            { "serverVacancies": [], "receivedFromClient": 0, "clientVacanciesAccepted": false, "totalServerVacancies": 1 }
            """);

        VacancySyncResponseDto sync = await _gateway.SyncVacanciesAsync(new VacancySyncRequestDto
        {
            ClientVacancies = [new VacancySyncItemDto { Title = "Offline", Source = JobSource.Dou }]
        });

        // Поле мусить доходити до клієнта: інакше клієнт вважає локальні вакансії вивантаженими
        Assert.False(sync.ClientVacanciesAccepted);
        Assert.Equal(0, sync.ReceivedFromClient);
    }

    [Fact]
    public async Task SyncVacancies_WhenServerOmitsAcceptanceField_TreatsClientVacanciesAsAccepted()
    {
        // Старіший сервер поля не надсилає: поведінка має лишитися попередньою
        _server.Respond(HttpStatusCode.OK, """
            { "serverVacancies": [], "receivedFromClient": 1, "totalServerVacancies": 1 }
            """);

        VacancySyncResponseDto sync = await _gateway.SyncVacanciesAsync(new VacancySyncRequestDto
        {
            ClientVacancies = [new VacancySyncItemDto { Title = "Offline", Source = JobSource.Dou }]
        });

        Assert.Null(sync.ClientVacanciesAccepted);
    }

    /// <summary>
    /// Мережевий обробник-заглушка: записує запити й повертає заздалегідь задану відповідь.
    /// </summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        private Func<HttpResponseMessage> _next = () => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        private readonly Queue<Func<HttpResponseMessage>> _sequence = new();

        public record Recorded(HttpMethod Method, string Uri, string? Authorization, string? Body);

        public List<Recorded> Requests { get; } = [];

        public void Respond(HttpStatusCode status, string body, string mediaType = "application/json") =>
            _next = () => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

        /// <summary>Відповідь із довільним Content-Type (StringContent завжди дописує charset=utf-8).</summary>
        public void RespondRaw(HttpStatusCode status, string body, string contentType) =>
            _next = () =>
            {
                ByteArrayContent content = new(Encoding.UTF8.GetBytes(body));
                content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
                return new HttpResponseMessage(status) { Content = content };
            };

        public void Throw(Exception ex) => _next = () => throw ex;

        public void RespondSequence(params Func<HttpResponseMessage>[] responses)
        {
            _sequence.Clear();
            foreach (var response in responses)
            {
                _sequence.Enqueue(response);
            }
        }

        public static Func<HttpResponseMessage> Json(HttpStatusCode status, string body) =>
            () => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new Recorded(request.Method, request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString(), body));
            if (_sequence.Count > 0)
            {
                return _sequence.Dequeue()();
            }

            return _next();
        }
    }
}
