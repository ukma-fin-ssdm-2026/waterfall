// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Net;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Waterfall.Client.Extensions;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.Auth;
using Waterfall.Client.Models.Common;
using Waterfall.Client.Services;
using Waterfall.Client.ViewModels;
using Xunit;

namespace Waterfall.Client.Tests;

public class ApiEndpointConfigurationTests
{
    private static string BuildJwt(UserRole role, string email = "user@test.com")
    {
        static string B64(string s) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        string payload = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["email"] = email,
            ["role"] = role.ToString(),
            ["exp"] = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds()
        });
        return $"{B64("""{"alg":"HS256","typ":"JWT"}""")}.{B64(payload)}.sig";
    }

    [Theory]
    [InlineData("https://demo.trycloudflare.com", "https://demo.trycloudflare.com/")]
    [InlineData("  https://demo.trycloudflare.com/  ", "https://demo.trycloudflare.com/")]
    [InlineData("http://localhost:3000", "http://localhost:3000/")]
    [InlineData("https://example.com/waterfall", "https://example.com/waterfall/")]
    public void TryNormalize_ValidUrls_NormalizesWithTrailingSlash(string input, string expected)
    {
        bool ok = ApiEndpointUrl.TryNormalize(input, restrictRemoteCleartextHttp: false, out Uri? normalized, out string? error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal(expected, normalized?.AbsoluteUri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("demo.trycloudflare.com")]
    [InlineData("ftp://demo.trycloudflare.com")]
    [InlineData("https://user:pass@demo.trycloudflare.com")]
    [InlineData("https://demo.trycloudflare.com?foo=bar")]
    [InlineData("https://demo.trycloudflare.com#section")]
    public void TryNormalize_InvalidUrls_ReturnsFalseWithError(string? input)
    {
        bool ok = ApiEndpointUrl.TryNormalize(input, restrictRemoteCleartextHttp: false, out Uri? normalized, out string? error);

        Assert.False(ok);
        Assert.Null(normalized);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData("http://192.168.1.50:3000", false)]
    [InlineData("http://example.com:3000", false)]
    [InlineData("http://localhost:3000", true)]
    [InlineData("http://10.0.2.2:3000", true)]
    [InlineData("https://demo.trycloudflare.com", true)]
    public void TryNormalize_WhenAndroidCleartextRestricted_OnlyAllowsLocalHttpAndAnyHttps(string input, bool expectedValid)
    {
        bool ok = ApiEndpointUrl.TryNormalize(input, restrictRemoteCleartextHttp: true, out Uri? normalized, out string? error);

        Assert.Equal(expectedValid, ok);
        Assert.Equal(expectedValid, normalized is not null);
        Assert.Equal(expectedValid, error is null);
    }

    [Fact]
    public void TryNormalize_WhenCleartextNotRestricted_AllowsLanHttpUrl()
    {
        bool ok = ApiEndpointUrl.TryNormalize("http://192.168.1.50:3000", restrictRemoteCleartextHttp: false, out Uri? normalized, out string? error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal("http://192.168.1.50:3000/", normalized?.AbsoluteUri);
    }

    [Fact]
    public async Task HttpGateway_SwitchingEndpointLive_RoutesSubsequentRequestsToNewServer()
    {
        RecordingHandler handler = new();
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));
        ServiceCollection services = new();
        services.AddWaterfallClient<InMemoryTokenStore>(store);
        services.ConfigureAll<HttpClientFactoryOptions>(o =>
            o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = handler));

        using ServiceProvider provider = services.BuildServiceProvider();
        IHttpGatewayService gateway = provider.GetRequiredService<IHttpGatewayService>();

        handler.NextResponse = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{ "items": [] }""", Encoding.UTF8, "application/json")
        };

        await gateway.GetVacanciesAsync(null, page: 1, pageSize: 10);

        bool updated = store.TrySetBaseAddress("https://live-demo.trycloudflare.com", out _, out _);
        Assert.True(updated);

        await gateway.GetVacanciesAsync(null, page: 1, pageSize: 10);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("http://localhost:3000/api/v1/vacancies?page=1&pageSize=10", handler.Requests[0].Uri);
        Assert.Equal("https://live-demo.trycloudflare.com/api/v1/vacancies?page=1&pageSize=10", handler.Requests[1].Uri);
    }

    [Fact]
    public async Task HttpGateway_SwitchingEndpointLive_RoutesStreamingAiRequestsToNewServer()
    {
        RecordingHandler handler = new();
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));
        ServiceCollection services = new();
        services.AddWaterfallClient<InMemoryTokenStore>(store);
        services.ConfigureAll<HttpClientFactoryOptions>(o =>
            o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = handler));

        using ServiceProvider provider = services.BuildServiceProvider();
        IHttpGatewayService gateway = provider.GetRequiredService<IHttpGatewayService>();

        handler.NextResponse = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("event: done\ndata: {}\n\n", Encoding.UTF8, "text/event-stream")
        };

        bool updated = store.TrySetBaseAddress("https://tunnel.trycloudflare.com/api-proxy", out _, out _);
        Assert.True(updated);

        await foreach (var _ in gateway.SendAiMessageAsync(null, "Привіт"))
        {
        }

        Assert.Single(handler.Requests);
        Assert.Equal("https://tunnel.trycloudflare.com/api-proxy/api/v1/ai-consultant/messages", handler.Requests[0].Uri);
    }

    [Fact]
    public async Task HttpGateway_SwitchingEndpointLive_RoutesLogoutToActiveServerAndClearsTokens()
    {
        RecordingHandler handler = new();
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));
        ServiceCollection services = new();
        services.AddWaterfallClient<InMemoryTokenStore>(store);
        services.ConfigureAll<HttpClientFactoryOptions>(o =>
            o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = handler));

        using ServiceProvider provider = services.BuildServiceProvider();
        IAuthTokenStore tokens = provider.GetRequiredService<IAuthTokenStore>();
        await tokens.SetTokenAsync("access-1");
        await tokens.SetRefreshTokenAsync("refresh-1");
        IHttpGatewayService gateway = provider.GetRequiredService<IHttpGatewayService>();

        Assert.True(store.TrySetBaseAddress("https://live-demo.trycloudflare.com", out _, out _));
        handler.NextResponse = () => new HttpResponseMessage(HttpStatusCode.NoContent);

        await gateway.LogoutAsync();

        RecordingHandler.RecordedRequest request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://live-demo.trycloudflare.com/api/v1/auth/logout", request.Uri);
        Assert.Null(await tokens.GetTokenAsync());
        Assert.Null(await tokens.GetRefreshTokenAsync());
    }

    [Fact]
    public async Task HttpGateway_SwitchingEndpointLive_Routes401RefreshAndRetryToActiveServer()
    {
        Queue<HttpResponseMessage> responses = new(
        [
            new HttpResponseMessage(HttpStatusCode.Unauthorized),
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"token":"jwt-new","refreshToken":"rt-new"}""", Encoding.UTF8, "application/json")
            },
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"items":[]}""", Encoding.UTF8, "application/json")
            }
        ]);
        RecordingHandler handler = new() { NextResponse = () => responses.Dequeue() };
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));
        ServiceCollection services = new();
        services.AddWaterfallClient<InMemoryTokenStore>(store);
        services.ConfigureAll<HttpClientFactoryOptions>(o =>
            o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = handler));

        using ServiceProvider provider = services.BuildServiceProvider();
        IAuthTokenStore tokens = provider.GetRequiredService<IAuthTokenStore>();
        await tokens.SetTokenAsync("jwt-expired");
        await tokens.SetRefreshTokenAsync("rt-old");
        IHttpGatewayService gateway = provider.GetRequiredService<IHttpGatewayService>();

        Assert.True(store.TrySetBaseAddress("https://live-demo.trycloudflare.com", out _, out _));

        await gateway.GetVacanciesAsync(null, page: 1, pageSize: 10);

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal("https://live-demo.trycloudflare.com/api/v1/vacancies?page=1&pageSize=10", handler.Requests[0].Uri);
        Assert.Equal("https://live-demo.trycloudflare.com/api/v1/auth/refresh", handler.Requests[1].Uri);
        Assert.Equal("https://live-demo.trycloudflare.com/api/v1/vacancies?page=1&pageSize=10", handler.Requests[2].Uri);
        Assert.Equal("Bearer jwt-new", handler.Requests[2].Authorization);
        Assert.Equal("jwt-new", await tokens.GetTokenAsync());
        Assert.Equal("rt-new", await tokens.GetRefreshTokenAsync());
    }

    [Fact]
    public async Task CheckServerHealthAsync_ProbesWaterfallVacanciesEndpointWithoutSendingBearerToken()
    {
        RecordingHandler handler = new();
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));
        ServiceCollection services = new();
        services.AddWaterfallClient<InMemoryTokenStore>(store);
        services.ConfigureAll<HttpClientFactoryOptions>(o =>
            o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = handler));

        using ServiceProvider provider = services.BuildServiceProvider();
        IAuthTokenStore tokens = provider.GetRequiredService<IAuthTokenStore>();
        await tokens.SetTokenAsync("secret-jwt-for-server-a");
        IHttpGatewayService gateway = provider.GetRequiredService<IHttpGatewayService>();

        handler.NextResponse = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"items":[],"totalCount":0,"page":1,"pageSize":1}""", Encoding.UTF8, "application/json")
        };

        ServerHealthCheckResult result = await gateway.CheckServerHealthAsync(new Uri("https://candidate.trycloudflare.com"));

        Assert.True(result.IsReachable);
        Assert.Single(handler.Requests);
        Assert.Equal("https://candidate.trycloudflare.com/api/v1/vacancies?page=1&pageSize=1", handler.Requests[0].Uri);
        Assert.Null(handler.Requests[0].Authorization);
    }

    [Fact]
    public async Task CheckServerHealthAsync_RejectsHtmlOrNonWaterfallJsonResponses()
    {
        RecordingHandler handler = new();
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));
        ServiceCollection services = new();
        services.AddWaterfallClient<InMemoryTokenStore>(store);
        services.ConfigureAll<HttpClientFactoryOptions>(o =>
            o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = handler));

        using ServiceProvider provider = services.BuildServiceProvider();
        IHttpGatewayService gateway = provider.GetRequiredService<IHttpGatewayService>();

        handler.NextResponse = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html><body>Facebook</body></html>", Encoding.UTF8, "text/html")
        };
        ServerHealthCheckResult htmlSite = await gateway.CheckServerHealthAsync(new Uri("https://facebook.com"));
        Assert.False(htmlSite.IsReachable);
        Assert.Contains("Waterfall API", htmlSite.Message);

        handler.NextResponse = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"status":"ok"}""", Encoding.UTF8, "application/json")
        };
        ServerHealthCheckResult otherJsonApi = await gateway.CheckServerHealthAsync(new Uri("https://other-api.example.com"));
        Assert.False(otherJsonApi.IsReachable);
        Assert.Contains("Waterfall API", otherJsonApi.Message);
    }

    [Fact]
    public async Task CheckServerHealthAsync_WhenServerReturns502OrNetworkError_ReportsUnreachable()
    {
        RecordingHandler handler = new();
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));
        ServiceCollection services = new();
        services.AddWaterfallClient<InMemoryTokenStore>(store);
        services.ConfigureAll<HttpClientFactoryOptions>(o =>
            o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = handler));

        using ServiceProvider provider = services.BuildServiceProvider();
        IHttpGatewayService gateway = provider.GetRequiredService<IHttpGatewayService>();

        handler.NextResponse = () => new HttpResponseMessage(HttpStatusCode.BadGateway);
        ServerHealthCheckResult badGateway = await gateway.CheckServerHealthAsync(new Uri("https://down.trycloudflare.com"));

        Assert.False(badGateway.IsReachable);
        Assert.Contains("502", badGateway.Message);

        handler.NextResponse = () => throw new HttpRequestException("Connection refused");
        ServerHealthCheckResult offline = await gateway.CheckServerHealthAsync(new Uri("http://localhost:3000"));

        Assert.False(offline.IsReachable);
        Assert.Contains("Не вдалося", offline.Message);
    }

    [Fact]
    public async Task SaveServerUrl_WhenOriginChanges_UpdatesStoreClearsTokenAndLogsOutLoginViewModel()
    {
        FakeGateway gateway = new();
        InMemoryTokenStore tokens = new();
        await tokens.SetTokenAsync(BuildJwt(UserRole.Admin, "admin@test.com"));
        WeakReferenceMessenger messenger = new();
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));
        StubNavigation navigation = new();

        LoginViewModel loginVm = new(gateway, tokens, TimeProvider.System, messenger: messenger, apiEndpointStore: store, navigation: navigation);
        loginVm.Email = "admin@test.com";
        await loginVm.RestoreSessionCommand.ExecuteAsync(null);
        Assert.True(loginVm.IsLoggedIn);

        SystemSettingsViewModel settingsVm = new(gateway, tokens, null, null, messenger: messenger, apiEndpointStore: store);
        await settingsVm.LoadServerSettingsAsync();
        Assert.True(settingsVm.IsAdmin);

        settingsVm.ServerUrlInput = "https://defense-demo.trycloudflare.com";
        await settingsVm.SaveServerUrlCommand.ExecuteAsync(null);

        Assert.Equal("https://defense-demo.trycloudflare.com/", store.BaseAddress.AbsoluteUri);
        Assert.True(settingsVm.IsCustomServerUrl);
        Assert.True(settingsVm.ShowServerSuccessBanner);
        Assert.False(settingsVm.IsAdmin);
        Assert.Null(await tokens.GetTokenAsync());
        Assert.False(loginVm.IsLoggedIn);
        Assert.Equal(string.Empty, loginVm.Email);
        Assert.Equal("https://defense-demo.trycloudflare.com", loginVm.CurrentServerUrl);
    }

    [Fact]
    public async Task SaveServerUrl_WhenOnlyRefreshTokenStored_ClearsRefreshTokenAndReportsSessionReset()
    {
        FakeGateway gateway = new();
        InMemoryTokenStore tokens = new();
        await tokens.SetRefreshTokenAsync("stale-refresh-token");
        WeakReferenceMessenger messenger = new();
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));

        SystemSettingsViewModel settingsVm = new(gateway, tokens, null, null, messenger: messenger, apiEndpointStore: store);
        settingsVm.ServerUrlInput = "https://defense-demo.trycloudflare.com";

        await settingsVm.SaveServerUrlCommand.ExecuteAsync(null);

        Assert.Equal("https://defense-demo.trycloudflare.com/", store.BaseAddress.AbsoluteUri);
        Assert.Null(await tokens.GetTokenAsync());
        Assert.Null(await tokens.GetRefreshTokenAsync());
        Assert.True(settingsVm.ShowServerSuccessBanner);
        Assert.Contains("Сесію попереднього сервера скинуто", settingsVm.ServerStatusMessage);
    }

    [Fact]
    public async Task SaveServerUrl_WhenUnchanged_PreservesExistingTokenAndSession()
    {
        FakeGateway gateway = new();
        InMemoryTokenStore tokens = new();
        string jwt = BuildJwt(UserRole.JobSeeker, "seeker@test.com");
        await tokens.SetTokenAsync(jwt);
        WeakReferenceMessenger messenger = new();
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));

        SystemSettingsViewModel settingsVm = new(gateway, tokens, null, null, messenger: messenger, apiEndpointStore: store);
        settingsVm.ServerUrlInput = "http://localhost:3000/";

        await settingsVm.SaveServerUrlCommand.ExecuteAsync(null);

        Assert.Equal(jwt, await tokens.GetTokenAsync());
        Assert.True(settingsVm.ShowServerSuccessBanner);
        Assert.Contains("вже активна", settingsVm.ServerStatusMessage);
    }

    [Fact]
    public async Task SaveServerUrl_WhenInvalid_KeepsPreviousEndpointAndTokenAndShowsError()
    {
        FakeGateway gateway = new();
        InMemoryTokenStore tokens = new();
        string jwt = BuildJwt(UserRole.JobSeeker);
        await tokens.SetTokenAsync(jwt);
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"), restrictRemoteCleartextHttp: true);

        SystemSettingsViewModel settingsVm = new(gateway, tokens, null, null, apiEndpointStore: store);
        settingsVm.ServerUrlInput = "http://192.168.0.15:3000";

        await settingsVm.SaveServerUrlCommand.ExecuteAsync(null);

        Assert.Equal("http://localhost:3000/", store.BaseAddress.AbsoluteUri);
        Assert.Equal(jwt, await tokens.GetTokenAsync());
        Assert.True(settingsVm.ShowServerErrorBanner);
        Assert.Contains("https://", settingsVm.ServerStatusMessage);
    }

    [Fact]
    public async Task ResetServerUrl_RestoresPlatformDefaultAndClearsCustomSession()
    {
        FakeGateway gateway = new();
        InMemoryTokenStore tokens = new();
        WeakReferenceMessenger messenger = new();
        InMemoryApiEndpointStore store = new(new Uri("http://10.0.2.2:3000"), restrictRemoteCleartextHttp: true);
        store.TrySetBaseAddress("https://demo.trycloudflare.com", out _, out _);
        await tokens.SetTokenAsync(BuildJwt(UserRole.JobSeeker));

        SystemSettingsViewModel settingsVm = new(gateway, tokens, null, null, messenger: messenger, apiEndpointStore: store);
        Assert.True(settingsVm.IsCustomServerUrl);

        await settingsVm.ResetServerUrlCommand.ExecuteAsync(null);

        Assert.Equal("http://10.0.2.2:3000/", store.BaseAddress.AbsoluteUri);
        Assert.False(settingsVm.IsCustomServerUrl);
        Assert.Equal("http://10.0.2.2:3000", settingsVm.ServerUrlInput);
        Assert.Null(await tokens.GetTokenAsync());
        Assert.True(settingsVm.ShowServerSuccessBanner);
    }

    [Fact]
    public async Task ResetServerUrl_WhenAlreadyOnDefaultWithEditedInput_RestoresInputWithoutClearingSession()
    {
        FakeGateway gateway = new();
        InMemoryTokenStore tokens = new();
        string jwt = BuildJwt(UserRole.JobSeeker);
        await tokens.SetTokenAsync(jwt);
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));
        SystemSettingsViewModel settingsVm = new(gateway, tokens, null, null, apiEndpointStore: store);

        settingsVm.ServerUrlInput = "http://loca";
        Assert.True(settingsVm.ResetServerUrlCommand.CanExecute(null));

        await settingsVm.ResetServerUrlCommand.ExecuteAsync(null);

        Assert.Equal("http://localhost:3000", settingsVm.ServerUrlInput);
        Assert.Equal(jwt, await tokens.GetTokenAsync());
        Assert.False(settingsVm.HasServerStatusMessage);
    }

    [Fact]
    public async Task LoginViewModel_OpenServerSettingsCommand_NavigatesToSettings()
    {
        FakeGateway gateway = new();
        InMemoryTokenStore tokens = new();
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));
        StubNavigation navigation = new();

        LoginViewModel loginVm = new(gateway, tokens, TimeProvider.System, apiEndpointStore: store, navigation: navigation);

        Assert.True(loginVm.HasServerSettingsShortcut);
        Assert.Equal("http://localhost:3000", loginVm.CurrentServerUrl);

        await loginVm.OpenServerSettingsCommand.ExecuteAsync(null);

        Assert.Equal(1, navigation.SettingsNavigations);
    }

    [Fact]
    public async Task SaveServerUrl_WhenCandidateIsUnreachable_DoesNotSwitchEndpointOrClearSession()
    {
        FakeGateway gateway = new()
        {
            HealthCheckHandler = (_, _) => Task.FromResult(new ServerHealthCheckResult(false, "Не вдалося з'єднатися з сервером."))
        };
        InMemoryTokenStore tokens = new();
        string jwt = BuildJwt(UserRole.JobSeeker, "seeker@test.com");
        await tokens.SetTokenAsync(jwt);
        WeakReferenceMessenger messenger = new();
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));
        StubNavigation navigation = new();

        LoginViewModel loginVm = new(gateway, tokens, TimeProvider.System, messenger: messenger, apiEndpointStore: store, navigation: navigation);
        await loginVm.RestoreSessionCommand.ExecuteAsync(null);

        SystemSettingsViewModel settingsVm = new(gateway, tokens, null, null, messenger: messenger, apiEndpointStore: store);
        settingsVm.ServerUrlInput = "https://dead-tunnel.trycloudflare.com";

        await settingsVm.SaveServerUrlCommand.ExecuteAsync(null);

        Assert.Equal("http://localhost:3000/", store.BaseAddress.AbsoluteUri);
        Assert.False(settingsVm.IsCustomServerUrl);
        Assert.Equal(jwt, await tokens.GetTokenAsync());
        Assert.True(loginVm.IsLoggedIn);
        Assert.True(settingsVm.ShowServerErrorBanner);
        Assert.Contains("не змінено", settingsVm.ServerStatusMessage);
    }

    [Fact]
    public async Task FavoritesAndRecommendations_OnUnauthorizedError_ShowLoginActionAndNavigateToLogin()
    {
        FakeGateway gateway = new()
        {
            Saved = () => throw new ApiException(HttpStatusCode.Unauthorized, null, "Потрібно увійти в обліковий запис.")
        };
        WeakReferenceMessenger messenger = new();
        StubNavigation navigation = new();

        FavoritesViewModel favVm = new(gateway, messenger, navigation: navigation);
        await favVm.LoadCommand.ExecuteAsync(null);

        Assert.True(favVm.RequiresLogin);
        Assert.Equal("Увійти", favVm.ErrorActionText);
        await favVm.HandleErrorActionCommand.ExecuteAsync(null);
        Assert.Equal(1, navigation.LoginNavigations);

        RecommendationsViewModel recVm = new(gateway, messenger, navigation: navigation);
        Task loadRecs = recVm.LoadRecommendationsCommand.ExecuteAsync(null);
        FakeGateway.RecommendationCall recCall = await gateway.WaitForRecommendationCallAsync(1);
        recCall.Response.SetException(new ApiException(HttpStatusCode.Unauthorized, null, "Потрібно увійти в обліковий запис."));
        await loadRecs;

        Assert.True(recVm.RequiresLogin);
        Assert.Equal("Увійти", recVm.ErrorActionText);
        await recVm.HandleErrorActionCommand.ExecuteAsync(null);
        Assert.Equal(2, navigation.LoginNavigations);
    }

    [Fact]
    public async Task Favorites_OnNonAuthError_ShowsRetryActionAndRetriesLoad()
    {
        int attempts = 0;
        FakeGateway gateway = new()
        {
            Saved = () =>
            {
                attempts++;
                if (attempts == 1)
                {
                    throw new ApiException(HttpStatusCode.ServiceUnavailable, null, "Сервер тимчасово недоступний.");
                }

                return [];
            }
        };
        StubNavigation navigation = new();
        FavoritesViewModel favVm = new(gateway, new WeakReferenceMessenger(), navigation: navigation);

        await favVm.LoadCommand.ExecuteAsync(null);
        Assert.False(favVm.RequiresLogin);
        Assert.Equal("Повторити", favVm.ErrorActionText);

        await favVm.HandleErrorActionCommand.ExecuteAsync(null);

        Assert.Equal(2, attempts);
        Assert.Equal(0, navigation.LoginNavigations);
        Assert.False(favVm.HasError);
    }

    private sealed class StubNavigation : INavigationService
    {
        public int SettingsNavigations { get; private set; }
        public int LoginNavigations { get; private set; }

        public Task GoToCatalogAsync() => Task.CompletedTask;

        public Task GoToAiConsultantAsync() => Task.CompletedTask;

        public Task GoToSettingsAsync()
        {
            SettingsNavigations++;
            return Task.CompletedTask;
        }

        public Task GoToLoginAsync()
        {
            LoginNavigations++;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public sealed record RecordedRequest(HttpMethod Method, string Uri, string? Authorization);

        public List<RecordedRequest> Requests { get; } = [];

        public Func<HttpResponseMessage> NextResponse { get; set; } =
            () => new HttpResponseMessage(HttpStatusCode.OK);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new RecordedRequest(
                request.Method,
                request.RequestUri!.AbsoluteUri,
                request.Headers.Authorization?.ToString()));
            return Task.FromResult(NextResponse());
        }
    }
}
