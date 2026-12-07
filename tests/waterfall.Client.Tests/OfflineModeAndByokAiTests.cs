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
using Waterfall.Repository.Entities;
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

        (bool noKeyOk, string? noKeyErr) = await store.SaveAsync("https://openrouter.ai/api/v1", "openai/gpt-6-luna", "");
        Assert.False(noKeyOk);
        Assert.Contains("API-ключ", noKeyErr);

        (bool remoteHttpOk, string? remoteHttpErr) = await store.SaveAsync("http://192.168.1.20:11434/v1", "llama3", "");
        Assert.False(remoteHttpOk);
        Assert.Contains("https://", remoteHttpErr);

        (bool savedOk, string? savedErr) = await store.SaveAsync("https://openrouter.ai/api/v1", "openai/gpt-6-luna", "or-secret-123");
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
    public async Task DirectOpenAiConsultantService_ToolCallsSearchVacancies_PreservesStaticPrefixForPromptCaching()
    {
        RecordingHandler handler = new();
        InMemoryLocalAiConfigStore config = new();
        await config.SaveAsync("https://openrouter.ai/api/v1", "openai/gpt-6-luna", "sk-test-token");

        InMemoryLocalVacancies localVacancies = new(
        [
            new VacancyDto
            {
                Id = Guid.NewGuid(),
                Title = "Junior Python Developer",
                Company = "TechCorp",
                Skills = ["Python", "Django"],
                WorkFormat = WorkFormat.Remote,
                ExperienceMonths = 6,
                SalaryMin = 1500,
                Currency = "USD"
            },
            new VacancyDto
            {
                Id = Guid.NewGuid(),
                Title = "Senior Python Architect",
                Company = "OfficeCorp",
                Skills = ["Python"],
                WorkFormat = WorkFormat.Office,
                ExperienceMonths = 60,
                SalaryMin = 5000,
                Currency = "USD"
            },
            new VacancyDto
            {
                Id = Guid.NewGuid(),
                Title = "Accountant",
                Company = "FinCo",
                Skills = ["Excel"],
                WorkFormat = WorkFormat.Office,
                SalaryMin = 800,
                Currency = "USD"
            }
        ]);

        using HttpClient http = new(handler);
        DirectOpenAiConsultantService service = new(http, config, localVacancies);

        int callCount = 0;
        handler.NextResponse = () =>
        {
            callCount++;
            return callCount switch
            {
                // Turn 1, pass 1: LLM invokes search_vacancies tool
                1 => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_1\",\"type\":\"function\",\"function\":{\"name\":\"search_vacancies\",\"arguments\":\"{\\\"skills\\\":[\\\"Python\\\"],\\\"work_format\\\":\\\"remote\\\",\\\"max_experience_months\\\":12,\\\"min_salary\\\":1000}\"}}]},\"finish_reason\":\"tool_calls\"}]}\n\n" +
                        "data: [DONE]\n\n",
                        Encoding.UTF8,
                        "text/event-stream")
                },
                // Turn 1, pass 2: LLM streams grounded answer after receiving tool result
                2 => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "data: {\"choices\":[{\"delta\":{\"content\":\"Знайдено \"}}]}\n\n" +
                        "data: {\"choices\":[{\"delta\":{\"content\":\"Junior Python Developer.\"},\"finish_reason\":\"stop\"}]}\n\n" +
                        "data: [DONE]\n\n",
                        Encoding.UTF8,
                        "text/event-stream")
                },
                // Turn 2: follow-up answered directly without calling search_vacancies again
                _ => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "data: {\"choices\":[{\"delta\":{\"content\":\"Вона найкраще підходить для джуніора.\"},\"finish_reason\":\"stop\"}]}\n\n" +
                        "data: [DONE]\n\n",
                        Encoding.UTF8,
                        "text/event-stream")
                }
            };
        };

        List<AiStreamEvent> turn1Events = [];
        await foreach (AiStreamEvent e in service.SendMessageAsync("Віддалена робота на Python для джуніора від $1000"))
        {
            turn1Events.Add(e);
        }

        AiVacanciesEvent vacanciesEvent = Assert.Single(turn1Events.OfType<AiVacanciesEvent>());
        Assert.True(vacanciesEvent.Exact);
        Assert.Equal("Junior Python Developer", Assert.Single(vacanciesEvent.Items).Title);
        Assert.Equal("Знайдено Junior Python Developer.", string.Concat(turn1Events.OfType<AiDeltaEvent>().Select(d => d.Text)));
        Assert.Single(turn1Events.OfType<AiDoneEvent>());

        // Turn 2 follow-up: 1 LLM call, no duplicate vacancy cards, byte-identical static system prompt & history prefix!
        List<AiStreamEvent> turn2Events = [];
        await foreach (AiStreamEvent e in service.SendMessageAsync("Яка з них найцікавіша?"))
        {
            turn2Events.Add(e);
        }

        Assert.Empty(turn2Events.OfType<AiVacanciesEvent>());
        Assert.Equal(3, handler.Requests.Count);
        Assert.DoesNotContain("max_tokens", handler.Requests[0].Body);
        Assert.Contains("\"reasoning_effort\":\"low\"", handler.Requests[0].Body);

        JsonElement req2Messages = JsonDocument.Parse(handler.Requests[1].Body!).RootElement.GetProperty("messages");
        JsonElement req3Messages = JsonDocument.Parse(handler.Requests[2].Body!).RootElement.GetProperty("messages");
        // Every message in pass 2 (system + user + assistant tool_call + tool result) is byte-identical in turn 2's prefix!
        for (int i = 0; i < req2Messages.GetArrayLength(); i++)
        {
            Assert.Equal(req2Messages[i].GetRawText(), req3Messages[i].GetRawText());
        }

        // ResetConversation clears history cleanly.
        service.ResetConversation();
        await foreach (var _ in service.SendMessageAsync("Новий діалог")) { }
        JsonElement req4Messages = JsonDocument.Parse(handler.Requests[3].Body!).RootElement.GetProperty("messages");
        Assert.Equal(2, req4Messages.GetArrayLength()); // only static system + new user message
    }

    [Fact]
    public async Task DirectOpenAiConsultantService_RelaxesSecondaryFiltersAndReportsNonStopFinishReason()
    {
        RecordingHandler handler = new();
        InMemoryLocalAiConfigStore config = new();
        await config.SaveAsync("https://openrouter.ai/api/v1", "openai/gpt-6-luna", "sk-test-token");

        InMemoryLocalVacancies localVacancies = new(
        [
            new VacancyDto
            {
                Id = Guid.NewGuid(),
                Title = "Python Backend Developer",
                Company = "Startup",
                Skills = ["Python"],
                WorkFormat = WorkFormat.Remote,
                SalaryMin = 1200,
                Currency = "USD"
            }
        ]);

        using HttpClient http = new(handler);
        DirectOpenAiConsultantService service = new(http, config, localVacancies);

        int call = 0;
        handler.NextResponse = () =>
        {
            call++;
            return call == 1
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_1\",\"type\":\"function\",\"function\":{\"name\":\"search_vacancies\",\"arguments\":\"{\\\"skills\\\":[\\\"Python\\\"],\\\"min_salary\\\":9000}\"}}]},\"finish_reason\":\"tool_calls\"}]}\n\n" +
                        "data: [DONE]\n\n",
                        Encoding.UTF8,
                        "text/event-stream")
                }
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "data: {\"choices\":[{\"delta\":{\"content\":\"Часткова відповідь\"},\"finish_reason\":\"length\"}]}\n\n" +
                        "data: [DONE]\n\n",
                        Encoding.UTF8,
                        "text/event-stream")
                };
        };

        List<AiStreamEvent> events = [];
        await foreach (AiStreamEvent e in service.SendMessageAsync("Python від $9000"))
        {
            events.Add(e);
        }

        AiVacanciesEvent relaxedEvent = Assert.Single(events.OfType<AiVacanciesEvent>());
        Assert.False(relaxedEvent.Exact);
        Assert.Contains("min_salary", relaxedEvent.Relaxed);
        Assert.Equal("Python Backend Developer", Assert.Single(relaxedEvent.Items).Title);

        string text = string.Concat(events.OfType<AiDeltaEvent>().Select(d => d.Text));
        Assert.Contains("Часткова відповідь", text);
        Assert.Contains("ліміт довжини", text);
    }

    [Fact]
    public async Task DirectOpenAiConsultantService_WhenProviderRejectsTools_FallsBackToPlainChat()
    {
        RecordingHandler handler = new();
        InMemoryLocalAiConfigStore config = new();
        await config.SaveAsync("http://localhost:11434/v1", "tiny-local-model", "");
        InMemoryLocalVacancies localVacancies = new(
        [
            new VacancyDto { Id = Guid.NewGuid(), Title = "Go Engineer", Company = "CloudCo", Skills = ["Go"] }
        ]);

        using HttpClient http = new(handler);
        DirectOpenAiConsultantService service = new(http, config, localVacancies);

        int call = 0;
        handler.NextResponse = () =>
        {
            call++;
            return call == 1
                ? new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"This model does not support tools."}}""", Encoding.UTF8, "application/json")
                }
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "data: {\"choices\":[{\"delta\":{\"content\":\"Відповідь без інструментів.\"},\"finish_reason\":\"stop\"}]}\n\n" +
                        "data: [DONE]\n\n",
                        Encoding.UTF8,
                        "text/event-stream")
                };
        };

        List<AiStreamEvent> events = [];
        await foreach (AiStreamEvent e in service.SendMessageAsync("Go вакансії"))
        {
            events.Add(e);
        }

        Assert.Equal("Відповідь без інструментів.", string.Concat(events.OfType<AiDeltaEvent>().Select(d => d.Text)));
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("\"tools\"", handler.Requests[0].Body);
        Assert.DoesNotContain("\"tools\"", handler.Requests[1].Body);
    }

    [Fact]
    public async Task DirectOpenAiConsultantService_WhenProviderRejectsReasoningEffort_RetriesWithoutIt()
    {
        RecordingHandler handler = new();
        InMemoryLocalAiConfigStore config = new();
        await config.SaveAsync("http://localhost:11434/v1", "non-reasoning-model", "");
        using HttpClient http = new(handler);
        DirectOpenAiConsultantService service = new(http, config);

        int call = 0;
        handler.NextResponse = () =>
        {
            call++;
            return call == 1
                ? new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"Unsupported parameter: reasoning_effort"}}""", Encoding.UTF8, "application/json")
                }
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "data: {\"choices\":[{\"delta\":{\"content\":\"Працює без reasoning_effort.\"},\"finish_reason\":\"stop\"}]}\n\n" +
                        "data: [DONE]\n\n",
                        Encoding.UTF8,
                        "text/event-stream")
                };
        };

        List<AiStreamEvent> events = [];
        await foreach (AiStreamEvent e in service.SendMessageAsync("Привіт"))
        {
            events.Add(e);
        }

        Assert.Equal("Працює без reasoning_effort.", string.Concat(events.OfType<AiDeltaEvent>().Select(d => d.Text)));
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("\"reasoning_effort\":\"low\"", handler.Requests[0].Body);
        Assert.DoesNotContain("reasoning_effort", handler.Requests[1].Body);
    }

    [Fact]
    public async Task DirectOpenAiConsultantService_SearchVacanciesTool_ConvertsUahSalaryCurrencyAcrossCurrencies()
    {
        RecordingHandler handler = new();
        InMemoryLocalAiConfigStore config = new();
        await config.SaveAsync("https://openrouter.ai/api/v1", "openai/gpt-6-luna", "sk-test");
        InMemoryLocalVacancies localVacancies = new(
        [
            new VacancyDto { Id = Guid.NewGuid(), Title = "Java Dev High", Company = "PayWave", Skills = ["Java"], SalaryMin = 2100, SalaryMax = 2600, Currency = "EUR", WorkFormat = WorkFormat.Remote },
            new VacancyDto { Id = Guid.NewGuid(), Title = "Java Dev Low", Company = "SmallCo", Skills = ["Java"], SalaryMin = 40000, SalaryMax = 50000, Currency = "UAH", WorkFormat = WorkFormat.Remote }
        ]);

        using HttpClient http = new(handler);
        DirectOpenAiConsultantService service = new(http, config, localVacancies);

        int call = 0;
        handler.NextResponse = () =>
        {
            call++;
            return call == 1
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_1\",\"type\":\"function\",\"function\":{\"name\":\"search_vacancies\",\"arguments\":\"{\\\"skills\\\":[\\\"Java\\\"],\\\"min_salary\\\":70000,\\\"salary_currency\\\":\\\"UAH\\\"}\"}}]},\"finish_reason\":\"tool_calls\"}]}\n\n" +
                        "data: [DONE]\n\n",
                        Encoding.UTF8,
                        "text/event-stream")
                }
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "data: {\"choices\":[{\"delta\":{\"content\":\"Знайдено PayWave.\"},\"finish_reason\":\"stop\"}]}\n\n" +
                        "data: [DONE]\n\n",
                        Encoding.UTF8,
                        "text/event-stream")
                };
        };

        List<AiStreamEvent> events = [];
        await foreach (AiStreamEvent e in service.SendMessageAsync("Java від 70к грн"))
        {
            events.Add(e);
        }

        AiVacanciesEvent matched = Assert.Single(events.OfType<AiVacanciesEvent>());
        Assert.True(matched.Exact);
        Assert.Equal("PayWave", Assert.Single(matched.Items).Company);

        // Переконуємося, що tool-відповідь містить приблизний гривневий еквівалент для EUR-вакансії.
        Assert.Equal(2, handler.Requests.Count);
        using JsonDocument secondReq = JsonDocument.Parse(handler.Requests[1].Body!);
        string toolContent = secondReq.RootElement
            .GetProperty("messages")
            .EnumerateArray()
            .Last(m => m.GetProperty("role").GetString() == "tool")
            .GetProperty("content")
            .GetString()!;
        Assert.Contains("2100–2600 EUR (~94500–117000 UAH)", toolContent);
    }

    [Fact]
    public async Task AIConsultantViewModel_LongStream_ThrottlesTextUpdatesAndDefersMarkdownUntilDone()
    {
        FakeGateway gateway = new();
        InMemoryApiEndpointStore endpointStore = new(new Uri("http://localhost:3000"));
        endpointStore.SetOfflineMode(true);
        InMemoryLocalAiConfigStore aiConfig = new();
        await aiConfig.SaveAsync("https://openrouter.ai/api/v1", "openai/gpt-6-luna", "sk-live");

        SteppingTimeProvider clock = new();
        const int tokenCount = 1_500;
        BurstOfflineAi burstAi = new(tokenCount, clock, TimeSpan.FromMilliseconds(10));

        AIConsultantViewModel vm = new(
            gateway,
            new WeakReferenceMessenger(),
            time: clock,
            apiEndpointStore: endpointStore,
            localAiConfig: aiConfig,
            offlineAi: burstAi);

        int textNotifications = 0;
        int markdownNotificationsDuringStream = 0;
        int markdownNotificationsTotal = 0;
        AIChatMessageViewModel? streamedReply = null;

        vm.Messages.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is null) return;
            foreach (AIChatMessageViewModel msg in e.NewItems)
            {
                if (!msg.IsBot) continue;
                streamedReply = msg;
                msg.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(AIChatMessageViewModel.Text))
                    {
                        textNotifications++;
                    }
                    else if (args.PropertyName == nameof(AIChatMessageViewModel.MarkdownText))
                    {
                        markdownNotificationsTotal++;
                        if (msg.IsStreaming)
                        {
                            markdownNotificationsDuringStream++;
                        }
                    }
                };
            }
        };

        vm.InputText = "Розпиши 12-тижневий план підготовки";
        await vm.SendMessageCommand.ExecuteAsync(null);

        Assert.NotNull(streamedReply);
        Assert.False(streamedReply!.IsStreaming);
        Assert.True(streamedReply.IsNotStreaming);
        Assert.Equal(streamedReply.Text, streamedReply.MarkdownText);
        Assert.Equal(tokenCount, streamedReply.Text.Split("• ", StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.InRange(textNotifications, 1, 165); // ~10 Гц за 15 симульованих секунд замість 1500
        Assert.Equal(0, markdownNotificationsDuringStream);
        Assert.Equal(1, markdownNotificationsTotal);
    }

    [Fact]
    public async Task AIConsultantViewModel_StopStreamingCommand_CancelsActiveStreamAndKeepsPartialReply()
    {
        FakeGateway gateway = new();
        InMemoryApiEndpointStore endpointStore = new(new Uri("http://localhost:3000"));
        endpointStore.SetOfflineMode(true);
        InMemoryLocalAiConfigStore aiConfig = new();
        await aiConfig.SaveAsync("https://openrouter.ai/api/v1", "openai/gpt-6-luna", "sk-live");

        TaskCompletionSource firstChunkSent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellableOfflineAi fakeOfflineAi = new(firstChunkSent);

        AIConsultantViewModel vm = new(
            gateway,
            new WeakReferenceMessenger(),
            apiEndpointStore: endpointStore,
            localAiConfig: aiConfig,
            offlineAi: fakeOfflineAi);

        vm.InputText = "Розкажи детально";
        Task sendTask = vm.SendMessageCommand.ExecuteAsync(null);
        await firstChunkSent.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(vm.IsThinking);
        Assert.False(vm.IsNotThinking);

        vm.StopStreamingCommand.Execute(null);
        await sendTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsThinking);
        Assert.True(vm.IsNotThinking);
        Assert.False(vm.Messages.Last().IsStreaming);
        Assert.Equal("Початок відповіді...", vm.Messages.Last().Text);
        Assert.Equal("Початок відповіді...", vm.Messages.Last().MarkdownText);
    }

    [Fact]
    public void OfflineSiteCollector_ParseDouRss_DecodesDoubleEncodedNbspEntities()
    {
        const string rss = """
            <?xml version="1.0" encoding="utf-8"?>
            <rss version="2.0">
              <channel>
                <item>
                  <title>Senior .NET, до&amp;nbsp;$3500 в Genesis&amp;nbsp;Tech, Київ</title>
                  <link>https://jobs.dou.ua/companies/genesis/vacancies/12345/</link>
                  <description>&lt;p&gt;Опис&amp;nbsp;вакансії&lt;/p&gt;</description>
                  <pubDate>Mon, 07 Dec 2026 10:00:00 GMT</pubDate>
                </item>
              </channel>
            </rss>
            """;

        IReadOnlyList<VacancyDto> parsed = OfflineSiteCollector.ParseDouRss(rss, ".NET");

        VacancyDto vacancy = Assert.Single(parsed);
        Assert.Equal("Senior .NET, до $3500", vacancy.Title);
        Assert.Equal("Genesis Tech", vacancy.Company);
        Assert.DoesNotContain("&nbsp;", vacancy.Title);
        Assert.DoesNotContain("&nbsp;", vacancy.Description);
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
        await aiConfig.SaveAsync("https://openrouter.ai/api/v1", "openai/gpt-6-luna", "sk-live");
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
        vm.AiModelInput = "openai/gpt-6-luna";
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

    private sealed class SteppingTimeProvider : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan delta) => _ticks += delta.Ticks;
    }

    private sealed class BurstOfflineAi(int tokenCount, SteppingTimeProvider clock, TimeSpan perToken) : IOfflineAiConsultantService
    {
        public async IAsyncEnumerable<AiStreamEvent> SendMessageAsync(
            string text,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.Yield();
            for (int i = 1; i <= tokenCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                yield return new AiDeltaEvent { Text = $"• **Тиждень {i}**: практика `C#` та системного дизайну\n" };
                clock.Advance(perToken);
            }

            yield return new AiDoneEvent();
        }

        public async IAsyncEnumerable<AiStreamEvent> AnalyzeVacanciesAsync(
            IReadOnlyList<VacancyDto> vacancies,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public void ResetConversation() { }
    }

    private sealed class CancellableOfflineAi(TaskCompletionSource firstChunkSent) : IOfflineAiConsultantService
    {
        public async IAsyncEnumerable<AiStreamEvent> SendMessageAsync(
            string text,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            yield return new AiDeltaEvent { Text = "Початок відповіді..." };
            firstChunkSent.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        }

        public async IAsyncEnumerable<AiStreamEvent> AnalyzeVacanciesAsync(
            IReadOnlyList<VacancyDto> vacancies,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public void ResetConversation() { }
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
