// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Net;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Waterfall.Client.Entities;
using Waterfall.Client.Extensions;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.Ai;
using Waterfall.Client.Models.Vacancies;
using Waterfall.Client.Services;
using Waterfall.Client.ViewModels;
using Xunit;

namespace Waterfall.Client.Tests;

public class OfflineModeAndByokAiTests
{
    [Fact]
    public async Task HttpGateway_WhenOfflineModeEnabled_ShortCircuitsWithoutNetworkCalls()
    {
        RecordingHandler handler = new();
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));
        store.SetOfflineMode(true);

        ServiceCollection services = new();
        services.AddWaterfallClient<InMemoryTokenStore>(store);
        services.ConfigureAll<HttpClientFactoryOptions>(o =>
            o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = handler));

        using ServiceProvider provider = services.BuildServiceProvider();
        IHttpGatewayService gateway = provider.GetRequiredService<IHttpGatewayService>();

        ApiException ex = await Assert.ThrowsAsync<ApiException>(() => gateway.GetVacanciesAsync(null, 1, 10));
        Assert.Null(ex.StatusCode);
        Assert.Empty(handler.Requests);

        store.SetOfflineMode(false);
        handler.NextResponse = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"items":[]}""", Encoding.UTF8, "application/json")
        };

        await gateway.GetVacanciesAsync(null, 1, 10);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public void CatalogAndLogin_WhenOfflineModeToggled_UnlocksScrapeHeroAndUpdatesSummary()
    {
        FakeGateway gateway = new();
        WeakReferenceMessenger messenger = new();
        InMemoryApiEndpointStore store = new(new Uri("http://localhost:3000"));
        StubNavigation navigation = new();

        CatalogViewModel catalogVm = new(gateway, messenger, TimeProvider.System, apiEndpointStore: store);
        LoginViewModel loginVm = new(gateway, new InMemoryTokenStore(), TimeProvider.System, apiEndpointStore: store, navigation: navigation);

        Assert.True(catalogVm.ShowGuestBeforeFirstSearch);
        Assert.False(catalogVm.ShowAuthenticatedBeforeFirstSearch);
        Assert.Equal("Сервер: http://localhost:3000", loginVm.ServerStatusSummary);

        store.SetOfflineMode(true);

        Assert.False(catalogVm.ShowGuestBeforeFirstSearch);
        Assert.True(catalogVm.ShowAuthenticatedBeforeFirstSearch);
        Assert.False(catalogVm.ShowCompactGuestBanner);
        Assert.Equal("Режим: Офлайн (локальний)", loginVm.ServerStatusSummary);
    }

    [Fact]
    public async Task LocalAiConfigStore_RequiresKeyForRemoteHosts_PreservesExistingKey_AndAllowsKeylessLocalhost()
    {
        InMemoryLocalAiConfigStore store = new(restrictRemoteCleartextHttp: true);

        (bool noKeyOk, string? noKeyErr) = await store.SaveAsync("https://openrouter.ai/api/v1", "google/gemini-2.5-flash", "");
        Assert.False(noKeyOk);
        Assert.Contains("API-ключ", noKeyErr);

        (bool remoteHttpOk, string? remoteHttpErr) = await store.SaveAsync("http://192.168.1.20:11434/v1", "llama3", "");
        Assert.False(remoteHttpOk);
        Assert.Contains("https://", remoteHttpErr);

        (bool savedOk, string? savedErr) = await store.SaveAsync("https://openrouter.ai/api/v1", "google/gemini-2.5-flash", "or-secret-123");
        Assert.True(savedOk);
        Assert.Null(savedErr);
        Assert.True(store.HasApiKey);
        Assert.True(store.IsConfigured);

        // Changing only the model with blank API key keeps the saved secret.
        (bool modelUpdateOk, _) = await store.SaveAsync("https://openrouter.ai/api/v1", "openai/gpt-4o-mini", "");
        Assert.True(modelUpdateOk);
        Assert.Equal("openai/gpt-4o-mini", store.Model);
        Assert.Equal("or-secret-123", await store.GetApiKeyAsync());

        // Local Ollama on localhost works without any API key after clearing.
        await store.ClearAsync();
        Assert.False(store.HasApiKey);
        (bool localOk, _) = await store.SaveAsync("http://localhost:11434/v1", "llama3.2", "");
        Assert.True(localOk);
        Assert.True(store.IsConfigured);
    }

    [Fact]
    public async Task DirectOpenAiConsultantService_StreamsDeltasWithLocalVacanciesAndConversationHistory()
    {
        RecordingHandler handler = new();
        InMemoryLocalAiConfigStore config = new();
        await config.SaveAsync("https://openrouter.ai/api/v1", "google/gemini-2.5-flash", "sk-test-token");

        InMemoryLocalVacancies localVacancies = new(
        [
            new VacancyDto { Id = Guid.NewGuid(), Title = "Senior Python Engineer", Company = "TechCorp", Skills = ["Python", "Django"], SalaryMin = 4500, Currency = "USD" },
            new VacancyDto { Id = Guid.NewGuid(), Title = "Accountant", Company = "FinCo", Skills = ["Excel"] }
        ]);

        using HttpClient http = new(handler);
        DirectOpenAiConsultantService service = new(http, config, localVacancies);

        handler.NextResponse = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "data: {\"choices\":[{\"delta\":{\"content\":\"Знайдено \"}}]}\n\n" +
                "data: {\"choices\":[{\"delta\":{\"content\":\"Python вакансію.\"}}]}\n\n" +
                "data: [DONE]\n\n",
                Encoding.UTF8,
                "text/event-stream")
        };

        List<AiStreamEvent> events = [];
        await foreach (AiStreamEvent e in service.SendMessageAsync("Хочу Python роботу"))
        {
            events.Add(e);
        }

        AiVacanciesEvent vacanciesEvent = Assert.Single(events.OfType<AiVacanciesEvent>());
        Assert.Equal("Senior Python Engineer", Assert.Single(vacanciesEvent.Items).Title);
        string text = string.Concat(events.OfType<AiDeltaEvent>().Select(d => d.Text));
        Assert.Equal("Знайдено Python вакансію.", text);
        Assert.Single(events.OfType<AiDoneEvent>());

        RecordingHandler.RecordedRequest firstReq = Assert.Single(handler.Requests);
        Assert.Equal("https://openrouter.ai/api/v1/chat/completions", firstReq.Uri);
        Assert.Equal("Bearer sk-test-token", firstReq.Authorization);
        Assert.Contains("Senior Python Engineer", firstReq.Body);

        // Second turn includes previous assistant response in history; ResetConversation clears it.
        await foreach (var _ in service.SendMessageAsync("А яка там зарплата?")) { }
        string secondTurnMessages = string.Join('\n', JsonDocument.Parse(handler.Requests[1].Body!)
            .RootElement.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("content").GetString()));
        Assert.Contains("Знайдено Python вакансію.", secondTurnMessages);

        service.ResetConversation();
        await foreach (var _ in service.SendMessageAsync("Новий діалог")) { }
        string thirdTurnMessages = string.Join('\n', JsonDocument.Parse(handler.Requests[2].Body!)
            .RootElement.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("content").GetString()));
        Assert.DoesNotContain("Знайдено Python вакансію.", thirdTurnMessages);
    }

    [Fact]
    public async Task DirectOpenAiConsultantService_AnalyzeVacancies_StreamsAndMapsProviderErrors()
    {
        RecordingHandler handler = new();
        InMemoryLocalAiConfigStore config = new();
        await config.SaveAsync("https://api.openai.com/v1", "gpt-4o-mini", "sk-bad");

        using HttpClient http = new(handler);
        DirectOpenAiConsultantService service = new(http, config);
        VacancyDto vacancy = new() { Id = Guid.NewGuid(), Title = ".NET Developer", Company = "Acme", Skills = ["C#", "MAUI"] };

        handler.NextResponse = () => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("""{"error":{"message":"Invalid API key"}}""", Encoding.UTF8, "application/json")
        };

        AiConsultantException ex = await Assert.ThrowsAsync<AiConsultantException>(async () =>
        {
            await foreach (var _ in service.AnalyzeVacanciesAsync([vacancy])) { }
        });
        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
        Assert.Contains("API-ключ", ex.Message);
    }

    [Fact]
    public async Task AIConsultantViewModel_InOfflineMode_PromptsForSettingsThenStreamsViaByokWithoutLogin()
    {
        FakeGateway gateway = new();
        WeakReferenceMessenger messenger = new();
        InMemoryTokenStore emptyTokens = new();
        InMemoryApiEndpointStore endpointStore = new(new Uri("http://localhost:3000"));
        endpointStore.SetOfflineMode(true);
        InMemoryLocalAiConfigStore aiConfig = new();
        RecordingHandler llmHandler = new();
        using HttpClient llmHttp = new(llmHandler);
        DirectOpenAiConsultantService offlineAi = new(llmHttp, aiConfig);
        StubNavigation navigation = new();

        AIConsultantViewModel vm = new(
            gateway,
            messenger,
            tokens: emptyTokens,
            navigation: navigation,
            apiEndpointStore: endpointStore,
            localAiConfig: aiConfig,
            offlineAi: offlineAi);

        // 1. Unconfigured BYOK -> prompts to open Settings instead of asking to log into Waterfall server.
        vm.InputText = "Порадь вакансії";
        await vm.SendMessageCommand.ExecuteAsync(null);

        AIChatMessageViewModel promptMsg = vm.Messages.Last();
        Assert.True(promptMsg.ShowSettingsAction);
        Assert.Contains("Налаштуваннях", promptMsg.Text);

        await vm.OpenSettingsCommand.ExecuteAsync(null);
        Assert.Equal(1, navigation.SettingsNavigations);

        // 2. Configured BYOK -> bypasses JWT/JobSeeker guard and streams directly from LLM provider.
        await aiConfig.SaveAsync("https://openrouter.ai/api/v1", "google/gemini-2.5-flash", "sk-live");
        llmHandler.NextResponse = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "data: {\"choices\":[{\"delta\":{\"content\":\"Офлайн відповідь готова!\"}}]}\n\n" +
                "data: [DONE]\n\n",
                Encoding.UTF8,
                "text/event-stream")
        };

        vm.InputText = "Привіт, ШІ";
        await vm.SendMessageCommand.ExecuteAsync(null);

        Assert.Equal("Офлайн відповідь готова!", vm.Messages.Last().Text);
        Assert.Single(llmHandler.Requests);
    }

    [Fact]
    public async Task SystemSettingsViewModel_SavesAndClearsLocalAiConfig_AndTogglesOfflineMode()
    {
        InMemoryApiEndpointStore endpointStore = new(new Uri("http://localhost:3000"));
        InMemoryLocalAiConfigStore aiConfig = new();
        SystemSettingsViewModel vm = new(
            new FakeGateway(),
            new InMemoryTokenStore(),
            null,
            null,
            apiEndpointStore: endpointStore,
            localAiConfigStore: aiConfig);

        vm.SetOfflineMode(true);
        Assert.True(vm.IsOfflineMode);
        Assert.False(vm.IsOnlineMode);
        Assert.True(endpointStore.IsOfflineMode);

        vm.AiBaseUrlInput = "https://openrouter.ai/api/v1";
        vm.AiModelInput = "google/gemini-2.5-flash";
        vm.AiApiKeyInput = "sk-secret";
        await vm.SaveLocalAiConfigCommand.ExecuteAsync(null);

        Assert.True(vm.ShowAiSuccessBanner);
        Assert.True(vm.HasSavedAiApiKey);
        Assert.Equal(string.Empty, vm.AiApiKeyInput);
        Assert.Equal("sk-secret", await aiConfig.GetApiKeyAsync());

        await vm.ClearLocalAiConfigCommand.ExecuteAsync(null);
        Assert.False(vm.HasSavedAiApiKey);
        Assert.Null(await aiConfig.GetApiKeyAsync());
    }

    private sealed class StubNavigation : INavigationService
    {
        public int SettingsNavigations { get; private set; }
        public Task GoToCatalogAsync() => Task.CompletedTask;
        public Task GoToAiConsultantAsync() => Task.CompletedTask;
        public Task GoToSettingsAsync()
        {
            SettingsNavigations++;
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryLocalVacancies(IReadOnlyList<VacancyDto> items) : ILocalVacancyStore
    {
        public Task<IReadOnlyList<VacancyDto>> GetAllAsync(CancellationToken ct = default) => Task.FromResult(items);
        public Task<int> SaveVacanciesAsync(IEnumerable<VacancyDto> vacancies, bool isSynced, CancellationToken ct = default) => Task.FromResult(0);
        public Task<IReadOnlyList<ClientVacancyDB>> GetUnsyncedAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ClientVacancyDB>>([]);
        public Task MarkAsSyncedAsync(IEnumerable<Guid> ids, CancellationToken ct = default) => Task.CompletedTask;
        public Task<(int Added, int Updated)> UpsertFromServerAsync(IEnumerable<VacancySyncItemDto> serverItems, CancellationToken ct = default) => Task.FromResult((0, 0));
        public Task<DateTimeOffset?> GetLastSyncedAtAsync(CancellationToken ct = default) => Task.FromResult<DateTimeOffset?>(null);
        public Task SetLastSyncedAtAsync(DateTimeOffset syncedAt, string? summary = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task<LocalVacancyStats> GetStatsAsync(CancellationToken ct = default) => Task.FromResult(new LocalVacancyStats(items.Count, 0, null));
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public sealed record RecordedRequest(HttpMethod Method, string Uri, string? Authorization, string? Body);

        public List<RecordedRequest> Requests { get; } = [];

        public Func<HttpResponseMessage> NextResponse { get; set; } =
            () => new HttpResponseMessage(HttpStatusCode.OK);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new RecordedRequest(
                request.Method,
                request.RequestUri!.AbsoluteUri,
                request.Headers.Authorization?.ToString(),
                body));
            return NextResponse();
        }
    }
}
