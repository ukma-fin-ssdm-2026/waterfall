// AI: тести пошуку на сайтах на запит (адреси з фільтрами, прогрес, збереження, кеш, ліміти) (issue #62); перевірено: запуск dotnet test, самоперевірка автора (§8)
// AI: тести збою читання сайту (не кешується як порожній результат) і 404 як кінця списку, вакансії вже завершених сайтів пакета (issue #62); перевірено: dotnet test, тести падають без виправлень, самоперевірка автора (§8)

using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Waterfall.Api.Workers;
using Waterfall.Repository.Data;
using Waterfall.Repository.Entities;
using Waterfall.Repository.Interfaces;
using Waterfall.Repository.Repositories;
using Waterfall.Services;
using Waterfall.Services.Interfaces;
using Waterfall.Services.Models.SiteSearch;
using Waterfall.Services.Models.Vacancies;

namespace Waterfall.Ingestion.Tests;

/// <summary>
/// Пошук на сайтах на запит: справжні нормалізація й SQLite у пам'яті, підроблені сайти.
/// Фікстура: нова база й новий сервіс на кожен тест.
/// </summary>
public sealed class SiteSearchServiceTests : IDisposable
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);
    private static readonly Guid User = Guid.NewGuid();

    private readonly string _connectionString = $"DataSource=site-search-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
    private readonly SqliteConnection _keepAliveConnection;
    private readonly SitesStub _sites = new();
    private readonly BrowserStub _browser = new();
    private readonly ServiceProvider _services;
    private readonly SiteSearchService _search;

    public SiteSearchServiceTests()
    {
        _keepAliveConnection = new SqliteConnection(_connectionString);
        _keepAliveConnection.Open();
        _services = new ServiceCollection()
            .AddLogging()
            .AddDbContext<WaterfallDbContext>(options => options.UseSqlite(_connectionString))
            .AddScoped<IVacancyRepository, EfVacancyRepository>()
            .AddScoped<ISavedVacancyRepository, EfSavedVacancyRepository>()
            .AddScoped<IVacancyViewRepository, EfVacancyViewRepository>()
            .AddScoped<IVacancyIngestionService, VacancyIngestionService>()
            .BuildServiceProvider();
        using (IServiceScope scope = _services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<WaterfallDbContext>().Database.EnsureCreated();
        }

        _search = new SiteSearchService(
            _services.GetRequiredService<IServiceScopeFactory>(),
            _sites,
            Options.Create(new IngestionOptions { RequestDelay = TimeSpan.Zero }),
            new Lifetime(),
            NullLogger<SiteSearchService>.Instance,
            _browser);
    }

    public void Dispose()
    {
        _services.Dispose();
        _keepAliveConnection.Dispose();
    }

    [Fact]
    public void DjinniUrl_CarriesAllFilters_AndPage()
    {
        SiteSearchRequest request = new()
        {
            Source = JobSource.Djinni,
            Categories = ["Python", ".NET"],
            Experience = "2y",
            City = "kyiv",
            Remote = true,
            SalaryFrom = 2000,
            Keywords = "Django REST",
            Pages = 3
        };

        Assert.Equal(
            "https://djinni.co/jobs/?primary_keyword=Python&primary_keyword=.NET&exp_level=2y&location=kyiv&employment=remote&salary=2000&all_keywords=Django%20REST",
            SiteSearchService.ListPageUrl(request, 1));
        Assert.EndsWith("&page=2", SiteSearchService.ListPageUrl(request, 2), StringComparison.Ordinal);
    }

    [Fact]
    public void DjinniUrl_CarriesExtraFiltersFromOptions()
    {
        SiteSearchRequest request = new()
        {
            Source = JobSource.Djinni,
            Options = new Dictionary<string, string> { ["region"] = "eu", ["english_level"] = "upper", ["company_type"] = "product" }
        };

        Assert.Equal("https://djinni.co/jobs/?company_type=product&english_level=upper&region=eu", SiteSearchService.ListPageUrl(request, 1));
    }

    [Fact]
    public void DouUrl_IsTheRssFeedWithFilters_AndHasNoSecondPage()
    {
        SiteSearchRequest request = new() { Source = JobSource.Dou, Categories = ["Python"], Experience = "1-3", City = "Київ", Remote = true, Keywords = "Django" };

        Assert.Equal(
            "https://jobs.dou.ua/vacancies/feeds/?category=Python&exp=1-3&city=%D0%9A%D0%B8%D1%97%D0%B2&remote=1&search=Django",
            SiteSearchService.ListPageUrl(request, 1));
        Assert.Null(SiteSearchService.ListPageUrl(request, 2));
    }

    [Fact]
    public void EmptyFilters_GiveThePlainList()
    {
        Assert.Equal("https://djinni.co/jobs/", SiteSearchService.ListPageUrl(new SiteSearchRequest { Source = JobSource.Djinni }, 1));
        Assert.Equal("https://jobs.dou.ua/vacancies/feeds/", SiteSearchService.ListPageUrl(new SiteSearchRequest { Source = JobSource.Dou }, 1));
    }

    [Fact]
    public void WorkUaUrl_PutsCityCategoryAndQueryInPath_AndOtherFiltersInQuery()
    {
        SiteSearchRequest request = new()
        {
            Source = JobSource.WorkUa,
            City = "kyiv",
            Categories = ["it"],
            Keywords = "Python  Developer",
            Options = new Dictionary<string, string> { ["student"] = "1", ["employment"] = "74" },
            Pages = 2
        };

        Assert.Equal("https://www.work.ua/jobs-kyiv-it-python+developer/?employment=74&student=1", SiteSearchService.ListPageUrl(request, 1));
        Assert.Equal("https://www.work.ua/jobs-kyiv-it-python+developer/?employment=74&student=1&page=2", SiteSearchService.ListPageUrl(request, 2));
    }

    [Fact]
    public void WorkUaUrl_RemoteIsACity_AndNoFiltersSearchesAllUkraine()
    {
        Assert.Equal("https://www.work.ua/jobs-remote-c%23/", SiteSearchService.ListPageUrl(new SiteSearchRequest { Source = JobSource.WorkUa, Remote = true, Keywords = "C#" }, 1));
        Assert.Equal("https://www.work.ua/jobs/?ss=1&page=3", SiteSearchService.ListPageUrl(new SiteSearchRequest { Source = JobSource.WorkUa }, 3));
    }

    [Fact]
    public void RobotaUaUrl_PutsQueryAndCityInPath_AndFiltersAfterParams()
    {
        SiteSearchRequest request = new()
        {
            Source = JobSource.RobotaUa,
            City = "kyiv",
            Keywords = "Python developer",
            Remote = true,
            Options = new Dictionary<string, string> { ["salary"] = "40000", ["experienceType"] = "true" }
        };

        Assert.Equal("https://robota.ua/zapros/python-developer/kyiv/params;experienceType=true;salary=40000;scheduleIds=3", SiteSearchService.ListPageUrl(request, 1));
        Assert.Equal("https://robota.ua/zapros/ukraine", SiteSearchService.ListPageUrl(new SiteSearchRequest { Source = JobSource.RobotaUa }, 1));
        Assert.Equal("https://robota.ua/zapros/ukraine/params;page=2", SiteSearchService.ListPageUrl(new SiteSearchRequest { Source = JobSource.RobotaUa }, 2));
    }

    [Fact]
    public async Task SiteThatDidNotOpen_IsAFailure_AndIsNotCachedAsEmptyResult()
    {
        // Живий прогін 08.12.2026: браузер не стартував, пошук «електрик у Житомирі» закешувався як 0 на 3 години
        SiteSearchRequest request = new() { Source = JobSource.WorkUa, City = "zhytomyr", Keywords = "електрик", ListOnly = true };
        string url = SiteSearchService.ListPageUrl(request, 1)!;
        _browser.Failing.Add(url);

        SiteSearchStatusDto failed = await WaitDoneAsync(_search.Start(request, User).Status!.Id);

        Assert.Equal(SiteSearchStates.Failed, failed.State);
        using (IServiceScope scope = _services.CreateScope())
        {
            Assert.Empty(scope.ServiceProvider.GetRequiredService<WaterfallDbContext>().SiteSearchCache);
        }

        // Сайт знову відкривається: той самий пошук іде на сайт, а не в кеш
        _browser.Failing.Clear();
        _browser.Pages[url] = WorkUaPageTests.ListPage(WorkUaPageTests.Card(111, "Електрик"));
        SiteSearchStart again = _search.Start(request, User);
        Assert.False(again.Status!.FromCache);
        SiteSearchStatusDto done = await WaitDoneAsync(again.Status.Id);

        Assert.Equal(SiteSearchStates.Completed, done.State);
        Assert.Equal(["Електрик"], done.Vacancies!.Select(v => v.Title));
        Assert.Equal(2, _browser.Urls.Count(u => u == url));
    }

    [Fact]
    public async Task MissingNextListPage_IsTheEndOfList_AndTheResultIsCached()
    {
        // 404 на другій сторінці — список просто скінчився, а не збій: результат повний і кешується
        SiteSearchRequest request = new() { Source = JobSource.Djinni, Pages = 2 };
        _sites.Pages[SiteSearchService.ListPageUrl(request, 1)!] = DjinniPageTests.Page(DjinniPageTests.Job(121));

        SiteSearchStatusDto done = await WaitDoneAsync(_search.Start(request, User).Status!.Id);

        Assert.Equal(SiteSearchStates.Completed, done.State);
        Assert.True(_search.Start(request, Guid.NewGuid()).Status!.FromCache);
    }

    [Fact]
    public async Task WorkUaSearch_ReadsEachJobPageInBrowser_WithoutRobotsTxt()
    {
        SiteSearchRequest request = new() { Source = JobSource.WorkUa, City = "kyiv", Keywords = "python" };
        _browser.Pages[SiteSearchService.ListPageUrl(request, 1)!] = WorkUaPageTests.ListPage(WorkUaPageTests.Card(101, "Python Developer"), WorkUaPageTests.Card(102, "Data Engineer"));
        _browser.Pages["https://www.work.ua/jobs/101/"] = WorkUaPageTests.JobPage(["Python", "Django"]);
        _browser.Pages["https://www.work.ua/jobs/102/"] = WorkUaPageTests.JobPage(["SQL"]);

        SiteSearchStatusDto done = await WaitDoneAsync(_search.Start(request, User).Status!.Id);

        Assert.Equal(["Python Developer", "Data Engineer"], done.Vacancies!.Select(v => v.Title));
        VacancyDto python = done.Vacancies!.Single(v => v.Title == "Python Developer");
        // Повний опис і навички зі сторінки вакансії, а не «Короткий опис» з картки списку
        Assert.Contains("Досвід ручного тестування", python.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("Короткий опис", python.Description, StringComparison.Ordinal);
        Assert.Contains("Django", python.Skills);
        Assert.Equal(
            [SiteSearchService.ListPageUrl(request, 1)!, "https://www.work.ua/jobs/101/", "https://www.work.ua/jobs/102/"],
            _browser.Urls); // robots.txt не читаємо
        Assert.Empty(_sites.Requested); // звичайним HTTP на Work.ua не ходимо
    }

    [Fact]
    public async Task WorkUaListOnly_ReadsOnlyListPages_AndIsCachedApartFromFullSearch()
    {
        SiteSearchRequest quick = new() { Source = JobSource.WorkUa, Keywords = "python", ListOnly = true };
        _browser.Pages[SiteSearchService.ListPageUrl(quick, 1)!] = WorkUaPageTests.ListPage(WorkUaPageTests.Card(101, "Python Developer"));
        _browser.Pages["https://www.work.ua/jobs/101/"] = WorkUaPageTests.JobPage(["Python"]);

        SiteSearchStatusDto done = await WaitDoneAsync(_search.Start(quick, User).Status!.Id);

        Assert.Contains("Короткий опис", Assert.Single(done.Vacancies!).Description, StringComparison.Ordinal);
        Assert.Equal([SiteSearchService.ListPageUrl(quick, 1)!], _browser.Urls); // сторінку вакансії не відкривали

        // Той самий пошук з повними даними не береться зі швидкого кешу
        SiteSearchStatusDto full = _search.Start(new SiteSearchRequest { Source = JobSource.WorkUa, Keywords = "python" }, User).Status!;
        Assert.False(full.FromCache);
        await WaitDoneAsync(full.Id);
        Assert.Contains("https://www.work.ua/jobs/101/", _browser.Urls);
    }

    [Fact]
    public async Task WorkUaListOnly_AfterFullSearch_DoesNotWipeStoredDetails()
    {
        SiteSearchRequest full = new() { Source = JobSource.WorkUa, Keywords = "python" };
        SiteSearchRequest quick = new() { Source = JobSource.WorkUa, Keywords = "python", ListOnly = true };
        _browser.Pages[SiteSearchService.ListPageUrl(full, 1)!] = WorkUaPageTests.ListPage(WorkUaPageTests.Card(101, "Python Developer"));
        _browser.Pages["https://www.work.ua/jobs/101/"] = WorkUaPageTests.JobPage(["Python", "Django"]);
        await WaitDoneAsync(_search.Start(full, User).Status!.Id);

        // Швидкий пошук бачить ту саму вакансію лише в картці списку
        _browser.Pages[SiteSearchService.ListPageUrl(quick, 1)!] = WorkUaPageTests.ListPage(WorkUaPageTests.Card(101, "Senior Python Developer"));
        SiteSearchStatusDto done = await WaitDoneAsync(_search.Start(quick, User).Status!.Id);

        VacancyDto vacancy = Assert.Single(done.Vacancies!);
        Assert.Equal("Senior Python Developer", vacancy.Title); // те, що список дає повністю, оновлюється
        Assert.Contains("Досвід ручного тестування", vacancy.Description, StringComparison.Ordinal);
        Assert.Contains("Django", vacancy.Skills);
        Assert.Contains("Повна зайнятість", vacancy.Schedule, StringComparison.Ordinal);
    }

    [Fact]
    public void WorkUaSeveralCodes_AreJoinedWithPlus_AndFromPageShiftsThePage()
    {
        SiteSearchRequest request = new()
        {
            Source = JobSource.WorkUa,
            City = "kyiv",
            Options = new Dictionary<string, string> { ["category"] = "1,9", ["language"] = "1,41", ["student"] = "1" }
        };

        Assert.Equal("https://www.work.ua/jobs-kyiv/?category=1+9&language=1+41&student=1", SiteSearchService.ListPageUrl(request, 1));
        Assert.Equal("https://www.work.ua/jobs-kyiv/?category=1+9&language=1+41&student=1&page=3", SiteSearchService.ListPageUrl(request, 3));
    }

    [Fact]
    public async Task FromPage_StartsTheCrawlFromThatPage()
    {
        SiteSearchRequest request = new() { Source = JobSource.WorkUa, Keywords = "python", FromPage = 3, Pages = 1, ListOnly = true };
        _browser.Pages[SiteSearchService.ListPageUrl(request, 3)!] = WorkUaPageTests.ListPage(WorkUaPageTests.Card(301, "Page three job"));

        SiteSearchStatusDto done = await WaitDoneAsync(_search.Start(request, User).Status!.Id);

        Assert.Equal(["Page three job"], done.Vacancies!.Select(v => v.Title));
        Assert.Equal([SiteSearchService.ListPageUrl(request, 3)!], _browser.Urls); // першу сторінку не читали
    }

    [Fact]
    public void FromPage_IsRejectedForDou()
    {
        SiteSearchRequest request = new() { Source = JobSource.Dou, FromPage = 2 };

        List<ValidationResult> results = [];
        Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true);

        Assert.Contains(results, r => r.ErrorMessage!.Contains("fromPage", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FoundVacancies_AreMarkedViewed_WhenTheUserViewedThem()
    {
        SiteSearchRequest request = new() { Source = JobSource.WorkUa, Keywords = "qa", ListOnly = true };
        _browser.Pages[SiteSearchService.ListPageUrl(request, 1)!] = WorkUaPageTests.ListPage(WorkUaPageTests.Card(401, "Seen"), WorkUaPageTests.Card(402, "Unseen"));
        List<VacancyDto> first = (await WaitDoneAsync(_search.Start(request, User).Status!.Id)).Vacancies!.ToList();
        Assert.DoesNotContain(first, v => v.IsViewed);

        using (IServiceScope scope = _services.CreateScope())
        {
            WaterfallDbContext db = scope.ServiceProvider.GetRequiredService<WaterfallDbContext>();
            db.Users.Add(new UserDB { Id = User, Email = "viewer@example.com", PasswordHash = "hash" });
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<IVacancyViewRepository>()
                .AddAsync(new VacancyViewDB { UserId = User, VacancyId = first.Single(v => v.Title == "Seen").Id, ViewedAt = DateTimeOffset.UtcNow });
        }

        // Повторний пошук береться з кешу, але позначки читаються з бази заново
        SiteSearchStatusDto again = (await _search.GetAsync(_search.Start(request, User).Status!.Id, User))!;
        Assert.Equal([("Seen", true), ("Unseen", false)], again.Vacancies!.Select(v => (v.Title, v.IsViewed)));
    }

    [Fact]
    public void ListOnly_IsRejectedForRobotaUa()
    {
        SiteSearchRequest request = new() { Source = JobSource.RobotaUa, ListOnly = true };

        List<ValidationResult> results = [];
        Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true);

        Assert.Contains(results, r => r.ErrorMessage!.Contains("listOnly", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RobotaUaSearch_ReadsEachJobPageInBrowser_BecauseTheListHasNoDescription()
    {
        SiteSearchRequest request = new() { Source = JobSource.RobotaUa, Keywords = "qa" };
        _browser.Pages[SiteSearchService.ListPageUrl(request, 1)!] = """<main><a href="/company1/vacancy42"><h2>QA Engineer</h2></a></main>""";
        _browser.Pages["https://robota.ua/company1/vacancy42"] = """<main><h1>QA Engineer</h1><div itemprop="description">Тестування продукту</div></main>""";

        SiteSearchStatusDto done = await WaitDoneAsync(_search.Start(request, User).Status!.Id);

        VacancyDto vacancy = Assert.Single(done.Vacancies!);
        Assert.Equal(("QA Engineer", JobSource.RobotaUa), (vacancy.Title, vacancy.Source));
        Assert.Contains("Тестування продукту", vacancy.Description, StringComparison.Ordinal);
        Assert.DoesNotContain(_browser.Urls, url => url.EndsWith("/robots.txt", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(JobSource.WorkUa, "Київ", null, "коди з адреси")]
    [InlineData(JobSource.RobotaUa, null, "a&b", "options")]
    public void WorkUaAndRobotaUa_AcceptOnlySiteCodes(JobSource source, string? city, string? optionValue, string error)
    {
        SiteSearchRequest request = new()
        {
            Source = source,
            City = city,
            Options = optionValue is null ? null : new Dictionary<string, string> { ["salary"] = optionValue }
        };

        List<ValidationResult> results = [];
        Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true);

        Assert.Contains(results, r => r.ErrorMessage!.Contains(error, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(JobSource.Unknown, null, "Djinni, Dou, WorkUa і RobotaUa")]
    [InlineData(JobSource.Djinni, "2 роки", "experience")]
    [InlineData(JobSource.Djinni, "2y&salary=9", "experience")]
    public void Request_RejectsUnsupportedSiteAndForeignExperienceCodes(JobSource source, string? experience, string error)
    {
        SiteSearchRequest request = new() { Source = source, Experience = experience };

        List<ValidationResult> results = [];
        Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true);

        Assert.Contains(results, r => r.ErrorMessage!.Contains(error, StringComparison.Ordinal));
    }

    [Fact]
    public async Task DjinniSearch_ReadsOnlyListPages_SavesVacancies_AndReturnsThemNewestFirst()
    {
        SiteSearchRequest request = new() { Source = JobSource.Djinni, Categories = ["Python"], Pages = 3 };
        _sites.Pages[SiteSearchService.ListPageUrl(request, 1)!] = DjinniPageTests.Page(DjinniPageTests.Job(2), DjinniPageTests.Job(1));
        _sites.Pages[SiteSearchService.ListPageUrl(request, 2)!] = DjinniPageTests.Page(DjinniPageTests.Job(3));
        // За межами списку Djinni знову показує першу сторінку — обхід на цьому зупиняється
        _sites.Pages[SiteSearchService.ListPageUrl(request, 3)!] = DjinniPageTests.Page(DjinniPageTests.Job(2), DjinniPageTests.Job(1));

        SiteSearchStart start = _search.Start(request, User);
        SiteSearchStatusDto done = await WaitDoneAsync(start.Status!.Id);

        Assert.Equal(SiteSearchStates.Completed, done.State);
        Assert.False(done.FromCache);
        Assert.Equal(3, done.Found);
        Assert.Equal(["Вакансія 2", "Вакансія 1", "Вакансія 3"], done.Vacancies!.Select(v => v.Title));
        Assert.All(done.Vacancies!, v => Assert.Equal(JobSource.Djinni, v.Source));
        Assert.DoesNotContain(_sites.Requested, url => url.Contains("-job/", StringComparison.Ordinal)); // сторінки окремих вакансій не читаємо
    }

    [Fact]
    public async Task SameSearchWithinThreeHours_ComesFromCache_WithoutRequests()
    {
        SiteSearchRequest request = new() { Source = JobSource.Dou, Categories = ["QA"] };
        _sites.Pages[SiteSearchService.ListPageUrl(request, 1)!] = DouPageTests.Feed(DouPageTests.Item(10), DouPageTests.Item(11));
        await WaitDoneAsync(_search.Start(request, User).Status!.Id);
        int requests = _sites.Requested.Count;

        SiteSearchStart again = _search.Start(new SiteSearchRequest { Source = JobSource.Dou, Categories = [" QA "] }, Guid.NewGuid());

        Assert.True(again.Status!.FromCache);
        Assert.Equal(SiteSearchStates.Completed, again.Status.State);
        Assert.Equal(requests, _sites.Requested.Count);
    }

    [Fact]
    public async Task DouSearchByCategory_SavesThatCategory_BecauseTheFeedHasNone()
    {
        // RSS DOU не містить категорії, а стрічка з category=C++ — це лише вакансії розділу C++
        SiteSearchRequest request = new() { Source = JobSource.Dou, Categories = ["C++"] };
        _sites.Pages[SiteSearchService.ListPageUrl(request, 1)!] = DouPageTests.Feed(DouPageTests.Item(20), DouPageTests.Item(21));

        SiteSearchStatusDto done = await WaitDoneAsync(_search.Start(request, User).Status!.Id);

        Assert.Equal(2, done.Vacancies!.Count);
        Assert.All(done.Vacancies!, v => Assert.Equal(("C++", "Software Development"), (v.Category, v.CategoryGroup)));
    }

    [Fact]
    public void RequestedCategory_DoesNotReplaceTheSitesOwn()
    {
        SiteSearchRequest request = new() { Source = JobSource.Djinni, Categories = ["C++"] };
        List<RawVacancy> raw = [new() { Id = "1", Category = "Embedded" }, new() { Id = "2" }];

        Assert.Equal(["Embedded", "C++"], SiteSearchService.WithRequestedCategory(raw, request).Select(v => v.Category));
    }

    [Fact]
    public void SeveralRequestedCategories_AreNotGuessed()
    {
        SiteSearchRequest request = new() { Source = JobSource.Djinni, Categories = ["MAUI", "Xamarin"] };
        List<RawVacancy> raw = [new() { Id = "1" }];

        Assert.Null(SiteSearchService.WithRequestedCategory(raw, request).Single().Category);
    }

    [Fact]
    public async Task WhileSearchRuns_ProgressIsVisible_AndUserCannotStartAnother()
    {
        SiteSearchRequest request = new() { Source = JobSource.Djinni, Pages = 2 };
        string first = SiteSearchService.ListPageUrl(request, 1)!;
        string second = SiteSearchService.ListPageUrl(request, 2)!;
        _sites.Pages[first] = DjinniPageTests.Page(DjinniPageTests.Job(1));
        _sites.Pages[second] = DjinniPageTests.Page(DjinniPageTests.Job(2));
        _sites.Hold(second);

        Guid id = _search.Start(request, User).Status!.Id;
        SiteSearchStatusDto running = await WaitAsync(id, status => status.PagesDone == 1);
        SiteSearchStart another = _search.Start(new SiteSearchRequest { Source = JobSource.Dou }, User);
        _sites.Release(second);
        SiteSearchStatusDto done = await WaitDoneAsync(id);

        Assert.Equal((SiteSearchStates.Running, 1, 2, 1), (running.State, running.PagesDone, running.PagesTotal, running.Found));
        Assert.Null(another.Status);
        Assert.Contains("ще триває", another.Rejection, StringComparison.Ordinal);
        Assert.Equal(2, done.Found);
    }

    [Fact]
    public async Task SiteThatAnswersNothing_CompletesWithExplanation()
    {
        SiteSearchRequest request = new() { Source = JobSource.Djinni, Categories = ["Rust"] };
        _sites.Pages[SiteSearchService.ListPageUrl(request, 1)!] = DjinniPageTests.Page();

        SiteSearchStatusDto done = await WaitDoneAsync(_search.Start(request, User).Status!.Id);

        Assert.Equal(SiteSearchStates.Completed, done.State);
        Assert.Empty(done.Vacancies!);
        Assert.Contains("нічого не знайдено", done.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherUser_CannotReadSomeoneElsesSearch()
    {
        SiteSearchRequest request = new() { Source = JobSource.Dou };
        _sites.Pages[SiteSearchService.ListPageUrl(request, 1)!] = DouPageTests.Feed(DouPageTests.Item(5));
        Guid id = _search.Start(request, User).Status!.Id;
        await WaitDoneAsync(id);

        Assert.Null(await _search.GetAsync(id, Guid.NewGuid()));
    }

    private Task<SiteSearchStatusDto> WaitDoneAsync(Guid id) =>
        WaitAsync(id, status => status.State is SiteSearchStates.Completed or SiteSearchStates.Failed);

    private async Task<SiteSearchStatusDto> WaitAsync(Guid id, Func<SiteSearchStatusDto, bool> condition)
    {
        using CancellationTokenSource limit = new(WaitLimit);
        while (true)
        {
            SiteSearchStatusDto status = (await _search.GetAsync(id, User, limit.Token))!;
            if (condition(status))
            {
                return status;
            }

            await Task.Delay(10, limit.Token);
        }
    }

    /// <summary>Підробка сайтів: віддає підготовлені сторінки, robots.txt дозволяє все, решта — 404; може притримати відповідь.</summary>
    private sealed class SitesStub : HttpMessageHandler, IHttpClientFactory
    {
        private readonly Dictionary<string, TaskCompletionSource> _held = [];
        private readonly List<string> _requested = [];

        public Dictionary<string, string> Pages { get; } = [];

        public List<string> Requested
        {
            get
            {
                lock (_requested)
                {
                    return _requested.ToList();
                }
            }
        }

        public void Hold(string url) => _held[url] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release(string url) => _held[url].SetResult();

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.AbsoluteUri;
            lock (_requested)
            {
                _requested.Add(url);
            }

            if (_held.TryGetValue(url, out TaskCompletionSource? gate))
            {
                await gate.Task.WaitAsync(cancellationToken);
            }

            if (url.EndsWith("/robots.txt", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(string.Empty) };
            }

            return Pages.TryGetValue(url, out string? body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    /// <summary>Підробка браузера автора: віддає підготовлену розмітку й запам'ятовує відкриті адреси.</summary>
    private sealed class BrowserStub : IBrowserFetcher
    {
        private readonly List<string> _urls = [];

        public Dictionary<string, string> Pages { get; } = [];

        // Адреси, які браузер не відкриває (як BrowserFetcher, коли Cloudflare не пропустив або браузер не стартував)
        public HashSet<string> Failing { get; } = [];

        public IReadOnlyList<string> Urls
        {
            get
            {
                lock (_urls)
                {
                    return _urls.ToList();
                }
            }
        }

        public Task<string> GetPageAsync(string url, CancellationToken ct = default)
        {
            lock (_urls)
            {
                _urls.Add(url);
            }

            return Failing.Contains(url)
                ? Task.FromException<string>(new TimeoutException($"Cloudflare не пропустив {url} за 20 секунд."))
                : Task.FromResult(Pages.TryGetValue(url, out string? html) ? html : string.Empty);
        }
    }

    private sealed class Lifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }

    [Fact]
    public async Task Search_PersistedDbCache_SurvivesRestartWithinThreeHours_AndExpiresAfter()
    {
        MutableTimeProvider clock = new(new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.Zero));
        SiteSearchRequest request = new() { Source = JobSource.Djinni, Categories = ["Python"] };
        _sites.Pages[SiteSearchService.ListPageUrl(request, 1)!] = DjinniPageTests.Page(DjinniPageTests.Job(101));

        SiteSearchService firstInstance = new(
            _services.GetRequiredService<IServiceScopeFactory>(),
            _sites,
            Options.Create(new IngestionOptions { RequestDelay = TimeSpan.Zero }),
            new Lifetime(),
            NullLogger<SiteSearchService>.Instance,
            _browser,
            clock);

        SiteSearchStatusDto firstDone = await WaitDoneForAsync(firstInstance, firstInstance.Start(request, User).Status!.Id, User);
        Assert.False(firstDone.FromCache);
        int requestsAfterFirst = _sites.Requested.Count;

        // Через 2 години після «перезапуску» (новий екземпляр з порожнім in-memory кешем) -> віддає з БД-кешу без парсингу
        clock.Advance(TimeSpan.FromHours(2));
        SiteSearchService restartedWithinTtl = new(
            _services.GetRequiredService<IServiceScopeFactory>(),
            _sites,
            Options.Create(new IngestionOptions { RequestDelay = TimeSpan.Zero }),
            new Lifetime(),
            NullLogger<SiteSearchService>.Instance,
            _browser,
            clock);

        SiteSearchStart cachedStart = restartedWithinTtl.Start(request, User);
        Assert.NotNull(cachedStart.Status);
        Assert.True(cachedStart.Status.FromCache);
        Assert.Equal(requestsAfterFirst, _sites.Requested.Count);

        SiteSearchStatusDto cachedDone = (await restartedWithinTtl.GetAsync(cachedStart.Status.Id, User))!;
        Assert.Single(cachedDone.Vacancies!);

        // Через 5 годин від першого пошуку (> 3 год) -> кеш протух, парсить сайт заново
        clock.Advance(TimeSpan.FromHours(3));
        SiteSearchService restartedAfterExpiry = new(
            _services.GetRequiredService<IServiceScopeFactory>(),
            _sites,
            Options.Create(new IngestionOptions { RequestDelay = TimeSpan.Zero }),
            new Lifetime(),
            NullLogger<SiteSearchService>.Instance,
            _browser,
            clock);

        SiteSearchStart freshStart = restartedAfterExpiry.Start(request, User);
        Assert.NotNull(freshStart.Status);
        Assert.False(freshStart.Status.FromCache);
        await WaitDoneForAsync(restartedAfterExpiry, freshStart.Status.Id, User);
        Assert.True(_sites.Requested.Count > requestsAfterFirst);
    }

    private static async Task<SiteSearchStatusDto> WaitDoneForAsync(SiteSearchService service, Guid id, Guid userId)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + WaitLimit;
        while (DateTimeOffset.UtcNow < deadline)
        {
            SiteSearchStatusDto status = (await service.GetAsync(id, userId))!;
            if (status.State is SiteSearchStates.Completed or SiteSearchStates.Failed)
            {
                return status;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException("SiteSearchService did not finish in time.");
    }

    private sealed class MutableTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;

        public void Advance(TimeSpan delta) => _now += delta;

        public override DateTimeOffset GetUtcNow() => _now;
    }

    [Fact]
    public async Task BatchSearch_CrawlsMultipleSitesWithOwnSettings_AndMergesAllResults()
    {
        SiteSearchRequest douReq = new() { Source = JobSource.Dou, Categories = ["Python"] };
        SiteSearchRequest djinniReq = new() { Source = JobSource.Djinni, Categories = [".NET"], Pages = 1 };
        SiteSearchRequest workReq = new() { Source = JobSource.WorkUa, Keywords = "qa", ListOnly = true, Pages = 1 };
        SiteSearchRequest robotaReq = new() { Source = JobSource.RobotaUa, Keywords = "java", Pages = 1 };

        _sites.Pages[SiteSearchService.ListPageUrl(douReq, 1)!] = DouPageTests.Feed(DouPageTests.Item(701));
        _sites.Pages[SiteSearchService.ListPageUrl(djinniReq, 1)!] = DjinniPageTests.Page(DjinniPageTests.Job(702));
        _browser.Pages[SiteSearchService.ListPageUrl(workReq, 1)!] = WorkUaPageTests.ListPage(WorkUaPageTests.Card(703, "Work QA"));
        _browser.Pages[SiteSearchService.ListPageUrl(robotaReq, 1)!] = """<main><a href="/company7/vacancy704"><h2>Robota Java</h2></a></main>""";
        _browser.Pages["https://robota.ua/company7/vacancy704"] = """<main><h1>Robota Java</h1><div itemprop="description">Java Spring Boot</div></main>""";

        MultiSiteSearchStart start = _search.StartBatch(
            new MultiSiteSearchRequest { Requests = [douReq, djinniReq, workReq, robotaReq] },
            User);
        Assert.NotNull(start.Status);
        Assert.Equal(4, start.Status.Sites.Count);

        MultiSiteSearchStatusDto done = await WaitBatchDoneAsync(start.Status.Id);

        Assert.Equal(SiteSearchStates.Completed, done.State);
        Assert.False(done.AllFromCache);
        Assert.Equal(4, done.Vacancies!.Count);
        Assert.Equal(
            new HashSet<JobSource> { JobSource.Dou, JobSource.Djinni, JobSource.WorkUa, JobSource.RobotaUa },
            done.Vacancies.Select(v => v.Source).ToHashSet());
        Assert.All(done.Sites, site => Assert.Equal(SiteSearchStates.Completed, site.State));

        // Повторний пакетний запит протягом 3 годин бере всі 4 сайти з кешу без мережевих запитів
        int httpBefore = _sites.Requested.Count;
        int browserBefore = _browser.Urls.Count;
        MultiSiteSearchStart cached = _search.StartBatch(
            new MultiSiteSearchRequest { Requests = [douReq, djinniReq, workReq, robotaReq] },
            Guid.NewGuid());
        Assert.True(cached.Status!.AllFromCache);
        Assert.Equal(SiteSearchStates.Completed, cached.Status.State);
        Assert.Equal((httpBefore, browserBefore), (_sites.Requested.Count, _browser.Urls.Count));
    }

    [Fact]
    public async Task BatchSearch_RejectsWhenAnotherJobIsActive_AndReturnsNullForOtherUser()
    {
        SiteSearchRequest heldReq = new() { Source = JobSource.Djinni, Pages = 2 };
        string page1 = SiteSearchService.ListPageUrl(heldReq, 1)!;
        string page2 = SiteSearchService.ListPageUrl(heldReq, 2)!;
        _sites.Pages[page1] = DjinniPageTests.Page(DjinniPageTests.Job(801));
        _sites.Pages[page2] = DjinniPageTests.Page(DjinniPageTests.Job(802));
        _sites.Hold(page2);

        MultiSiteSearchStart first = _search.StartBatch(new MultiSiteSearchRequest { Requests = [heldReq] }, User);
        Assert.NotNull(first.Status);

        MultiSiteSearchStart second = _search.StartBatch(new MultiSiteSearchRequest { Requests = [new SiteSearchRequest { Source = JobSource.Dou }] }, User);
        Assert.Null(second.Status);
        Assert.Contains("ще триває", second.Rejection, StringComparison.Ordinal);

        _sites.Release(page2);
        await WaitBatchDoneAsync(first.Status.Id);

        Assert.Null(await _search.GetBatchAsync(first.Status.Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task RobotaUaSearch_ReadsOnlyMaxJobPages_AndDropsTheRestWithoutDescription()
    {
        // Живий прогін 08.12.2026: Robota.ua відкривав сторінку кожної вакансії (1–2 с кожна), пошук консультанта
        // тягнувся хвилинами у фоні й блокував наступний
        SiteSearchRequest request = new() { Source = JobSource.RobotaUa, Keywords = "кухар", City = "zhitomir", MaxJobPages = 1 };
        _browser.Pages[SiteSearchService.ListPageUrl(request, 1)!] = """
            <main><a href="/company7/vacancy931"><h2>Кухар</h2></a><a href="/company8/vacancy932"><h2>Кухар-універсал</h2></a></main>
            """;
        _browser.Pages["https://robota.ua/company7/vacancy931"] = """<main><h1>Кухар</h1><div itemprop="description">Гарячий цех</div></main>""";
        _browser.Pages["https://robota.ua/company8/vacancy932"] = """<main><h1>Кухар-універсал</h1><div itemprop="description">Холодний цех</div></main>""";

        SiteSearchStatusDto done = await WaitDoneAsync(_search.Start(request, User).Status!.Id);

        Assert.Equal(["Кухар"], done.Vacancies!.Select(v => v.Title));
        Assert.Contains("https://robota.ua/company7/vacancy931", _browser.Urls);
        Assert.DoesNotContain("https://robota.ua/company8/vacancy932", _browser.Urls);
        // Повний пошук тієї самої адреси не бере неповний результат з кешу
        Assert.False(_search.Start(new SiteSearchRequest { Source = JobSource.RobotaUa, Keywords = "кухар", City = "zhitomir" }, User).Status!.FromCache);
    }

    [Fact]
    public async Task BatchSearch_QueueBehindActive_StartsInsteadOfRejecting()
    {
        // Консультант не має отримувати «Попередній пошук ще триває», поки його ж попередній пошук дочитує сайт
        SiteSearchRequest heldReq = new() { Source = JobSource.Djinni, Pages = 1 };
        string heldPage = SiteSearchService.ListPageUrl(heldReq, 1)!;
        _sites.Pages[heldPage] = DjinniPageTests.Page(DjinniPageTests.Job(941));
        _sites.Hold(heldPage);
        MultiSiteSearchStart first = _search.StartBatch(new MultiSiteSearchRequest { Requests = [heldReq] }, User);

        SiteSearchRequest douReq = new() { Source = JobSource.Dou, Categories = ["QA"] };
        _sites.Pages[SiteSearchService.ListPageUrl(douReq, 1)!] = DouPageTests.Feed(DouPageTests.Item(942));
        MultiSiteSearchRequest next = new() { Requests = [douReq] };

        Assert.Null(_search.StartBatch(next, User).Status);
        MultiSiteSearchStart queued = _search.StartBatch(next, User, queueBehindActive: true);
        Assert.NotNull(queued.Status);

        MultiSiteSearchStatusDto queuedDone = await WaitBatchDoneAsync(queued.Status.Id);
        Assert.Equal([JobSource.Dou], queuedDone.Vacancies!.Select(v => v.Source));

        _sites.Release(heldPage);
        await WaitBatchDoneAsync(first.Status!.Id);
    }

    [Fact]
    public async Task BatchSearch_FinishedSitesVacancies_AreAvailableWhileOtherSitesStillRun()
    {
        // ШІ-консультант не чекає найповільнішого сайту: при тайм-ауті бере те, що вже знайшли інші
        SiteSearchRequest djinniReq = new() { Source = JobSource.Djinni, Pages = 1 };
        SiteSearchRequest douReq = new() { Source = JobSource.Dou, Categories = ["QA"] };
        _sites.Pages[SiteSearchService.ListPageUrl(djinniReq, 1)!] = DjinniPageTests.Page(DjinniPageTests.Job(901));
        string douPage = SiteSearchService.ListPageUrl(douReq, 1)!;
        _sites.Pages[douPage] = DouPageTests.Feed(DouPageTests.Item(902));
        _sites.Hold(douPage);

        MultiSiteSearchStart start = _search.StartBatch(new MultiSiteSearchRequest { Requests = [djinniReq, douReq] }, User);
        Guid id = start.Status!.Id;

        using (CancellationTokenSource limit = new(WaitLimit))
        {
            while ((await _search.GetBatchAsync(id, User, limit.Token))!.Sites.Single(s => s.Source == JobSource.Djinni).State != SiteSearchStates.Completed)
            {
                await Task.Delay(10, limit.Token);
            }
        }

        IReadOnlyList<VacancyDto> finished = await _search.GetFinishedBatchVacanciesAsync(id, User);
        Assert.Equal(SiteSearchStates.Running, (await _search.GetBatchAsync(id, User))!.State);
        Assert.Equal([JobSource.Djinni], finished.Select(v => v.Source));
        Assert.Empty(await _search.GetFinishedBatchVacanciesAsync(id, Guid.NewGuid()));
        Assert.Empty(await _search.GetFinishedBatchVacanciesAsync(Guid.NewGuid(), User));

        _sites.Release(douPage);
        MultiSiteSearchStatusDto done = await WaitBatchDoneAsync(id);
        Assert.Equal(2, done.Vacancies!.Count);
    }

    [Fact]
    public void MultiSiteSearchRequest_ValidatesEmptyDuplicatesAndMaxSites()
    {
        MultiSiteSearchRequest empty = new() { Requests = [] };
        List<ValidationResult> emptyErrors = [];
        Validator.TryValidateObject(empty, new ValidationContext(empty), emptyErrors, true);
        Assert.NotEmpty(emptyErrors);

        MultiSiteSearchRequest tooMany = new()
        {
            Requests =
            [
                new SiteSearchRequest { Source = JobSource.Dou },
                new SiteSearchRequest { Source = JobSource.Djinni },
                new SiteSearchRequest { Source = JobSource.WorkUa },
                new SiteSearchRequest { Source = JobSource.RobotaUa },
                new SiteSearchRequest { Source = JobSource.Dou }
            ]
        };
        List<ValidationResult> tooManyErrors = [];
        Validator.TryValidateObject(tooMany, new ValidationContext(tooMany), tooManyErrors, true);
        Assert.Contains(tooManyErrors, e => e.ErrorMessage!.Contains("4 сайтів", StringComparison.Ordinal));

        MultiSiteSearchRequest dup = new()
        {
            Requests = [new SiteSearchRequest { Source = JobSource.Dou }, new SiteSearchRequest { Source = JobSource.Dou }]
        };
        List<ValidationResult> dupErrors = [];
        Validator.TryValidateObject(dup, new ValidationContext(dup), dupErrors, true);
        Assert.Contains(dupErrors, e => e.ErrorMessage!.Contains("більше одного разу", StringComparison.Ordinal));

        MultiSiteSearchRequest invalidChild = new()
        {
            Requests = [new SiteSearchRequest { Source = JobSource.Dou, FromPage = 3 }]
        };
        List<ValidationResult> childErrors = [];
        Validator.TryValidateObject(invalidChild, new ValidationContext(invalidChild), childErrors, true);
        Assert.Contains(childErrors, e => e.ErrorMessage!.Contains("fromPage", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BatchSearch_CachesEachSiteIndependently_InMemoryAndDatabase_ForSingleAndPartialBatchReuse()
    {
        MutableTimeProvider clock = new(new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero));
        SiteSearchRequest douQa = new() { Source = JobSource.Dou, Categories = ["QA"] };
        SiteSearchRequest djinniNet = new() { Source = JobSource.Djinni, Categories = [".NET"], Pages = 1 };
        SiteSearchRequest douDevOps = new() { Source = JobSource.Dou, Categories = ["DevOps"] };

        _sites.Pages[SiteSearchService.ListPageUrl(douQa, 1)!] = DouPageTests.Feed(DouPageTests.Item(901));
        _sites.Pages[SiteSearchService.ListPageUrl(djinniNet, 1)!] = DjinniPageTests.Page(DjinniPageTests.Job(902));
        _sites.Pages[SiteSearchService.ListPageUrl(douDevOps, 1)!] = DouPageTests.Feed(DouPageTests.Item(903));

        SiteSearchService service = new(
            _services.GetRequiredService<IServiceScopeFactory>(),
            _sites,
            Options.Create(new IngestionOptions { RequestDelay = TimeSpan.Zero }),
            new Lifetime(),
            NullLogger<SiteSearchService>.Instance,
            _browser,
            clock);

        // 1. Перший батч (DOU QA + Djinni .NET) -> обидва сайти парсяться і кешуються окремо під свої ключі
        MultiSiteSearchStart batch1 = service.StartBatch(new MultiSiteSearchRequest { Requests = [douQa, djinniNet] }, User);
        Assert.NotNull(batch1.Status);
        MultiSiteSearchStatusDto done1 = await WaitBatchDoneForAsync(service, batch1.Status.Id, User);
        Assert.Equal(SiteSearchStates.Completed, done1.State);
        Assert.False(done1.AllFromCache);
        Assert.Equal(2, done1.Vacancies!.Count);

        using (IServiceScope scope = _services.CreateScope())
        {
            WaterfallDbContext db = scope.ServiceProvider.GetRequiredService<WaterfallDbContext>();
            List<string> keys = db.SiteSearchCache.Select(c => c.CacheKey).ToList();
            Assert.Equal(2, keys.Count);
            Assert.Contains(keys, k => k.StartsWith("Dou|", StringComparison.Ordinal));
            Assert.Contains(keys, k => k.StartsWith("Djinni|", StringComparison.Ordinal));
        }

        // 2. Одиночний пошук Djinni .NET миттєво бере кеш, створений батчем, без жодного мережевого запиту
        int reqsAfterBatch1 = _sites.Requested.Count;
        SiteSearchStart singleCached = service.Start(djinniNet, User);
        Assert.NotNull(singleCached.Status);
        Assert.True(singleCached.Status.FromCache);
        Assert.Equal(reqsAfterBatch1, _sites.Requested.Count);

        // 3. Частково кешований батч (Djinni .NET із кешу + новий DOU DevOps із мережі)
        MultiSiteSearchStart batch2 = service.StartBatch(new MultiSiteSearchRequest { Requests = [djinniNet, douDevOps] }, User);
        Assert.NotNull(batch2.Status);
        Assert.False(batch2.Status.AllFromCache);
        MultiSiteSearchStatusDto done2 = await WaitBatchDoneForAsync(service, batch2.Status.Id, User);
        Assert.Equal(SiteSearchStates.Completed, done2.State);
        Assert.True(done2.Sites.Single(s => s.Source == JobSource.Djinni).FromCache);
        Assert.False(done2.Sites.Single(s => s.Source == JobSource.Dou).FromCache);
        Assert.Equal(2, done2.Vacancies!.Count);
        Assert.DoesNotContain(_sites.Requested.Skip(reqsAfterBatch1), u => u.Contains("djinni.co", StringComparison.OrdinalIgnoreCase));

        // 4. Після «перезапуску» (новий екземпляр з порожнім in-memory кешем) повтор батчу бере обидва сайти з БД-кешу
        int reqsAfterBatch2 = _sites.Requested.Count;
        clock.Advance(TimeSpan.FromHours(1));
        SiteSearchService restarted = new(
            _services.GetRequiredService<IServiceScopeFactory>(),
            _sites,
            Options.Create(new IngestionOptions { RequestDelay = TimeSpan.Zero }),
            new Lifetime(),
            NullLogger<SiteSearchService>.Instance,
            _browser,
            clock);

        MultiSiteSearchStart fromDbCache = restarted.StartBatch(new MultiSiteSearchRequest { Requests = [douQa, djinniNet] }, User);
        Assert.NotNull(fromDbCache.Status);
        Assert.True(fromDbCache.Status.AllFromCache);
        Assert.All(fromDbCache.Status.Sites, s => Assert.True(s.FromCache));
        Assert.Equal(reqsAfterBatch2, _sites.Requested.Count);
    }

    [Fact]
    public async Task Search_HasNoHourlyQuotaLimit_AllowsMoreThanTwentySequentialSearches()
    {
        for (int i = 1; i <= 25; i++)
        {
            SiteSearchRequest req = new() { Source = JobSource.Dou, Keywords = $"q{i}" };
            _sites.Pages[SiteSearchService.ListPageUrl(req, 1)!] = DouPageTests.Feed(DouPageTests.Item(1000 + i));

            SiteSearchStart started = _search.Start(req, User);
            Assert.NotNull(started.Status);
            SiteSearchStatusDto done = await WaitDoneAsync(started.Status.Id);
            Assert.Equal(SiteSearchStates.Completed, done.State);
        }
    }

    private static async Task<MultiSiteSearchStatusDto> WaitBatchDoneForAsync(SiteSearchService service, Guid id, Guid userId)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + WaitLimit;
        while (DateTimeOffset.UtcNow < deadline)
        {
            MultiSiteSearchStatusDto status = (await service.GetBatchAsync(id, userId))!;
            if (status.State is SiteSearchStates.Completed or SiteSearchStates.Failed)
            {
                return status;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException("Пакетний пошук не завершився вчасно.");
    }

    private async Task<MultiSiteSearchStatusDto> WaitBatchDoneAsync(Guid id)
    {
        using CancellationTokenSource limit = new(WaitLimit);
        while (true)
        {
            MultiSiteSearchStatusDto status = (await _search.GetBatchAsync(id, User, limit.Token))!;
            if (status.State is SiteSearchStates.Completed or SiteSearchStates.Failed)
            {
                return status;
            }

            await Task.Delay(10, limit.Token);
        }
    }
}
