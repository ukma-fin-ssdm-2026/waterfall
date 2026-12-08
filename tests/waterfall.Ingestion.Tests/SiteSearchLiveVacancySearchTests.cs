// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: тести живого пошуку на сайтах для ШІ-консультанта (issue #62); перевірено: dotnet test, самоперевірка автора (§8)
// AI: тест тайм-ауту з уже завершеним сайтом (issue #62); перевірено: dotnet test, самоперевірка автора (§8)
// AI: тест раннього виходу, коли швидкі сайти дали досить вакансій (issue #62); перевірено: dotnet test, самоперевірка автора (§8)
// AI: тест кодів міст Work.ua і Robota.ua в адресах живого пошуку (issue #62); перевірено: dotnet test, самоперевірка автора (§8)

using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
using Waterfall.Api.Workers;
using Waterfall.Repository.Entities;
using Waterfall.Services.Configuration;
using Waterfall.Services.Models.Ai;
using Waterfall.Services.Models.SiteSearch;
using Waterfall.Services.Models.Vacancies;

namespace Waterfall.Ingestion.Tests;

/// <summary>
/// Живий пошук ШІ-консультанта поверх пошуку на сайтах: план стає валідним пакетним запитом,
/// прогрес сайтів — повідомленнями для користувача, а відмова чи вичерпаний час — порожнім підсумком без винятків.
/// </summary>
public class SiteSearchLiveVacancySearchTests
{
    private static readonly Guid UserId = Guid.NewGuid();

    private static readonly LiveSearchPlan AllSites = new(
        [JobSource.Djinni, JobSource.Dou, JobSource.WorkUa, JobSource.RobotaUa, JobSource.Djinni],
        "водій",
        RemoteOnly: true,
        MinSalaryUsd: 900,
        CitySlug: "lviv",
        Pages: 2);

    [Theory]
    [InlineData("zhytomyr", "zhytomyr", "zhitomir")]
    [InlineData("zhitomir", "zhytomyr", "zhitomir")]
    [InlineData("vinnytsia", "vinnytsya", "vinnytsia")]
    [InlineData("odesa", "odesa", "odessa")]
    [InlineData("Kyiv", "kyiv", "kyiv")]
    [InlineData("bila-tserkva", "bila-tserkva", "bila-tserkva")]
    public void BuildRequest_WritesTheCityTheWayEachSiteDoes(string modelSlug, string workUa, string robotaUa)
    {
        // Живий прогін 08.12.2026: robota.ua/zapros/токар/zhytomyr — «такої сторінки не існує», а zhitomir дав 5 вакансій
        MultiSiteSearchRequest request = SiteSearchLiveVacancySearch.BuildRequest(AllSites with { CitySlug = modelSlug });

        Assert.Equal(workUa, request.Requests.Single(r => r.Source == JobSource.WorkUa).City);
        Assert.Equal(robotaUa, request.Requests.Single(r => r.Source == JobSource.RobotaUa).City);
        Assert.Null(request.Requests.Single(r => r.Source == JobSource.Dou).City);
    }

    [Fact]
    public void BuildRequest_AppliesOnlyWhatEachSiteSupports_AndIsValid()
    {
        MultiSiteSearchRequest request = SiteSearchLiveVacancySearch.BuildRequest(AllSites);

        Assert.Equal([JobSource.Djinni, JobSource.Dou, JobSource.WorkUa, JobSource.RobotaUa], request.Requests.Select(r => r.Source!.Value));
        Assert.All(request.Requests, r =>
        {
            Assert.Equal("водій", r.Keywords);
            Assert.True(r.Remote);
        });

        SiteSearchRequest djinni = request.Requests[0];
        SiteSearchRequest dou = request.Requests[1];
        SiteSearchRequest workUa = request.Requests[2];
        SiteSearchRequest robotaUa = request.Requests[3];
        Assert.Equal(900, djinni.SalaryFrom);
        Assert.Null(workUa.SalaryFrom);
        Assert.Equal("lviv", djinni.City);
        Assert.Null(dou.City);
        Assert.Equal(1, dou.Pages);
        Assert.Equal(2, djinni.Pages);
        Assert.True(workUa.ListOnly);
        Assert.False(robotaUa.ListOnly);
        Assert.Equal(SiteSearchLiveVacancySearch.RobotaUaJobPages, robotaUa.MaxJobPages);
        Assert.Null(workUa.MaxJobPages);
        Assert.Equal("lviv", robotaUa.City);

        List<ValidationResult> errors = [];
        Assert.True(Validator.TryValidateObject(request, new ValidationContext(request), errors, validateAllProperties: true),
            string.Join("; ", errors.Select(e => e.ErrorMessage)));
    }

    [Fact]
    public async Task CompletedSearch_ReportsProgress_ThenFoundVacancies()
    {
        VacancyDto found = new() { Id = Guid.NewGuid(), Title = "Водій категорії C", IsActive = true };
        FakeSiteSearch sites = new();
        sites.Statuses.Enqueue(Batch(SiteSearchStates.Running,
            Site(JobSource.Djinni, SiteSearchStates.Completed, found: 12),
            Site(JobSource.WorkUa, SiteSearchStates.Running, pagesDone: 0, pagesTotal: 2)));
        sites.Statuses.Enqueue(Batch(SiteSearchStates.Completed, [found],
            Site(JobSource.Djinni, SiteSearchStates.Completed, found: 12),
            Site(JobSource.WorkUa, SiteSearchStates.Completed, found: 3)));

        List<LiveSearchProgress> steps = await CollectAsync(Create(sites), AllSites);

        Assert.Contains(steps, step => step.Message == "Шукаю на сайтах: Djinni — готово (12), Work.ua — сторінка 1 з 2");
        LiveSearchProgress last = steps[^1];
        Assert.True(last.Completed);
        Assert.Equal([found.Id], last.Vacancies!.Select(v => v.Id));
        Assert.Single(steps, step => step.Completed);
        Assert.Equal(UserId, Assert.Single(sites.StartedBy));
        // Попередній пошук консультанта, що ще дочитує сайт у фоні, не має блокувати наступний
        Assert.True(sites.QueuedBehindActive);
    }

    [Fact]
    public async Task RejectedSearch_EndsAtOnce_WithEmptyResult()
    {
        FakeSiteSearch sites = new() { Rejection = "Попередній пошук ще триває: дочекайтеся його завершення." };

        List<LiveSearchProgress> steps = await CollectAsync(Create(sites), AllSites);

        LiveSearchProgress only = Assert.Single(steps);
        Assert.True(only.Completed);
        Assert.Empty(only.Vacancies!);
        Assert.Contains("Попередній пошук ще триває", only.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SlowSites_StopWaitingAtTheTimeout_WithEmptyResult()
    {
        FakeSiteSearch sites = new() { RunForever = true };
        StepClock clock = new(TimeSpan.FromSeconds(10));
        SiteSearchLiveVacancySearch search = new(
            sites,
            Options.Create(new AiConsultantOptions { LiveSearchTimeout = TimeSpan.FromSeconds(30) }),
            clock,
            TimeSpan.Zero);

        List<LiveSearchProgress> steps = await CollectAsync(search, AllSites);

        LiveSearchProgress last = steps[^1];
        Assert.True(last.Completed);
        Assert.Empty(last.Vacancies!);
        Assert.StartsWith("Не всі сайти встигли", last.Message, StringComparison.Ordinal);
        Assert.InRange(sites.Polls, 1, 5);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(0, false)]
    public async Task FastSitesWithEnoughVacancies_DoNotWaitForSlowOnes(int enough, bool stopsEarly)
    {
        // Живий прогін 08.12.2026: Work.ua дав 14 вакансій за 3 с, а консультант чекав Robota.ua до тайм-ауту
        List<VacancyDto> fast = Enumerable.Range(0, 12).Select(i => new VacancyDto { Id = Guid.NewGuid(), Title = $"Прибиральниця {i}", IsActive = true }).ToList();
        FakeSiteSearch sites = new() { Finished = fast };
        sites.Statuses.Enqueue(Batch(SiteSearchStates.Running,
            Site(JobSource.WorkUa, SiteSearchStates.Completed, found: 12),
            Site(JobSource.RobotaUa, SiteSearchStates.Running)));
        sites.Statuses.Enqueue(Batch(SiteSearchStates.Completed, fast,
            Site(JobSource.WorkUa, SiteSearchStates.Completed, found: 12),
            Site(JobSource.RobotaUa, SiteSearchStates.Completed, found: 0)));
        SiteSearchLiveVacancySearch search = new(
            sites, Options.Create(new AiConsultantOptions { LiveSearchEnough = enough }), TimeProvider.System, TimeSpan.Zero);

        List<LiveSearchProgress> steps = await CollectAsync(search, AllSites);

        LiveSearchProgress last = steps[^1];
        Assert.Equal(12, last.Vacancies!.Count);
        Assert.Equal(stopsEarly, last.Message.StartsWith("Знайдено досить вакансій (12)", StringComparison.Ordinal));
        Assert.Equal(stopsEarly ? 1 : 2, sites.Polls);
    }

    [Fact]
    public async Task SlowSites_AtTheTimeout_KeepVacanciesOfSitesThatAlreadyFinished()
    {
        // Живий прогін 08.12.2026: Work.ua за списком знайшов 15 водіїв за кілька секунд, Robota.ua не встиг,
        // і консультант відповідав без них, бо при тайм-ауті вакансії відкидалися
        VacancyDto driver = new() { Id = Guid.NewGuid(), Title = "Водій категорії С", IsActive = true };
        FakeSiteSearch sites = new() { RunForever = true, Finished = [driver] };
        SiteSearchLiveVacancySearch search = new(
            sites,
            Options.Create(new AiConsultantOptions { LiveSearchTimeout = TimeSpan.FromSeconds(30) }),
            new StepClock(TimeSpan.FromSeconds(10)),
            TimeSpan.Zero);

        List<LiveSearchProgress> steps = await CollectAsync(search, AllSites);

        LiveSearchProgress last = steps[^1];
        Assert.True(last.Completed);
        Assert.Equal([driver.Id], last.Vacancies!.Select(v => v.Id));
        Assert.Equal("Не всі сайти встигли відповісти — відповідаю за тим, що вже знайдено (1).", last.Message);
    }

    private static SiteSearchLiveVacancySearch Create(FakeSiteSearch sites) =>
        new(sites, Options.Create(new AiConsultantOptions()), TimeProvider.System, TimeSpan.Zero);

    private static async Task<List<LiveSearchProgress>> CollectAsync(SiteSearchLiveVacancySearch search, LiveSearchPlan plan)
    {
        List<LiveSearchProgress> steps = [];
        await foreach (LiveSearchProgress step in search.SearchAsync(UserId, plan))
        {
            steps.Add(step);
        }

        return steps;
    }

    private static SiteSearchItemStatusDto Site(JobSource source, string state, int found = 0, int pagesDone = 0, int pagesTotal = 1) =>
        new() { Source = source, State = state, Found = found, PagesDone = pagesDone, PagesTotal = pagesTotal };

    private static MultiSiteSearchStatusDto Batch(string state, params SiteSearchItemStatusDto[] sites) =>
        Batch(state, null, sites);

    private static MultiSiteSearchStatusDto Batch(string state, IReadOnlyList<VacancyDto>? vacancies, params SiteSearchItemStatusDto[] sites) =>
        new() { Id = Guid.NewGuid(), State = state, Sites = sites, Vacancies = vacancies };

    private sealed class FakeSiteSearch : ISiteSearchService
    {
        public Queue<MultiSiteSearchStatusDto> Statuses { get; } = new();

        public string? Rejection { get; init; }

        public bool RunForever { get; init; }

        public List<Guid> StartedBy { get; } = [];

        public int Polls { get; private set; }

        public IReadOnlyList<VacancyDto> Finished { get; init; } = [];

        public bool? QueuedBehindActive { get; private set; }

        public MultiSiteSearchStart StartBatch(MultiSiteSearchRequest request, Guid userId, bool queueBehindActive = false)
        {
            StartedBy.Add(userId);
            QueuedBehindActive = queueBehindActive;
            return Rejection is not null
                ? new MultiSiteSearchStart(null, Rejection)
                : new MultiSiteSearchStart(Batch(SiteSearchStates.Queued, Site(JobSource.Djinni, SiteSearchStates.Queued)), null);
        }

        public Task<MultiSiteSearchStatusDto?> GetBatchAsync(Guid id, Guid userId, CancellationToken ct = default)
        {
            Polls++;
            MultiSiteSearchStatusDto status = RunForever || Statuses.Count == 0
                ? Batch(SiteSearchStates.Running, Site(JobSource.Djinni, SiteSearchStates.Running))
                : Statuses.Dequeue();
            return Task.FromResult<MultiSiteSearchStatusDto?>(status);
        }

        public Task<IReadOnlyList<VacancyDto>> GetFinishedBatchVacanciesAsync(Guid id, Guid userId, CancellationToken ct = default) =>
            Task.FromResult(Finished);

        public SiteSearchStart Start(SiteSearchRequest request, Guid userId) => throw new NotSupportedException();

        public Task<SiteSearchStatusDto?> GetAsync(Guid id, Guid userId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    /// <summary>Годинник, що з кожним зверненням іде вперед на крок: так дедлайн настає без справжнього очікування.</summary>
    private sealed class StepClock(TimeSpan step) : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow()
        {
            DateTimeOffset current = _now;
            _now += step;
            return current;
        }
    }
}
