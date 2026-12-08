// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: тести збору кандидатів, відбору моделлю й живого пошуку на сайтах ШІ-консультанта (issue #62); перевірено: dotnet test, самоперевірка автора (§8)

using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Waterfall.Repository.Entities;
using Waterfall.Repository.Helpers;
using Waterfall.Services.Configuration;
using Waterfall.Services.Interfaces;
using Waterfall.Services.Llm;
using Waterfall.Services.Models.Ai;
using Waterfall.Services.Models.Vacancies;

namespace Waterfall.Services.Tests;

/// <summary>
/// Консультант збирає кандидатів у базі за фільтром і пошуковими запитами-здогадками, коли доречних замало — шукає на сайтах,
/// а знайдених кандидатів відбирає моделлю за описами. Збої відбору й живого пошуку не обривають відповідь.
/// </summary>
public sealed class AIConsultantSearchAndRerankTests
{
    private readonly FakeChatSessionRepository _chatRepository = new();
    private readonly FakeCatalogService _catalog = new();
    private readonly ScriptedLlmClientProvider _llm = new();
    private readonly FakeLogger<AIConsultantService> _logger = new();
    private readonly Guid _userId = Guid.NewGuid();

    private AIConsultantService CreateService(ILiveVacancySearch? liveSearch = null, AiConsultantOptions? options = null) =>
        new(_chatRepository, _catalog, _llm, Options.Create(options ?? new AiConsultantOptions()), _logger, liveSearch);

    private static VacancyDto Vacancy(string title, string description = "опис", WorkFormat format = WorkFormat.Remote) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        Company = "Acme",
        Description = description,
        Category = "Other",
        Location = "Київ",
        WorkFormat = format,
        Currency = "USD",
        Source = JobSource.WorkUa,
        SourceUrl = "https://example.com/job",
        Skills = [],
        PublishedAt = DateTimeOffset.UtcNow,
        IsActive = true
    };

    private static string Text(IEnumerable<ChatMessage> messages) =>
        string.Join("\n", messages.Select(message => string.Concat(message.Contents.OfType<TextContent>().Select(content => content.Text))));

    private static async Task<List<AIConsultantStreamItem>> ConsumeAsync(AIConsultantService service, AIConsultantTurn turn)
    {
        List<AIConsultantStreamItem> items = [];
        await foreach (AIConsultantStreamItem item in service.StreamAnswerAsync(turn))
        {
            items.Add(item);
        }

        return items;
    }

    [Fact]
    public async Task ManyCandidates_AreRerankedByModel_AndReasonsReachTheAnswer()
    {
        List<VacancyDto> sales = Enumerable.Range(1, 8).Select(i => Vacancy($"Менеджер з продажу {i}")).ToList();
        _catalog.Vacancies.AddRange(sales);
        _llm.Extract.Respond("{\"queries\":[\"менеджер з продажу\"],\"soft_criteria\":\"багато спілкування з людьми\"}");
        _llm.Rerank.Respond("{\"picks\":[{\"index\":3,\"reason\":\"Щоденні зустрічі з клієнтами\"},{\"index\":1,\"reason\":\"Робота з партнерами\"}]}");
        _llm.Chat.Stream("Ось дві вакансії.");
        AIConsultantService service = CreateService();

        AIConsultantTurn turn = await service.PrepareAsync(_userId, null, "хочу роботу, де багато спілкування з людьми");
        await ConsumeAsync(service, turn);

        Assert.Equal([sales[2].Id, sales[0].Id], turn.Vacancies.Select(v => v.Id));
        Assert.True(turn.Exact);

        string rerankPrompt = Text(_llm.Rerank.Calls[0].Messages);
        Assert.Contains("багато спілкування з людьми", rerankPrompt, StringComparison.Ordinal);
        Assert.Contains(UntrustedPromptText.OpenTag, rerankPrompt, StringComparison.Ordinal);
        Assert.Contains("8. назва: Менеджер з продажу 8", rerankPrompt, StringComparison.Ordinal);
        Assert.DoesNotContain(sales[0].Id.ToString(), rerankPrompt, StringComparison.Ordinal);

        string answerPrompt = Text(_llm.Chat.Calls[0].Messages);
        Assert.Contains("чому відібрано: Щоденні зустрічі з клієнтами", answerPrompt, StringComparison.Ordinal);
        Assert.Contains("Нечіткі побажання: багато спілкування з людьми", answerPrompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rerank_SkipsIndexesOutsideTheListAndRepeats()
    {
        List<VacancyDto> jobs = Enumerable.Range(1, 7).Select(i => Vacancy($"Python Developer {i}")).ToList();
        _catalog.Vacancies.AddRange(jobs);
        _llm.Extract.Respond("{\"search\":\"python\"}");
        _llm.Rerank.Respond("{\"picks\":[{\"index\":0},{\"index\":99},{\"index\":2},{\"index\":2},{\"index\":5}]}");

        AIConsultantTurn turn = await CreateService().PrepareAsync(_userId, null, "python");

        Assert.Equal([jobs[1].Id, jobs[4].Id], turn.Vacancies.Select(v => v.Id));
    }

    [Fact]
    public async Task RerankFailure_FallsBackToSearchOrder()
    {
        List<VacancyDto> jobs = Enumerable.Range(1, 7).Select(i => Vacancy($"Python Developer {i}")).ToList();
        _catalog.Vacancies.AddRange(jobs);
        _llm.Extract.Respond("{\"search\":\"python\"}");
        _llm.Rerank.Throw(new LlmUnavailableException(LlmFailureKind.ServerError, "провайдер недоступний"));

        AIConsultantTurn turn = await CreateService().PrepareAsync(_userId, null, "python");

        Assert.Equal(jobs.Take(5).Select(v => v.Id), turn.Vacancies.Select(v => v.Id));
        Assert.True(turn.Exact);
    }

    [Fact]
    public async Task RerankFailure_ShowsVacanciesNamedLikeTheQueryFirst()
    {
        // Живий прогін 08.12.2026: відбір не встиг за 12 с, і першими пішли перші за пошуком «будь-що з категорії»
        List<VacancyDto> managers = Enumerable.Range(1, 6).Select(i => Vacancy($"Менеджер {i}") with { CategoryGroup = "Sales" }).ToList();
        VacancyDto cashier = Vacancy("Старший касир") with { CategoryGroup = "Sales" };
        _catalog.Vacancies.AddRange(managers);
        _catalog.Vacancies.Add(cashier);
        _llm.Extract.Respond("{\"category_group\":\"Sales\",\"queries\":[\"касир\"]}");
        _llm.Rerank.Throw(new LlmUnavailableException(LlmFailureKind.Timeout, "відбір не встиг"));

        AIConsultantTurn turn = await CreateService().PrepareAsync(_userId, null, "касир");

        Assert.Equal(cashier.Id, turn.Vacancies[0].Id);
        Assert.Equal(5, turn.Vacancies.Count);
        Assert.True(turn.Exact);
    }

    [Fact]
    public async Task CatchAllCategory_IsNotSearchedOnItsOwn_WhenThereAreQueries()
    {
        // «Електрик у Житомирі»: модель дала категорію Other, і пошук «будь-що з Other» приніс слюсаря й піцайоло
        List<VacancyDto> unrelated = new[] { "Слюсар-сантехнік", "Зварювальник", "Піцайоло" }
            .Select(title => Vacancy(title) with { CategoryGroup = "Other" })
            .ToList();
        VacancyDto electrician = Vacancy("Технік-електрик") with { CategoryGroup = "Other" };
        _catalog.Vacancies.AddRange(unrelated);
        _catalog.Vacancies.Add(electrician);
        _llm.Extract.Respond("{\"category_group\":\"Other\",\"queries\":[\"електрик\"]}");
        _llm.Rerank.Throw(new LlmUnavailableException(LlmFailureKind.Timeout, "відбір не встиг"));

        AIConsultantTurn turn = await CreateService().PrepareAsync(_userId, null, "Шукаю роботу електриком");

        Assert.Equal([electrician.Id], turn.Vacancies.Select(v => v.Id));
        Assert.Equal(["електрик"], _catalog.Queries.Select(query => query.Search));
    }

    [Fact]
    public async Task RerankFailure_CountsOnlyTitleMatchesAsRelevant_WhenDecidingOnLiveSearch()
    {
        // Раніше неперевірені кандидати вважалися доречними: консультант не йшов на сайти й показував сміття з бази
        _catalog.Vacancies.AddRange(Enumerable.Range(1, 5).Select(i => Vacancy($"Менеджер {i}") with { CategoryGroup = "Sales" }));
        FakeLiveSearch live = new(_catalog, []);
        _llm.Extract.Respond("{\"category_group\":\"Sales\",\"queries\":[\"касир\"]}");
        _llm.Rerank.Throw(new LlmUnavailableException(LlmFailureKind.Timeout, "відбір не встиг"));
        _llm.Extract.Respond("{\"category_group\":\"Sales\",\"queries\":[\"менеджер\"]}");
        _llm.Rerank.Throw(new LlmUnavailableException(LlmFailureKind.Timeout, "відбір не встиг"));
        AIConsultantService service = CreateService(live);

        AIConsultantTurn noMatches = await service.PrepareAsync(_userId, null, "касир");
        AIConsultantTurn fiveMatches = await service.PrepareAsync(_userId, null, "менеджер");

        Assert.True(noMatches.LiveSearchPending);
        Assert.False(fiveMatches.LiveSearchPending);
        Assert.Equal(5, fiveMatches.Vacancies.Count);
        Assert.True(fiveMatches.Exact);
    }

    [Fact]
    public async Task RerankFindsNothingSuitable_ShowsNearestWithDisclaimer()
    {
        _catalog.Vacancies.AddRange(Enumerable.Range(1, 7).Select(i => Vacancy($"Python Developer {i}")));
        _llm.Extract.Respond("{\"search\":\"python\",\"soft_criteria\":\"без дедлайнів\"}");
        _llm.Rerank.Respond("{\"picks\":[]}");

        AIConsultantTurn turn = await CreateService().PrepareAsync(_userId, null, "python без дедлайнів");

        Assert.Equal(5, turn.Vacancies.Count);
        Assert.False(turn.Exact);
        Assert.NotNull(turn.Disclaimer);
    }

    [Fact]
    public async Task FewCandidates_AreStillChecked_SoMisfitsAreNotShownAsExact()
    {
        // Знайдено на прогоні з реальною базою: на «junior Python» пошук приніс двох архітекторів
        VacancyDto architect = Vacancy("Solution Architect", "Проєктування архітектури, 7+ років досвіду");
        VacancyDto junior = Vacancy("Junior Python Developer", "Менторство для початківців");
        _catalog.Vacancies.AddRange([architect, junior]);
        _llm.Extract.Respond("{\"search\":\"python\"}");
        _llm.Extract.Respond("{\"search\":\"python\"}");
        _llm.Rerank.Respond("{\"picks\":[{\"index\":2,\"reason\":\"Junior-позиція з менторством\"}]}");
        _llm.Rerank.Respond("{\"picks\":[]}");
        AIConsultantService service = CreateService();

        AIConsultantTurn one = await service.PrepareAsync(_userId, null, "junior python з менторством");
        AIConsultantTurn none = await service.PrepareAsync(_userId, null, "junior python з менторством");

        Assert.Equal([junior.Id], one.Vacancies.Select(v => v.Id));
        Assert.True(one.Exact);
        Assert.False(none.Exact);
        Assert.NotNull(none.Disclaimer);
        Assert.Equal(2, _llm.Rerank.CallCount);
    }

    [Fact]
    public async Task Rerank_SeesDutiesAfterALongCompanyIntro()
    {
        string intro = string.Concat(Enumerable.Repeat("Ми лідер ринку з багаторічною історією. ", 40));
        string description = intro + "Обов'язки: дзвінки клієнтам і проведення зустрічей.";
        _catalog.Vacancies.AddRange([Vacancy("Менеджер", description), Vacancy("Рекрутер")]);
        _llm.Extract.Respond("{\"search\":\"менеджер\",\"soft_criteria\":\"багато спілкування\"}");
        _llm.Rerank.Respond("{\"picks\":[{\"index\":1}]}");

        await CreateService().PrepareAsync(_userId, null, "робота з людьми");

        string rerankPrompt = Text(_llm.Rerank.Calls[0].Messages);
        Assert.Contains("Ми лідер ринку", rerankPrompt, StringComparison.Ordinal);
        Assert.Contains("… Обов'язки: дзвінки клієнтам", rerankPrompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Excerpt_StartsAtASectionHeading_NotAtAWordInsideASentence()
    {
        // Справжній випадок: «досвід не обов'язковий» в описі банку стояв раніше за розділ «Що потрібно буде робити?»
        string intro = string.Concat(Enumerable.Repeat("Банк запрошує до команди активних людей. ", 30));
        string description = intro + "І найголовніше — досвід не обов’язковий! Ми всього навчимо.\nЩо потрібно буде робити?\nСпілкуватися з клієнтами.";
        _catalog.Vacancies.AddRange([Vacancy("Менеджер", description), Vacancy("Рекрутер")]);
        _llm.Extract.Respond("{\"search\":\"менеджер\"}");
        _llm.Rerank.Respond("{\"picks\":[{\"index\":1}]}");

        await CreateService().PrepareAsync(_userId, null, "менеджер");

        string rerankPrompt = Text(_llm.Rerank.Calls[0].Messages);
        Assert.Contains("… Що потрібно буде робити? Спілкуватися з клієнтами.", rerankPrompt, StringComparison.Ordinal);
        Assert.DoesNotContain("… обов’язковий", rerankPrompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SameVacancyOnTwoSites_IsShownOnce_WithTheFullerDescription()
    {
        VacancyDto fromList = Vacancy("Водій-експедитор на авто компанії", "Мережа магазинів шукає водія.") with { Company = "BEERLAND" };
        VacancyDto fromPage = Vacancy("Водій-експедитор  на авто компанії", "Мережа магазинів шукає водія. Обов'язки: доставка. Графік 5/2.")
            with { Company = "Beerland", Source = JobSource.RobotaUa };
        VacancyDto other = Vacancy("Водій категорії C");
        _catalog.Vacancies.AddRange([fromList, fromPage, other]);
        _llm.Extract.Respond("{\"search\":\"водій\"}");
        _llm.Rerank.Respond("{\"picks\":[{\"index\":1},{\"index\":2}]}");

        AIConsultantTurn turn = await CreateService().PrepareAsync(_userId, null, "водій");

        Assert.Equal([fromPage.Id, other.Id], turn.Vacancies.Select(v => v.Id));
        Assert.Contains("Кандидати (2)", Text(_llm.Rerank.Calls[0].Messages), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EnoughKeywordHits_ButFewRelevant_StillSearchTheSites()
    {
        // П'ять збігів за словом «водій», але доречні лише два: раніше консультант на сайти не йшов
        _catalog.Vacancies.AddRange(Enumerable.Range(1, 5).Select(i => Vacancy($"Водій {i}")));
        FakeLiveSearch live = new(_catalog, []);
        _llm.Extract.Respond("{\"search\":\"водій\"}");
        _llm.Rerank.Respond("{\"picks\":[{\"index\":1},{\"index\":2}]}");
        _llm.Extract.Respond("{\"search\":\"водій\"}");
        _llm.Rerank.Respond("{\"picks\":[]}");
        _llm.Extract.Respond("{\"search\":\"водій\"}");
        _llm.Rerank.Respond("{\"picks\":[{\"index\":1},{\"index\":2},{\"index\":3},{\"index\":4},{\"index\":5}]}");
        AIConsultantService service = CreateService(live);

        AIConsultantTurn fewRelevant = await service.PrepareAsync(_userId, null, "водій");
        AIConsultantTurn noneRelevant = await service.PrepareAsync(_userId, null, "водій");
        AIConsultantTurn allRelevant = await service.PrepareAsync(_userId, null, "водій");

        Assert.True(fewRelevant.LiveSearchPending);
        Assert.True(noneRelevant.LiveSearchPending);
        Assert.False(allRelevant.LiveSearchPending);
        Assert.Equal(5, allRelevant.Vacancies.Count);
    }

    [Fact]
    public async Task Queries_FindCandidatesTheFilterAloneWouldMiss()
    {
        VacancyDto sales = Vacancy("Менеджер з продажу");
        VacancyDto recruiter = Vacancy("Рекрутер");
        VacancyDto developer = Vacancy("Java Developer");
        _catalog.Vacancies.AddRange([sales, recruiter, developer]);
        _llm.Extract.Respond("{\"queries\":[\"менеджер з продажу\",\"рекрутер\"],\"soft_criteria\":\"багато спілкування\",\"work_format\":[\"remote\"]}");

        AIConsultantTurn turn = await CreateService().PrepareAsync(_userId, null, "щось, де багато спілкування, віддалено");

        Assert.Equal([sales.Id, recruiter.Id], turn.Vacancies.Select(v => v.Id));
        // Без суті запиту в фільтрі шукаємо лише за здогадками; умови діалогу діють і для них
        Assert.Equal(["менеджер з продажу", "рекрутер"], _catalog.Queries.Select(query => query.Search));
        Assert.All(_catalog.Queries, query =>
        {
            Assert.Equal(WorkFormat.Remote, query.WorkFormat);
            Assert.Null(query.Skills);
            Assert.Null(query.CategoryGroup);
        });
    }

    [Fact]
    public async Task Queries_And_SoftCriteria_PersistAcrossTurns_AndCanBeCleared()
    {
        _llm.Extract.Respond("{\"queries\":[\"рекрутер\",\"HR\"],\"soft_criteria\":\"багато спілкування\",\"city_slug\":\"Kyiv\"}");
        _llm.Extract.Respond("{\"location\":\"Львів\",\"city_slug\":\"lviv\"}");
        _llm.Extract.Respond("{\"clear\":[\"soft_criteria\",\"location\"]}");
        AIConsultantService service = CreateService();

        AIConsultantTurn first = await service.PrepareAsync(_userId, null, "робота з людьми в Києві");
        AIConsultantTurn second = await service.PrepareAsync(_userId, first.SessionId, "а у Львові?");
        AIConsultantTurn third = await service.PrepareAsync(_userId, first.SessionId, "місто не важливе, і побажання теж");

        Assert.Equal(["рекрутер", "HR"], first.Filter.Queries);
        Assert.Equal("kyiv", first.Filter.CitySlug);
        Assert.Equal(["рекрутер", "HR"], second.Filter.Queries);
        Assert.Equal("lviv", second.Filter.CitySlug);
        Assert.Equal("багато спілкування", second.Filter.SoftCriteria);
        Assert.Null(third.Filter.SoftCriteria);
        Assert.Null(third.Filter.CitySlug);
        Assert.Equal(["рекрутер", "HR"], third.Filter.Queries);
    }

    [Fact]
    public async Task InvalidCitySlug_IsDropped()
    {
        _llm.Extract.Respond("{\"search\":\"python\",\"city_slug\":\"Київ/../admin\"}");

        AIConsultantTurn turn = await CreateService().PrepareAsync(_userId, null, "python у Києві");

        Assert.Null(turn.Filter.CitySlug);
    }

    [Fact]
    public async Task FewCandidates_TriggerLiveSearch_WithStatusesAndUpdatedVacancies()
    {
        VacancyDto existing = Vacancy("Водій-експедитор") with { SalaryMin = 1000, SalaryMax = 1500 };
        _catalog.Vacancies.Add(existing);
        VacancyDto foundOnSite = Vacancy("Водій категорії C") with { SalaryMin = 1200 };
        FakeLiveSearch live = new(_catalog, [foundOnSite]);
        _llm.Extract.Respond("{\"queries\":[\"водій\",\"експедитор\"],\"work_format\":[\"remote\"],\"min_salary\":900,"
            + "\"city_slug\":\"lviv\",\"sites\":[\"workua\",\"robota.ua\",\"workua\",\"linkedin\"],\"pages\":5}");
        _llm.Chat.Stream("Знайшов дві вакансії.");
        AIConsultantService service = CreateService(live);

        AIConsultantTurn turn = await service.PrepareAsync(_userId, null, "робота водієм у Львові від 900$");
        List<AIConsultantStreamItem> items = await ConsumeAsync(service, turn);

        Assert.True(turn.LiveSearchPending);
        Assert.Empty(turn.Vacancies);

        LiveSearchPlan plan = Assert.Single(live.Plans);
        Assert.Equal([JobSource.WorkUa, JobSource.RobotaUa], plan.Sites);
        Assert.Equal("водій", plan.Keywords);
        Assert.True(plan.RemoteOnly);
        Assert.Equal(900, plan.MinSalaryUsd);
        Assert.Equal("lviv", plan.CitySlug);
        Assert.Equal(2, plan.Pages);

        List<string> statuses = items.OfType<AIConsultantStatus>().Select(status => status.Text).ToList();
        Assert.StartsWith("У базі замало підходящих вакансій", statuses[0], StringComparison.Ordinal);
        Assert.Contains(statuses, status => status.StartsWith("Шукаю на сайтах", StringComparison.Ordinal));

        AIConsultantVacancies vacancies = Assert.Single(items.OfType<AIConsultantVacancies>());
        Assert.Equal([existing.Id, foundOnSite.Id], vacancies.Items.Select(v => v.Id));
        int vacanciesAt = items.IndexOf(vacancies);
        Assert.True(vacanciesAt < items.FindIndex(item => item is AIConsultantDelta));
        Assert.IsType<AIConsultantCompleted>(items[^1]);

        // Відповідь і збережене повідомлення спираються на знайдене на сайтах
        Assert.Contains("Водій категорії C", Text(_llm.Chat.Calls[0].Messages), StringComparison.Ordinal);
        Assert.Equal([existing.Id, foundOnSite.Id], _chatRepository.Links.Select(link => link.VacancyId));
    }

    [Fact]
    public async Task LiveSearch_IsSkipped_WhenTheBaseHasEnough_OrNoSearchIsConnected()
    {
        _catalog.Vacancies.AddRange(Enumerable.Range(1, 5).Select(i => Vacancy($"Водій {i}")));
        FakeLiveSearch live = new(_catalog, []);
        _llm.Extract.Respond("{\"search\":\"водій\"}");
        _llm.Extract.Respond("{\"search\":\"пілот\"}");

        AIConsultantTurn enough = await CreateService(live).PrepareAsync(_userId, null, "водій");
        AIConsultantTurn notConnected = await CreateService().PrepareAsync(_userId, null, "пілот");

        Assert.False(enough.LiveSearchPending);
        Assert.False(notConnected.LiveSearchPending);
        Assert.Empty(live.Plans);
    }

    [Fact]
    public async Task LiveSearchFailure_StillAnswers_WithRelaxedResultsFromTheBase()
    {
        VacancyDto office = Vacancy("Водій", format: WorkFormat.Office);
        _catalog.Vacancies.Add(office);
        FakeLiveSearch live = new(_catalog, []) { Failure = new HttpRequestException("сайт недоступний") };
        _llm.Extract.Respond("{\"search\":\"водій\",\"work_format\":[\"remote\"]}");
        _llm.Chat.Stream("Точних збігів немає.");
        AIConsultantService service = CreateService(live);

        AIConsultantTurn turn = await service.PrepareAsync(_userId, null, "водій віддалено");
        List<AIConsultantStreamItem> items = await ConsumeAsync(service, turn);

        AIConsultantVacancies vacancies = Assert.Single(items.OfType<AIConsultantVacancies>());
        Assert.False(vacancies.Exact);
        Assert.Equal([office.Id], vacancies.Items.Select(v => v.Id));
        Assert.Contains("work_format", vacancies.Relaxed);
        Assert.IsType<AIConsultantCompleted>(items[^1]);
    }

    [Fact]
    public async Task Relaxation_KeepsTheWordsFromQueries_WhenSearchIsEmpty()
    {
        // Справжній прогін (грудень 2026): модель поклала посаду лише в queries, і після зняття міста
        // «кухар у Вінниці» показав водія, електромонтера й ріелтора з тієї самої категорії «Other»
        List<VacancyDto> unrelated = new[] { "Водій-експедитор", "Електромонтер", "Ріелтор" }
            .Select(title => Vacancy(title) with { CategoryGroup = "Other" })
            .ToList();
        VacancyDto cook = Vacancy("Піцайоло, кухар-універсал") with { CategoryGroup = "Other" };
        _catalog.Vacancies.AddRange(unrelated);
        _catalog.Vacancies.Add(cook);
        _llm.Extract.Respond("{\"category_group\":\"Other\",\"location\":\"Вінниця\",\"queries\":[\"кухар\"]}");
        _llm.Chat.Stream("У Вінниці збігів немає.");
        AIConsultantService service = CreateService();

        AIConsultantTurn turn = await service.PrepareAsync(_userId, null, "Шукаю роботу кухарем у Вінниці");

        Assert.False(turn.Exact);
        Assert.Equal(["location"], turn.Relaxed);
        Assert.Equal(cook.Id, turn.Vacancies[0].Id);
    }

    /// <summary>
    /// Імітація пошуку на сайтах: знайдене «зберігається» в каталог (як справжній пошук пише в базу) і повертається підсумком.
    /// </summary>
    private sealed class FakeLiveSearch(FakeCatalogService catalog, IReadOnlyList<VacancyDto> found) : ILiveVacancySearch
    {
        public List<LiveSearchPlan> Plans { get; } = [];

        public Exception? Failure { get; init; }

        public async IAsyncEnumerable<LiveSearchProgress> SearchAsync(
            Guid userId,
            LiveSearchPlan plan,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            Plans.Add(plan);
            await Task.Yield();
            yield return new LiveSearchProgress("Шукаю на сайтах: Work.ua — читаю");
            if (Failure is not null)
            {
                throw Failure;
            }

            catalog.Vacancies.AddRange(found);
            yield return new LiveSearchProgress($"На сайтах знайдено вакансій: {found.Count}.", Completed: true, Vacancies: found);
        }
    }
}
