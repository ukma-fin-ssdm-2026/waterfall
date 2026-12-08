// AI: нормалізація сирих вакансій і збереження в БД (issue #62); перевірено: юніт-тести tests/waterfall.Ingestion.Tests, ручний запуск API, самоперевірка автора (§8)
// AI: досвід у місяцях із джерела з запасним розбором тексту; перевірено: тести VacancyIngestionServiceTests
// AI: дані лише зі списку не затирають повніші збережені (KeepStoredDetails) (issue #62); перевірено: тести VacancyIngestionServiceTests на SQLite, самоперевірка автора (§8)
// AI: після збереження нових чи оновлених вакансій скидається кеш каталогу (issue #62); перевірено: тести VacancyIngestionServiceTests, живий прогін ШІ-консультанта 08.12.2026, самоперевірка автора (§8)

using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Waterfall.Repository.Entities;
using Waterfall.Repository.Interfaces;
using Waterfall.Repository.Normalization;
using Waterfall.Services.Interfaces;
using Waterfall.Services.Models.Vacancies;

namespace Waterfall.Services;

/// <summary>
/// Чистить і стандартизує сирі вакансії (назва, опис, зарплата, дата, навички)
/// та зберігає їх через <see cref="IVacancyRepository.BulkUpsertAsync"/>.
/// Збираємо з Djinni, Work.ua, Robota.ua і DOU.
/// </summary>
public class VacancyIngestionService : IVacancyIngestionService
{
    // Для кожного сайту: домен, на який мають вести посилання (THR-03), і валюта зарплати, якщо сайт її не вказав
    private static readonly Dictionary<JobSource, (string Host, string Currency)> KnownSources = new()
    {
        [JobSource.Djinni] = ("djinni.co", "USD"), // Djinni публікує зарплати в доларах
        [JobSource.WorkUa] = ("work.ua", "UAH"),
        [JobSource.RobotaUa] = ("robota.ua", "UAH"),
        [JobSource.Dou] = ("dou.ua", "USD")        // на DOU зарплати теж здебільшого в доларах
    };

    // Більше значення в «N … тому» не буває реальною датою публікації. До того ж, навіть 10 000 місяців тому ще не виводять дату за межі календаря.
    private const int MaxTimeAgo = 10_000;

    // Тайм-аут захищає від зависання регулярного виразу на шкідливому вводі (ReDoS)
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly Regex ScriptOrStyle = new(@"<(script|style)\b.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, RegexTimeout);
    private static readonly Regex LineBreakTag = new(@"<(br|/p|/li|/div|/h\d)\b[^>]*>", RegexOptions.IgnoreCase, RegexTimeout);
    private static readonly Regex AnyTag = new(@"<[^>]*>", RegexOptions.None, RegexTimeout);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.None, RegexTimeout);

    // Апостроф, який роботодавець набрав у редакторі без Unicode і сайт віддав як «?»: «обов?язки», «інтерв?ю».
    // Знак питання між приголосною та я/ю/є/ї без пробілу в українському тексті інакше не трапляється
    private static readonly Regex LostApostrophe = new(
        @"(?<=[бвгґджзклмнпрстфхцчшщБВГҐДЖЗКЛМНПРСТФХЦЧШЩ])\?(?=[яюєї])",
        RegexOptions.None,
        RegexTimeout);

    // Сума: ціле чи дробове число («3,5»), за ним може йти множник «k»/«к»/«тис.»
    private static readonly Regex Amount = new(@"(?<![\d.,])(?<num>\d+(?:[.,]\d+)?)\s*(?<k>(?:k|к)(?!\p{L})|тис)?", RegexOptions.None, RegexTimeout);

    // Розділювач тисяч: «45 000», «4,500», «4.500» (саме три цифри після нього)
    private static readonly Regex ThousandsSeparator = new(@"(?<=\d)[\s,.](?=\d{3}(?!\d))", RegexOptions.None, RegexTimeout);

    private static readonly Regex Percent = new(@"\d+(?:[.,]\d+)?\s*%", RegexOptions.None, RegexTimeout);

    // Після «+» — бонуси, після «або» чи дужки — та сама сума в іншій валюті, після коми з пробілом — примітки
    private static readonly Regex SalaryExtras = new(@"\+|\(|(?<!\p{L})(?:або|or)(?!\p{L})|[,;]\s", RegexOptions.None, RegexTimeout);

    // «до» і «від» — лише окремими словами: інакше «бонуси за домовленістю» робили б суму максимумом
    private static readonly Regex UpTo = new(@"(?<!\p{L})(?:до|up\s+to|max)(?!\p{L})", RegexOptions.None, RegexTimeout);
    private static readonly Regex From = new(@"(?<!\p{L})(?:від|from|min)(?!\p{L})", RegexOptions.None, RegexTimeout);

    // Ставка за годину, зміну чи день — не місячна зарплата, і з каталогом її не порівняти
    private static readonly Regex NotMonthlyRate = new(
        @"/\s*(?:год|hour|hr|h|змін|день|day|shift)(?!\p{L})|/\s*(?:годин|змін)|за\s+(?:годину|зміну|день|добу)|per\s+(?:hour|day|shift)|погодинн|hourly",
        RegexOptions.None,
        RegexTimeout);

    // «3 дні тому», «10 хв. тому», «тиждень тому» (без числа — одна одиниця), «2 days ago», «an hour ago»
    private static readonly Regex TimeAgo = new(
        @"(?<![\p{L}\d])(?:(?<num>\d+)\s*)?(?<unit>хв|год|дн|ден|тиж|міс|рік|рок|min|hour|day|week|month|year)\p{L}*\.?\s*(?:тому|ago)(?!\p{L})",
        RegexOptions.IgnoreCase,
        RegexTimeout);

    // «04 грудня 2026», «27 листопада» (без року — найближча минула дата)
    private static readonly Regex DayMonthName = new(
        @"(?<![\d])(?<day>\d{1,2})\s+(?<month>січ|лют|бер|кві|тра|чер|лип|сер|вер|жов|лис|гру)\p{L}*\.?(?:\s+(?<year>\d{4}))?",
        RegexOptions.IgnoreCase,
        RegexTimeout);

    private static readonly string[] MonthStems = ["січ", "лют", "бер", "кві", "тра", "чер", "лип", "сер", "вер", "жов", "лис", "гру"];

    // Українські сайти пишуть день першим, навіть з однією цифрою: «8.10.2026» — це 8 жовтня, а не 10 серпня
    private static readonly string[] DayFirstFormats = ["d.M.yyyy", "d/M/yyyy"];

    // Кирилицю й «+» лишаємо як є: інакше «Комунікація» чи «C++» лягли б у БД як \uXXXX, що ускладнює пошук
    // і порівняння тегів у SkillsJson. Це безпечно, бо цей JSON не вставляється в HTML: API віддає навички окремим масивом.
    private static readonly JsonSerializerOptions SkillsJsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private const string UnknownCategory = "Інше";
    private const string UnknownValue = "Не вказано";
    private const string EmptySkillsJson = "[]";

    private readonly IVacancyRepository _repository;
    private readonly ILogger<VacancyIngestionService> _logger;
    private readonly IVacancyCacheService? _cacheService;

    /// <param name="repository">Сховище вакансій.</param>
    /// <param name="logger">Журнал збереження.</param>
    /// <param name="cacheService">
    /// Кеш каталогу: без скидання щойно збережені вакансії (пошук на сайтах, фоновий збір, живий пошук
    /// ШІ-консультанта) не видно в пошуку, доки не застаріє закешована сторінка.
    /// </param>
    public VacancyIngestionService(
        IVacancyRepository repository,
        ILogger<VacancyIngestionService> logger,
        IVacancyCacheService? cacheService = null)
    {
        _repository = repository;
        _logger = logger;
        _cacheService = cacheService;
    }

    public async Task<IngestionResult> ProcessRawVacanciesAsync(IReadOnlyList<RawVacancy> rawItems, CancellationToken ct = default)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        List<VacancyDB> vacancies = [];
        List<VacancyDB> listOnly = [];

        foreach (RawVacancy raw in rawItems)
        {
            (VacancyDB? vacancy, string? error) = Normalize(raw, now);
            if (vacancy is null)
            {
                _logger.LogWarning("Вакансію {ExternalId} пропущено: {Reason}.", raw.Id, error);
                continue;
            }

            vacancies.Add(vacancy);
            if (raw.ListOnly)
            {
                listOnly.Add(vacancy);
            }
        }

        await KeepStoredDetailsAsync(listOnly, ct);
        (int created, int updated) = await _repository.BulkUpsertAsync(vacancies, ct);
        IngestionResult result = new(created, updated, rawItems.Count - vacancies.Count);

        if ((created > 0 || updated > 0) && _cacheService is not null)
        {
            await _cacheService.InvalidateCatalogAsync(ct);
        }

        _logger.LogInformation(
            "Збережено вакансії: нових {Created}, оновлених {Updated}, пропущено {Skipped}.",
            result.Created, result.Updated, result.Skipped);
        return result;
    }

    /// <summary>
    /// Вакансії, по яких не читали сторінку, доповнюємо тим, що вже є в БД: інакше швидкий пошук Work.ua затер би
    /// повний опис уривком із картки, а навички, досвід і графік — порожнечею, для всіх користувачів.
    /// </summary>
    private async Task KeepStoredDetailsAsync(List<VacancyDB> listOnly, CancellationToken ct)
    {
        foreach (IGrouping<string, VacancyDB> bySource in listOnly.GroupBy(v => v.Source))
        {
            IReadOnlyList<VacancyDB> stored = await _repository.GetBySourceIdsAsync(
                bySource.Key, bySource.Select(v => v.ExternalId!).Distinct().ToList(), ct);
            Dictionary<string, VacancyDB> byId = stored
                .Where(v => v.ExternalId is not null)
                .GroupBy(v => v.ExternalId!)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            foreach (VacancyDB vacancy in bySource)
            {
                if (byId.TryGetValue(vacancy.ExternalId!, out VacancyDB? existing))
                {
                    KeepStoredDetails(vacancy, existing);
                }
            }
        }
    }

    /// <summary>
    /// Поля, яких у списку немає або які там скорочені, беремо зі збереженого запису, якщо він повніший.
    /// Назву, зарплату, компанію й місто список дає повністю, тож їх оновлюємо як завжди (крім порожніх).
    /// </summary>
    public static void KeepStoredDetails(VacancyDB fromList, VacancyDB stored)
    {
        // Уривок із картки коротший за повний опис зі сторінки вакансії
        if (fromList.Description.Length < stored.Description.Length)
        {
            fromList.Description = stored.Description;
        }

        if (fromList.SkillsJson == EmptySkillsJson && stored.SkillsJson != EmptySkillsJson)
        {
            fromList.SkillsJson = stored.SkillsJson;
        }

        if (fromList.Experience is null && stored.Experience is not null)
        {
            fromList.Experience = stored.Experience;
            fromList.ExperienceMonths = stored.ExperienceMonths;
        }

        fromList.ExperienceMonths ??= stored.ExperienceMonths;
        fromList.Schedule ??= stored.Schedule;
        fromList.FullAddress ??= stored.FullAddress;

        // Категорія зі списку — щонайбільше та, що в запиті (DOU, Work.ua); зі сторінки вакансії вона точніша
        if (stored.Category != UnknownCategory)
        {
            fromList.Category = stored.Category;
        }

        if (fromList.Company == UnknownValue)
        {
            fromList.Company = stored.Company;
        }

        if (fromList.Location == UnknownValue)
        {
            fromList.Location = stored.Location;
        }

        if (fromList.SalaryMin is null && fromList.SalaryMax is null)
        {
            (fromList.SalaryMin, fromList.SalaryMax, fromList.Currency) = (stored.SalaryMin, stored.SalaryMax, stored.Currency);
        }
    }

    /// <summary>
    /// Перетворює сиру вакансію на запис БД. Якщо вакансія непридатна (немає назви, опису
    /// чи посилання веде не на сайт-джерело), повертає null і причину.
    /// </summary>
    public static (VacancyDB? Vacancy, string? Error) Normalize(RawVacancy raw, DateTimeOffset now)
    {
        if (!KnownSources.TryGetValue(raw.Source, out (string Host, string Currency) source))
        {
            return (null, $"невідоме джерело {raw.Source}");
        }

        if (string.IsNullOrWhiteSpace(raw.Id))
        {
            return (null, "немає id вакансії");
        }

        string title = CleanText(raw.Title);
        // 2 символи — мінімум: є справжні назви посад на кшталт QA, PM чи UX, а «-» чи «.» — сміття
        if (title.Length < 2)
        {
            return (null, "немає назви посади");
        }

        string description = CleanText(raw.DescriptionHtml);
        if (description.Length == 0)
        {
            return (null, "немає опису");
        }

        // Фішингове посилання не має потрапити в каталог під виглядом вакансії з Djinni чи Work.ua (THR-03)
        string? url = NormalizeUrl(raw.Url, source.Host);
        if (url is null)
        {
            return (null, $"посилання веде не на {source.Host}");
        }

        (decimal? salaryMin, decimal? salaryMax, string currency) = ParseSalary(raw.Salary, source.Currency);
        string? experience = NullIfEmpty(Cut(CleanText(raw.Experience), 100));

        string? fullAddress = NullIfEmpty(Cut(CleanText(raw.FullAddress), 300));

        VacancyDB vacancy = new()
        {
            Id = Guid.NewGuid(),
            Source = raw.Source.ToString(),
            ExternalId = Cut(raw.Id.Trim(), 100),
            SourceUrl = url,
            Title = Cut(title, 200),
            Company = Cut(OrDefault(CleanText(raw.Company), UnknownValue), 200),
            Description = description,
            Category = Cut(OrDefault(CleanText(raw.Category), UnknownCategory), 100),
            Location = Cut(OrDefault(CleanText(raw.Location), UnknownValue), 200),
            FullAddress = fullAddress,
            Schedule = NullIfEmpty(Cut(CleanText(raw.Employment), 100)),
            Experience = experience,
            // Точне число місяців від джерела (Djinni, фасети DOU) не перезаписуємо вгадуванням із тексту
            ExperienceMonths = raw.ExperienceMonths ?? VacancyExperienceParser.ParseMonths(experience, description),
            SalaryMin = salaryMin,
            SalaryMax = salaryMax,
            Currency = currency,
            // Навички — лише ті, що вказав роботодавець; якщо поля немає, список порожній
            SkillsJson = JsonSerializer.Serialize(ParseSkills(raw.Tags), SkillsJsonOptions),
            PublishedAt = ParsePublishedAt(raw.Posted, now),
            FirstSeenAt = now,
            LastSeenAt = now,
            IsActive = true
        };

        return (vacancy, null);
    }

    /// <summary>
    /// «$3500-4500» → 3500–4500 USD, «до 2500» → лише максимум, «від 2000» → лише мінімум, «$3k-4k» і «3,5–4,5 тис.» → тисячі.
    /// Ставки за годину, зміну чи день і «за домовленістю» дають порожню зарплату. Бонуси після «+», відсотки,
    /// та сама сума в іншій валюті («або …», дужки) і примітки після коми у вилку не потрапляють.
    /// </summary>
    /// <param name="salary">Зарплата так, як її написано на сайті.</param>
    /// <param name="defaultCurrency">Валюта, якщо в рядку її не видно: у Djinni це долари, у Work.ua — гривні.</param>
    public static (decimal? Min, decimal? Max, string Currency) ParseSalary(string? salary, string defaultCurrency = "USD")
    {
        string text = (salary ?? string.Empty).ToLowerInvariant();

        // Основна сума — до першого бонусу, альтернативної валюти чи примітки
        string main = SalaryExtras.Split(ThousandsSeparator.Replace(text, string.Empty), 2)[0];
        main = Percent.Replace(main, " ");

        // Валюта основної суми важливіша: у «41 000 грн або $1000» сума в гривнях
        string currency = DetectCurrency(main, DetectCurrency(text, defaultCurrency));

        if (NotMonthlyRate.IsMatch(text))
        {
            return (null, null, currency);
        }

        List<Match> amounts = Amount.Matches(main).ToList();
        if (amounts.Count == 0)
        {
            return (null, null, currency);
        }

        // «3,5–4,5 тис.» — множник стоїть лише біля другого числа, але стосується обох
        bool thousands = amounts.Any(amount => amount.Groups["k"].Success);
        List<decimal> numbers = amounts
            .Select(amount =>
            {
                decimal value = decimal.Parse(amount.Groups["num"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
                // Math.Round прибирає дробовий хвіст: 3,5 тис. — це 3500, а не 3500,0
                return thousands && value < 1000 ? Math.Round(value * 1000) : value;
            })
            .ToList();

        if (numbers.Count >= 2)
        {
            // Вилку записуємо від меншого до більшого, навіть якщо на сайті її перевернули
            return (Math.Min(numbers[0], numbers[1]), Math.Max(numbers[0], numbers[1]), currency);
        }

        decimal single = numbers[0];
        if (From.IsMatch(main))
        {
            return (single, null, currency);
        }

        if (UpTo.IsMatch(main))
        {
            return (null, single, currency);
        }

        return (single, single, currency);
    }

    /// <summary>Валюта за позначкою в рядку зарплати (уже в нижньому регістрі); якщо позначки немає — типова для сайту.</summary>
    private static string DetectCurrency(string text, string defaultCurrency)
    {
        // Порядок перевірок важливий: якщо в рядку кілька валют, береться перша з них у цьому порядку
        if (text.Contains('$') || text.Contains("usd"))
        {
            return "USD";
        }

        if (text.Contains('€') || text.Contains("eur"))
        {
            return "EUR";
        }

        if (text.Contains('₴') || text.Contains("грн") || text.Contains("uah"))
        {
            return "UAH";
        }

        return defaultCurrency;
    }

    /// <summary>
    /// «сьогодні», «вчора», «позавчора», «3 дні тому», «тиждень тому», «2 days ago», «08.10.2026», «8.10.2026»,
    /// «04 грудня 2026» або ISO 8601. Невідомий формат вважаємо сьогоднішньою датою, дату з майбутнього — теж.
    /// </summary>
    public static DateTimeOffset ParsePublishedAt(string? posted, DateTimeOffset now)
    {
        string text = (posted ?? string.Empty).Trim().ToLowerInvariant();

        if (text.Contains("сьогодні") || text.Contains("щойно") || text.Contains("today") || text.Contains("just now"))
        {
            return now;
        }

        // «позавчора» містить «вчора», тож перевіряється першим
        if (text.Contains("позавчора"))
        {
            return now.AddDays(-2);
        }

        if (text.Contains("вчора") || text.Contains("yesterday"))
        {
            return now.AddDays(-1);
        }

        Match timeAgo = TimeAgo.Match(text);
        if (timeAgo.Success)
        {
            return SubtractTimeAgo(now, timeAgo);
        }

        DateTimeOffset date;
        if (DateTimeOffset.TryParseExact(text, DayFirstFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out date)
            || TryParseMonthName(text, now, out date)
            || DateTimeOffset.TryParse(posted, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out date))
        {
            // Зберігаємо в UTC: БД (DateTimeOffsetToBinaryConverter) сортує за місцевим часом, тож «20:43 +03:00» стала б пізнішою за «18:00 UTC»
            return date > now ? now : date.ToUniversalTime();
        }

        return now;
    }

    /// <summary>
    /// «3 дні тому» → відняти від моменту збору 3 дні; без числа («тиждень тому») — одну одиницю.
    /// Абсурдно велике число — помилка на сайті, а не дата: як і з незрозумілим форматом, беремо момент збору.
    /// </summary>
    private static DateTimeOffset SubtractTimeAgo(DateTimeOffset now, Match timeAgo)
    {
        int value = 1;
        if (timeAgo.Groups["num"].Success
            && (!int.TryParse(timeAgo.Groups["num"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out value) || value > MaxTimeAgo))
        {
            return now;
        }

        string unit = timeAgo.Groups["unit"].Value.ToLowerInvariant();
        try
        {
            return unit switch
            {
                "хв" or "min" => now.AddMinutes(-value),
                "год" or "hour" => now.AddHours(-value),
                "дн" or "ден" or "day" => now.AddDays(-value),
                "тиж" or "week" => now.AddDays(-7 * value),
                "міс" or "month" => now.AddMonths(-value),
                "рік" or "рок" or "year" => now.AddYears(-value),
                _ => now
            };
        }
        catch (ArgumentOutOfRangeException)
        {
            // Дата вийшла б за межі календаря
            return now;
        }
    }

    /// <summary>«04 грудня 2026» чи «27 листопада» (без року — найближча дата, що не пізніша за момент збору).</summary>
    private static bool TryParseMonthName(string text, DateTimeOffset now, out DateTimeOffset date)
    {
        date = default;
        Match match = DayMonthName.Match(text);
        if (!match.Success)
        {
            return false;
        }

        int month = Array.IndexOf(MonthStems, match.Groups["month"].Value.ToLowerInvariant()) + 1;
        int day = int.Parse(match.Groups["day"].Value, CultureInfo.InvariantCulture);
        int year = match.Groups["year"].Success ? int.Parse(match.Groups["year"].Value, CultureInfo.InvariantCulture) : now.Year;
        if (month == 0 || year < 2000 || day > DateTime.DaysInMonth(year, month) || day == 0)
        {
            return false;
        }

        date = new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero);
        if (!match.Groups["year"].Success && date > now)
        {
            // «28 грудня», побачене 3 січня, — це минулий рік
            date = date.AddYears(-1);
        }

        return true;
    }

    /// <summary>
    /// HTML → звичайний текст: script і style видаляються разом із вмістом,
    /// абзаци й пункти списків стають окремими рядками, зайві пробіли зникають,
    /// а загублений апостроф («обов?язки») відновлюється.
    /// </summary>
    public static string CleanText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        string text = ScriptOrStyle.Replace(html, string.Empty);
        text = LineBreakTag.Replace(text, "\n");
        text = AnyTag.Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text);
        text = LostApostrophe.Replace(text, "’");

        IEnumerable<string> lines = text
            .Split('\n')
            .Select(line => Spaces.Replace(line, " ").Trim())
            .Where(line => line.Length > 0);
        return string.Join("\n", lines);
    }

    /// <summary>Приймає лише https-посилання на сайт-джерело і відкидає з нього трекінгові параметри.</summary>
    private static string? NormalizeUrl(string? url, string sourceHost)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        bool fromSource = uri.Host == sourceHost || uri.Host.EndsWith("." + sourceHost, StringComparison.Ordinal);
        return fromSource ? Cut(uri.GetLeftPart(UriPartial.Path), 450) : null;
    }

    private static List<string> ParseSkills(string? tags) =>
        (tags ?? string.Empty)
            .Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(30)
            .ToList();

    private static string OrDefault(string value, string fallback) => value.Length > 0 ? value : fallback;

    private static string? NullIfEmpty(string value) => value.Length > 0 ? value : null;

    // Обрізаємо до довжини колонки в БД (MaxLength у VacancyDB)
    private static string Cut(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];
}
