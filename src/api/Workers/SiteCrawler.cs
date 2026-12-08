// AI: ввічливий обхід сайтів-джерел вакансій; перевірено: юніт-тести JobParserServiceTests з підробленими сайтами, ручний запуск API проти djinni.co і work.ua, самоперевірка автора (§8)
// AI: читання фасетних стрічок досвіду тим самим ввічливим механізмом; перевірено: тести JobParserServiceTests
// AI: вакансія без прочитаної сторінки позначається ListOnly (issue #62); перевірено: тести SiteSearchServiceTests, самоперевірка автора (§8)
// AI: ліміт сторінок вакансій за обхід (maxJobPages) для швидкого пошуку ШІ-консультанта (issue #62); перевірено: тести SiteSearchServiceTests, живий прогін 08.12.2026, самоперевірка автора (§8)
// AI: ознака неповного обходу LastCrawlIncomplete, щоб пошук на запит не кешував збій як порожній результат (issue #62); перевірено: тести SiteSearchServiceTests, живий прогін 08.12.2026, самоперевірка автора (§8)

using System.Net;
using System.Net.Http.Headers;
using Waterfall.Services.Interfaces;

namespace Waterfall.Api.Workers;

/// <summary>
/// Те, чим сайти відрізняються: адреси сторінок і розбір їхньої розмітки.
/// Обхід, паузи між запитами й robots.txt бере на себе <see cref="SiteCrawler"/>.
/// </summary>
public interface IJobSiteParser
{
    /// <summary>Назва для журналу, наприклад «djinni.co».</summary>
    string Name { get; }

    /// <summary>Головна сторінка: звідси береться robots.txt, і лише на цей хост сервіс ходить по сторінки вакансій.</summary>
    Uri Home { get; }

    /// <summary>Адреса N-ї сторінки списку вакансій (нумерація з 1); null — такої сторінки на сайті немає.</summary>
    string? ListPageUrl(int page);

    /// <summary>Вакансії зі сторінки списку; порожній список — вакансій немає.</summary>
    List<RawVacancy> ParseListPage(string html);

    /// <summary>Те, чого немає в списку, зі сторінки однієї вакансії; поля, яких на сторінці немає, лишаються null.</summary>
    RawVacancy ParseJobPage(string html);
}

/// <summary>Стрічка, у якій сайт згрупував вакансії за мінімальним досвідом; <see cref="Months"/> — нижня межа групи.</summary>
public sealed record ExperienceFacet(string Url, int Months);

/// <summary>
/// Сайт, який віддає додаткові стрічки за рівнем досвіду (у DOU це фасети RSS: exp=0-1, 1-3, 3-5, 5plus).
/// Обхід читає їх тим самим ввічливим механізмом, що й сторінки списку, і ставить вакансіям мінімальний досвід у місяцях.
/// </summary>
public interface IExperienceFacetSource
{
    /// <summary>Стрічки досвіду від найнижчої вимоги до найвищої.</summary>
    IReadOnlyList<ExperienceFacet> ExperienceFacets { get; }
}

/// <summary>
/// Сайт, сторінки якого звичайний HTTP-запит не відкриває: або Cloudflare відповідає боту 403,
/// або список вакансій рендериться лише в браузері. Такі сайти обходяться через <see cref="IBrowserFetcher"/>.
/// </summary>
public interface IBrowserOnlySite : IJobSiteParser;

/// <summary>
/// Обходить один сайт, не навантажуючи його (THR-11, PERF-003): перевіряє robots.txt, робить паузу перед кожним запитом,
/// читає кілька сторінок списку, а для нових вакансій — ще й їхні сторінки.
/// Сторінку вакансії читає один раз: поки вакансія лишається в списку, дані з неї беруться з пам'яті.
/// </summary>
public sealed class SiteCrawler
{
    // Чесно називаємо себе сайту (THR-11): за адресою репозиторію видно, хто робить запити
    private const string UserAgent = "WaterfallJobParser/1.0 (+https://github.com/ukma-fin-ssdm-2026/waterfall)";
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    // Сторінка зі списком важить 300–400 КБ; у кілька разів більша відповідь — не та сторінка, на яку чекаємо
    private const long MaxPageSize = 5 * 1024 * 1024;

    // Сайт відмовив (403 — перевірка на ботів, 429 — забагато запитів, 503 — перевантаження): даємо йому відпочити годину,
    // за кожну наступну відмову поспіль — удвічі довше, але не більше доби
    private static readonly TimeSpan FirstPause = TimeSpan.FromHours(1);
    private static readonly TimeSpan LongestPause = TimeSpan.FromDays(1);
    private static readonly HttpStatusCode[] RefusalCodes = [HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests, HttpStatusCode.ServiceUnavailable];

    private readonly IJobSiteParser _site;
    private readonly int _pages;
    private readonly TimeSpan _requestDelay;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IBrowserFetcher? _browserFetcher;
    private readonly bool _readJobPages;
    private readonly bool _followRobotsTxt;
    private readonly int? _maxJobPages;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;

    // Дані зі сторінок вакансій, що були в списку під час останнього обходу
    private Dictionary<string, RawVacancy> _jobPages = [];

    private TimeSpan _pause = TimeSpan.Zero;
    private DateTimeOffset _pausedUntil = DateTimeOffset.MinValue;

    // readJobPages = false — лише сторінки списку, без сторінки кожної вакансії: так пошук на запит відповідає за секунди, а не хвилини.
    // followRobotsTxt = false — robots.txt не читаємо (пошук на запит по Work.ua і Robota.ua, рішення команди); пауза між запитами лишається
    // maxJobPages — скільки сторінок вакансій прочитати за обхід (null — усі): решта вакансій лише зі списку
    public SiteCrawler(IJobSiteParser site, int pages, TimeSpan requestDelay, IHttpClientFactory httpClientFactory, ILogger logger, TimeProvider? time = null, IBrowserFetcher? browserFetcher = null, bool readJobPages = true, bool followRobotsTxt = true, int? maxJobPages = null)
    {
        _maxJobPages = maxJobPages;
        _site = site;
        _pages = pages;
        _requestDelay = requestDelay;
        _httpClientFactory = httpClientFactory;
        _browserFetcher = browserFetcher;
        _readJobPages = readJobPages;
        _followRobotsTxt = followRobotsTxt;
        _logger = logger;
        _time = time ?? TimeProvider.System;
    }

    public string Name => _site.Name;

    /// <summary>
    /// Останній обхід не дочитав список: сторінка списку не відкрилася (браузер, Cloudflare, мережа), сайт на паузі
    /// після відмови або robots.txt недоступний. Такий результат неповний, і кешувати його як «нічого не знайдено» не можна.
    /// </summary>
    public bool LastCrawlIncomplete { get; private set; }

    /// <summary>Сайт вимкнено, якщо в налаштуваннях для нього 0 сторінок.</summary>
    public bool Enabled => _pages > 0;

    /// <summary>
    /// Читає перші сторінки списку вакансій і сторінки нових вакансій.
    /// Якщо сайт перестав відповідати посеред обходу, повертає те, що встигли зібрати.
    /// Після кожної прочитаної сторінки списку викликає onListPage з її номером і кількістю зібраних вакансій (для шкали прогресу).
    /// </summary>
    public async Task<List<RawVacancy>> CrawlAsync(CancellationToken ct, Action<int, int>? onListPage = null)
    {
        LastCrawlIncomplete = true;
        if (_time.GetUtcNow() < _pausedUntil)
        {
            _logger.LogInformation("{Site} пропускаємо до {Until:u}: сайт нещодавно відмовив у доступі.", _site.Name, _pausedUntil);
            return [];
        }

        using HttpClient http = _httpClientFactory.CreateClient(nameof(JobParserService));
        http.Timeout = RequestTimeout;
        http.MaxResponseContentBufferSize = MaxPageSize;
        http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        // Заголовки на сторінках («Необхідні навички») залежать від мови
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("uk");

        // robots.txt читаємо щоразу: сайт може будь-коли закрити розділ для ботів
        RobotsTxt? robots = _followRobotsTxt ? await LoadRobotsAsync(http, ct) : RobotsTxt.AllowAll;
        if (robots is null)
        {
            return [];
        }

        CrawlState crawl = new() { ReadJobPages = _readJobPages };
        for (int page = 1; page <= _pages; page++)
        {
            List<RawVacancy> fresh = await ReadListPageAsync(http, robots, page, crawl, ct);
            if (fresh.Count == 0)
            {
                break;
            }

            foreach (RawVacancy job in fresh)
            {
                crawl.Items.Add(await WithJobPageAsync(http, robots, job, crawl, ct));

                // Сторінки вакансій читаються довго (Robota.ua — браузером): лічильник знайдених росте по одній
                if (crawl.ReadJobPages)
                {
                    onListPage?.Invoke(page - 1, crawl.Items.Count);
                }
            }

            onListPage?.Invoke(page, crawl.Items.Count);
        }

        // Мінімальний досвід із фасетних стрічок — лише для вакансій, у яких джерело не дало числа
        if (crawl.Items.Count > 0)
        {
            crawl.Items = await ApplyExperienceFacetsAsync(http, robots, crawl.Items, ct);
        }

        RememberJobPages(crawl);
        LastCrawlIncomplete = crawl.ListPageFailed;
        if (crawl.Refusal is null)
        {
            _pause = TimeSpan.Zero;
        }
        else
        {
            PauseAfterRefusal(crawl.Refusal.RetryAfter);
        }

        _logger.LogInformation("З {Site} завантажено вакансій: {Count}.", _site.Name, crawl.Items.Count);
        return crawl.Items;
    }

    /// <summary>
    /// Нові вакансії з N-ї сторінки списку. Порожній список — далі не йдемо: такої сторінки немає, robots.txt її не дозволяє,
    /// сайт не відповів або нових вакансій на сторінці вже немає.
    /// </summary>
    private async Task<List<RawVacancy>> ReadListPageAsync(HttpClient http, RobotsTxt robots, int page, CrawlState crawl, CancellationToken ct)
    {
        string? url = _site.ListPageUrl(page);
        if (url is null)
        {
            return [];
        }

        if (!robots.IsAllowed(new Uri(url).PathAndQuery))
        {
            _logger.LogWarning("robots.txt {Site} не дозволяє ботам читати {Url}, тож далі не йдемо.", _site.Name, url);
            return [];
        }

        List<RawVacancy> jobs;
        try
        {
            jobs = _site.ParseListPage(await GetPageAsync(http, url, ct));
        }
        catch (Exception ex) when (IsSiteFailure(ex, ct))
        {
            _logger.LogWarning("Сторінка {Url} недоступна ({Error}); обробляємо {Count} вакансій, зібраних раніше.", url, ex.Message, crawl.Items.Count);
            crawl.Refusal = ex as SiteRefusedException;
            crawl.Interrupted = true;
            // 404 на сторінці списку — сторінки просто немає (кінець списку), а не збій сайту
            crawl.ListPageFailed |= ex is not HttpRequestException { StatusCode: HttpStatusCode.NotFound };
            return [];
        }

        // За межами списку сайт показує першу сторінку (Djinni) чи порожню (Work.ua): нових вакансій немає — зупиняємося.
        // Так само відкидаємо вакансію, що з'їхала на наступну сторінку, поки ми читали попередню (артефакт пагінації).
        List<RawVacancy> fresh = jobs.Where(job => job.Id is null || crawl.SeenIds.Add(job.Id)).ToList();
        if (fresh.Count == 0 && page == 1)
        {
            _logger.LogWarning("На {Url} не знайдено вакансій: можливо, {Site} змінив розмітку сторінки.", url, _site.Name);
        }

        return fresh;
    }

    /// <summary>
    /// Вакансія зі списку разом із даними з її сторінки: з пам'яті, якщо сторінку вже читали, інакше щойно прочитаними.
    /// Якщо даних сторінки немає, вакансія лишається такою, як у списку.
    /// </summary>
    private async Task<RawVacancy> WithJobPageAsync(HttpClient http, RobotsTxt robots, RawVacancy job, CrawlState crawl, CancellationToken ct)
    {
        RawVacancy? details = null;
        if (job.Id is not null && !_jobPages.TryGetValue(job.Id, out details) && crawl.ReadJobPages
            && (_maxJobPages is null || crawl.JobPagesRead < _maxJobPages) && IsAllowedJobPage(job.Url, robots))
        {
            crawl.JobPagesRead++;
            details = await ReadJobPageAsync(http, job.Url!, crawl, ct);
        }

        if (details is null)
        {
            // Лише дані зі списку: при збереженні вони не затруть повніші, прочитані раніше зі сторінки вакансії
            return job with { ListOnly = true };
        }

        crawl.JobPages[job.Id!] = details;
        return WithJobPage(job, details);
    }

    /// <summary>Дані зі сторінки вакансії; null — сторінка не відкрилася.</summary>
    private async Task<RawVacancy?> ReadJobPageAsync(HttpClient http, string url, CrawlState crawl, CancellationToken ct)
    {
        try
        {
            return _site.ParseJobPage(await GetPageAsync(http, url, ct));
        }
        catch (Exception ex) when (IsSiteFailure(ex, ct))
        {
            // Вакансія корисна й без сторінки: збережемо те, що є в списку.
            // Решту сторінок вакансій у цьому обході не чіпаємо, щоб не тиснути на сайт, який уже збоїть.
            _logger.LogWarning("Сторінка вакансії {Url} недоступна ({Error}); решту вакансій беремо лише зі списку.", url, ex.Message);
            crawl.Refusal = ex as SiteRefusedException;
            crawl.ReadJobPages = false;
            return null;
        }
    }

    // Пам'ятаємо лише вакансії з цього обходу: решта зникла зі списку й більше не знадобиться.
    // Якщо ж обхід обірвався, старі записи ще можуть знадобитися наступного разу.
    private void RememberJobPages(CrawlState crawl)
    {
        if (crawl.Interrupted)
        {
            foreach ((string id, RawVacancy details) in crawl.JobPages)
            {
                _jobPages[id] = details;
            }
        }
        else
        {
            _jobPages = crawl.JobPages;
        }
    }

    /// <summary>Дані зі сторінки вакансії доповнюють і уточнюють дані зі списку (наприклад, повний опис замість скороченого).</summary>
    public static RawVacancy WithJobPage(RawVacancy fromList, RawVacancy fromPage) => fromList with
    {
        Title = fromPage.Title ?? fromList.Title,
        ExperienceMonths = fromPage.ExperienceMonths ?? fromList.ExperienceMonths,
        Company = fromPage.Company ?? fromList.Company,
        Salary = fromPage.Salary ?? fromList.Salary,
        Location = fromPage.Location ?? fromList.Location,
        FullAddress = fromPage.FullAddress ?? fromList.FullAddress,
        Posted = fromPage.Posted ?? fromList.Posted,
        Experience = fromPage.Experience ?? fromList.Experience,
        Employment = fromPage.Employment ?? fromList.Employment,
        Category = fromPage.Category ?? fromList.Category,
        DescriptionHtml = fromPage.DescriptionHtml ?? fromList.DescriptionHtml,
        Tags = fromPage.Tags ?? fromList.Tags
    };

    /// <summary>
    /// Дочитує фасетні стрічки досвіду (наприклад, DOU exp=0-1 … 5plus) і проставляє вакансіям нижню межу досвіду.
    /// Запитів рівно стільки, скільки потрібно: читаємо, поки всі вакансії без числа не отримали мітку.
    /// Вакансія, що потрапила в кілька фасетів (рік досвіду є і в 0-1, і в 1-3), бере вищу нижню межу.
    /// </summary>
    private async Task<List<RawVacancy>> ApplyExperienceFacetsAsync(
        HttpClient http, RobotsTxt robots, List<RawVacancy> rawItems, CancellationToken ct)
    {
        if (_site is not IExperienceFacetSource source)
        {
            return rawItems;
        }

        int unlabelled = rawItems.Count(item => item.ExperienceMonths is null);
        if (unlabelled == 0)
        {
            return rawItems;
        }

        Dictionary<string, int> labels = new(StringComparer.Ordinal);
        foreach (ExperienceFacet facet in source.ExperienceFacets)
        {
            if (!robots.IsAllowed(new Uri(facet.Url).PathAndQuery))
            {
                _logger.LogWarning("robots.txt {Site} не дозволяє читати фасет досвіду {Url}, тож мітки беремо лише з попередніх.", _site.Name, facet.Url);
                break;
            }

            List<RawVacancy> facetItems;
            try
            {
                facetItems = _site.ParseListPage(await GetPageAsync(http, facet.Url, ct));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // Фасет — лише уточнення досвіду: будь-який збій (мережа, розмітка) не має ламати збір
                _logger.LogWarning("Фасет досвіду {Url} недоступний ({Error}); досвід цих вакансій виведемо з тексту.", facet.Url, ex.Message);
                if (ex is SiteRefusedException refusal)
                {
                    PauseAfterRefusal(refusal.RetryAfter);
                }

                break;
            }

            foreach (RawVacancy item in facetItems)
            {
                if (item.Id is not null)
                {
                    labels[item.Id] = Math.Max(labels.GetValueOrDefault(item.Id), facet.Months);
                }
            }

            unlabelled = rawItems.Count(item => item.ExperienceMonths is null && (item.Id is null || !labels.ContainsKey(item.Id)));
            if (unlabelled == 0)
            {
                break;
            }
        }

        for (int i = 0; i < rawItems.Count; i++)
        {
            if (rawItems[i].ExperienceMonths is null
                && rawItems[i].Id is { } id
                && labels.TryGetValue(id, out int months))
            {
                rawItems[i] = rawItems[i] with { ExperienceMonths = months };
            }
        }

        return rawItems;
    }

    /// <summary>
    /// Відсутній robots.txt (404 та інші 4xx) дозволяє все, а збій сервера (5xx) — ні: тоді сайт пропускаємо (null)
    /// й даємо йому відпочити. Так само, якщо сайт попросив не поспішати (429) або не пускає до robots.txt (401, 403 —
    /// як перевірка Cloudflare на robota.ua): RFC 9309 таке дозволяє вважати відсутнім файлом, але сайт цим прямо закривається від ботів.
    /// </summary>
    private async Task<RobotsTxt?> LoadRobotsAsync(HttpClient http, CancellationToken ct)
    {
        Uri robotsUrl = new(_site.Home, "/robots.txt");

        // Сайт за Cloudflare пускає до robots.txt лише браузер, тож і його читаємо браузером
        if (_site is IBrowserOnlySite)
        {
            if (_browserFetcher is not null)
            {
                try
                {
                    string rawContent = await _browserFetcher.GetPageAsync(robotsUrl.ToString(), ct);
                    return RobotsTxt.Parse(ExtractPlainText(rawContent));
                }
                catch (Exception ex) when (IsSiteFailure(ex, ct))
                {
                    _logger.LogWarning("{Url} недоступний у браузері ({Error}), тож сайт пропускаємо.", robotsUrl, ex.Message);
                    return null;
                }
            }

            _logger.LogWarning("{Site} вимагає браузера для читання robots.txt, але IBrowserFetcher відсутній; пробуємо HTTP-запит.", _site.Name);
        }

        HttpResponseMessage response;
        try
        {
            response = await http.GetAsync(robotsUrl, ct);
        }
        catch (Exception ex) when (IsSiteFailure(ex, ct))
        {
            _logger.LogWarning("Не вдалося завантажити robots.txt з {Url} ({Error}). Пропускаємо сайт для запобігання перевантаженню.", robotsUrl, ex.Message);
            PauseAfterRefusal(null);
            return null;
        }

        using (response)
        {
            if (response.IsSuccessStatusCode)
            {
                return RobotsTxt.Parse(await response.Content.ReadAsStringAsync(ct));
            }

            if ((int)response.StatusCode >= 500
                || response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                _logger.LogWarning("{Url} недоступний (код {Status}), тож сайт пропускаємо.", robotsUrl, (int)response.StatusCode);
                PauseAfterRefusal(response.Headers.RetryAfter);
                return null;
            }

            return RobotsTxt.AllowAll;
        }
    }

    private async Task<string> GetPageAsync(HttpClient http, string url, CancellationToken ct)
    {
        // Пауза перед кожним запитом, щоб не навантажувати сайт і не отримати бан (THR-11, PERF-003)
        await Task.Delay(_requestDelay, ct);

        // Сайти за Cloudflare чи з клієнтським рендером обходимо справжнім браузером: звичайний запит ботом
        // вони не пускають (403) або віддають порожню оболонку без вакансій.
        if (_site is IBrowserOnlySite)
        {
            if (_browserFetcher is not null)
            {
                return await _browserFetcher.GetPageAsync(url, ct);
            }

            _logger.LogWarning("{Site} вимагає справжнього браузера (IBrowserOnlySite), але IBrowserFetcher не налаштовано; пробуємо прямий HTTP-запит.", _site.Name);
        }

        using HttpResponseMessage response = await http.GetAsync(url, ct);
        if (RefusalCodes.Contains(response.StatusCode))
        {
            throw new SiteRefusedException(response);
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    /// <summary>
    /// Не звертаємося до сайту, поки не мине пауза. Якщо сайт сам сказав у Retry-After, скільки чекати, і це довше,
    /// ніж ми чекали б самі, слухаємося сайту.
    /// </summary>
    private void PauseAfterRefusal(RetryConditionHeaderValue? retryAfter)
    {
        _pause = _pause == TimeSpan.Zero ? FirstPause : TimeSpan.FromTicks(Math.Min(_pause.Ticks * 2, LongestPause.Ticks));
        DateTimeOffset now = _time.GetUtcNow();
        DateTimeOffset askedUntil = retryAfter?.Date ?? now + (retryAfter?.Delta ?? TimeSpan.Zero);
        _pausedUntil = now + _pause > askedUntil ? now + _pause : askedUntil;
        _logger.LogWarning("{Site} відмовив у доступі, тож наступна спроба не раніше {Until:u}.", _site.Name, _pausedUntil);
    }

    // Ходимо лише на сам сайт, навіть якщо в даних сторінки опиниться чуже посилання, і лише туди, куди дозволяє robots.txt
    private bool IsAllowedJobPage(string? url, RobotsTxt robots) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host == _site.Home.Host
        && robots.IsAllowed(uri.PathAndQuery);

    /// <summary>
    /// Перевіряє, чи є помилка збоєм сайту/мережі (мережевий запит, HTTP 4xx/5xx, таймаут або збій рушія браузера).
    /// </summary>
    private static bool IsSiteFailure(Exception ex, CancellationToken ct) =>
        ex is HttpRequestException
        || ex is TimeoutException
        || ex.GetType().Namespace?.StartsWith("PuppeteerSharp", StringComparison.Ordinal) == true
        || (ex is TaskCanceledException && !ct.IsCancellationRequested);

    /// <summary>
    /// Chromium автоматично огортає чистий текст (text/plain) сторінки robots.txt у розмітку HTML:
    /// &lt;html&gt;&lt;body&gt;&lt;pre&gt;...&lt;/pre&gt;&lt;/body&gt;&lt;/html&gt;. Цей метод дістає чистий текст для парсера.
    /// </summary>
    private static string ExtractPlainText(string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return string.Empty;

        int preStart = content.IndexOf("<pre", StringComparison.OrdinalIgnoreCase);
        if (preStart >= 0)
        {
            int contentStart = content.IndexOf('>', preStart);
            if (contentStart >= 0)
            {
                contentStart++;
                int preEnd = content.IndexOf("</pre>", contentStart, StringComparison.OrdinalIgnoreCase);
                if (preEnd > contentStart)
                {
                    return WebUtility.HtmlDecode(content[contentStart..preEnd]);
                }
            }
        }

        return content;
    }

    /// <summary>Сайт прямо відмовив (403, 429, 503) — на відміну від випадкового збою, це привід зробити паузу.</summary>
    private sealed class SiteRefusedException(HttpResponseMessage response)
        : HttpRequestException($"сайт відмовив: {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode)
    {
        public RetryConditionHeaderValue? RetryAfter { get; } = response.Headers.RetryAfter;
    }

    /// <summary>Те, що накопичується за один обхід сайту.</summary>
    private sealed class CrawlState
    {
        public List<RawVacancy> Items { get; set; } = [];

        // Id вакансій, уже бачених у цьому обході
        public HashSet<string> SeenIds { get; } = [];

        // Дані зі сторінок вакансій цього обходу; після обходу вони замінять _jobPages
        public Dictionary<string, RawVacancy> JobPages { get; } = [];

        // false — сторінка вакансії вже не відкрилася, тож решту вакансій беремо лише зі списку
        public bool ReadJobPages { get; set; } = true;

        // Сторінка списку не відкрилася, і обхід обірвався
        public bool Interrupted { get; set; }

        // Сторінка списку не відкрилася через збій (не 404): результат обходу неповний
        public bool ListPageFailed { get; set; }

        // Скільки сторінок вакансій уже відкрито в цьому обході (для ліміту maxJobPages)
        public int JobPagesRead { get; set; }

        // Останній збій, якщо це була пряма відмова сайту (403, 429, 503): привід для паузи
        public SiteRefusedException? Refusal { get; set; }
    }
}