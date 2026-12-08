// AI: тести порожнього пошуку, блоку «Рекомендовані вакансії» і сторінки «не існує» robota.ua (issue #62); перевірено: dotnet test на розмітці robota.ua 08.12.2026, самоперевірка автора (§8)

using Waterfall.Api.Workers;
using Waterfall.Services;
using Waterfall.Services.Interfaces;
using Waterfall.Services.Models.Vacancies;
using Xunit;

namespace Waterfall.Api.Tests.Workers;

public sealed class RobotaUaParserTests
{
    private readonly RobotaUaParser _parser = new();

    [Fact]
    public void Properties_ShouldReturnValidDefaults()
    {
        Assert.Equal("robota.ua", _parser.Name);
        Assert.Equal(new Uri("https://robota.ua/"), _parser.Home);
    }

    [Theory]
    [InlineData(1, "https://robota.ua/zapros/ukraine")]
    [InlineData(2, "https://robota.ua/zapros/ukraine;page=2")]
    [InlineData(5, "https://robota.ua/zapros/ukraine;page=5")]
    public void ListPageUrl_ValidPage_ReturnsExpectedUrl(int page, string expected)
    {
        string? url = _parser.ListPageUrl(page);
        Assert.Equal(expected, url);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ListPageUrl_InvalidPage_ReturnsNull(int page)
    {
        Assert.Null(_parser.ListPageUrl(page));
    }

    [Fact]
    public void ParseListPage_WithHtmlCards_ParsesAndDeduplicates()
    {
        string html = @"
            <html>
                <body>
                    <main>
                        <!-- Перша валідна вакансія з назвою в h2 -->
                        <a href=""/company123/vacancy9731915?searchId=abc"">
                            <h2>C# Developer</h2>
                        </a>

                        <!-- Дублікат тієї самої вакансії (наприклад, лінк-картинка) -->
                        <a href=""/company123/vacancy9731915"">
                            <span>Логотип</span>
                        </a>

                        <!-- Друга валідна вакансія з альтернативним слешем і класом -->
                        <a href=""https://robota.ua/company456/vacancy/9556822"" title=""QA Engineer"">
                            <span class=""title"">QA Engineer</span>
                        </a>

                        <!-- Стороннє посилання, яке має бути проігнороване -->
                        <a href=""https://google.com/vacancy123"">
                            <h2>Google Job</h2>
                        </a>

                        <!-- Лінк без тексту та без title -->
                        <a href=""/company789/vacancy8187155""></a>
                    </main>
                </body>
            </html>";

        List<RawVacancy> vacancies = _parser.ParseListPage(html);

        Assert.Equal(2, vacancies.Count);

        RawVacancy first = vacancies[0];
        Assert.Equal("9731915", first.Id);
        Assert.Equal("C# Developer", first.Title);
        Assert.Equal("https://robota.ua/company123/vacancy9731915", first.Url);
        Assert.Equal(JobSource.RobotaUa, first.Source);

        RawVacancy second = vacancies[1];
        Assert.Equal("9556822", second.Id);
        Assert.Equal("QA Engineer", second.Title);
        Assert.Equal("https://robota.ua/company456/vacancy/9556822", second.Url);
    }

    [Fact]
    public void ParseListPage_WithStructuredJsonLd_ParsesFullFields()
    {
        string html = @"
            <html>
                <head>
                    <script type=""application/ld+json"">
                    {
                        ""@context"": ""https://schema.org"",
                        ""@type"": ""JobPosting"",
                        ""identifier"": { ""value"": ""1234567"" },
                        ""title"": ""Lead Architect"",
                        ""url"": ""https://robota.ua/company1/vacancy1234567"",
                        ""hiringOrganization"": { ""name"": ""Tech Corp"" },
                        ""baseSalary"": {
                            ""currency"": ""UAH"",
                            ""value"": { ""minValue"": 50000, ""maxValue"": 80000 }
                        },
                        ""jobLocation"": {
                            ""address"": {
                                ""addressLocality"": ""Київ"",
                                ""addressCountry"": ""Україна""
                            }
                        },
                        ""jobLocationType"": ""TELECOMMUTE"",
                        ""datePosted"": ""2026-03-01"",
                        ""employmentType"": ""FULL_TIME"",
                        ""experienceRequirements"": { ""monthsOfExperience"": 36 },
                        ""occupationalCategory"": ""IT"",
                        ""description"": ""<p>Awesome job</p>""
                    }
                    </script>
                </head>
                <body></body>
            </html>";

        List<RawVacancy> vacancies = _parser.ParseListPage(html);

        Assert.Single(vacancies);
        RawVacancy job = vacancies[0];
        Assert.Equal("1234567", job.Id);
        Assert.Equal("Lead Architect", job.Title);
        Assert.Equal("Tech Corp", job.Company);
        Assert.Equal("50000-80000 UAH", job.Salary);
        Assert.Contains("Київ", job.Location);
        Assert.Contains("Віддалено", job.Location);
        Assert.Equal("Повна зайнятість", job.Employment);
        Assert.Equal("3 роки досвіду", job.Experience);
        Assert.Equal("<p>Awesome job</p>", job.DescriptionHtml);
    }

    [Fact]
    public void ParseJobPage_WithHtmlFallback_ExtractsTitleAndDescription()
    {
        string html = @"
            <html>
                <body>
                    <main>
                        <h1>Fullstack .NET & Angular Developer</h1>
                        <div class=""vacancy-description"">
                            <p>Ми шукаємо сильного розробника в команду Waterfall.</p>
                        </div>
                    </main>
                </body>
            </html>";

        RawVacancy details = _parser.ParseJobPage(html);

        Assert.Equal("Fullstack .NET & Angular Developer", details.Title);
        Assert.NotNull(details.DescriptionHtml);
        Assert.Contains("Waterfall", details.DescriptionHtml);
    }

    [Fact]
    public void ParseJobPage_EmptyHtml_HasNoDescription_SoNoPlaceholderIsSaved()
    {
        string html = "<html><body></body></html>";

        RawVacancy details = _parser.ParseJobPage(html);

        Assert.Null(details.Title);
        Assert.Null(details.DescriptionHtml);
    }

    /// <summary>
    /// Фрагмент справжньої сторінки вакансії robota.ua (14.11.2026, дата — 08.12.2026): без JSON-LD і без &lt;main&gt;;
    /// дата під назвою — «1 день тому», а в підказці до неї — точна дата.
    /// </summary>
    internal const string RealJobPage = """
        <html><head><title>Robota.ua</title></head><body>
        <alliance-jobseeker-vacancy-page><div class="vacancy-page-container"><lib-content>
          <div class="santa-min-w-0">
            <h1 class="santa-typo-h3" data-id="vacancy-title">Junior QA engineer</h1>
            <santa-tooltip class="ng-star-inserted"><div class="tooltip-wrapper">
              <div class="santa-h-full santa-flex"><span class="santa-typo-secondary santa-text-black-500 santa-whitespace-nowrap">1 день тому</span></div>
              <div class="tooltip-bottom tooltip-content"><div class="tooltip-inner"><span class="santa-text-white santa-typo-additional"> 13 листопада 2026 </span></div></div>
            </div></santa-tooltip>
            <span data-id="vacancy-salary-from-to">40 000 — 50 000 ₴</span>
            <span data-id="vacancy-city">Дніпро</span><span data-id="vacancy-address">вул. Володимира Мономаха, 5</span>
            <div class="santa-typo-regular santa-flex"><a href="/company1774349"><span>РАДАБАНК, АБ, АТ</span></a></div>
          </div>
          <div class="full-desc"><div id="description-wrap" class="santa-plain-markup vacancy-content-markup">
            <p><b>Завдання:</b></p><ul><li>Тестування бізнес-вимог</li></ul>
          </div></div>
        </lib-content></div></alliance-jobseeker-vacancy-page>
        </body></html>
        """;

    [Fact]
    public void ParseJobPage_RealMarkup_ReadsDescriptionAndFieldsByDataId()
    {
        RawVacancy details = _parser.ParseJobPage(RealJobPage);

        Assert.Equal("Junior QA engineer", details.Title);
        Assert.Contains("Тестування бізнес-вимог", details.DescriptionHtml);
        Assert.DoesNotContain("1 день тому", details.DescriptionHtml);
        Assert.Equal(("40 000 — 50 000 ₴", "Дніпро", "РАДАБАНК, АБ, АТ"), (details.Salary, details.Location, details.Company));
        Assert.Equal("Дніпро, вул. Володимира Мономаха, 5", details.FullAddress);
        Assert.Equal("13 листопада 2026", details.Posted);

        // Дані сторінки разом зі списком проходять нормалізацію: зарплата з «—» і «₴» стає 40–50 тис. грн
        RawVacancy fromList = new() { Source = JobSource.RobotaUa, Id = "11407352", Url = "https://robota.ua/company1774349/vacancy11407352", Title = "Junior QA engineer" };
        var vacancy = VacancyIngestionService.Normalize(SiteCrawler.WithJobPage(fromList, details), DateTimeOffset.UtcNow).Vacancy!;
        Assert.Equal((40000m, 50000m, "UAH"), (vacancy.SalaryMin, vacancy.SalaryMax, vacancy.Currency));
        // Раніше дати не було взагалі, і всі вакансії robota.ua виглядали щойно опублікованими
        Assert.Equal(new DateTimeOffset(2026, 11, 13, 0, 0, 0, TimeSpan.Zero), vacancy.PublishedAt);
    }

    [Fact]
    public void ParseJobPage_WithoutExactDateTooltip_FallsBackToRelativeDate()
    {
        string page = RealJobPage.Replace(" 13 листопада 2026 ", string.Empty, StringComparison.Ordinal);

        RawVacancy details = _parser.ParseJobPage(page);

        Assert.Equal("1 день тому", details.Posted);
        DateTimeOffset now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(now.AddDays(-1), VacancyIngestionService.ParsePublishedAt(details.Posted, now));
    }

    [Theory]
    [InlineData("<html><head><title>Трохи зачекайте…</title></head><body><h1>robota.ua</h1></body></html>")]
    [InlineData("<html><head><title>Just a moment...</title></head><body><h1>robota.ua</h1></body></html>")]
    [InlineData("<html><head><title>robota.ua</title></head><body><h1>robota.ua</h1><div id=\"challenge-stage\"></div></body></html>")]
    public void ParseJobPage_CloudflareCheck_GivesNoTitleOrDescription(string html)
    {
        RawVacancy details = _parser.ParseJobPage(html);

        // Інакше назва вакансії стала б «robota.ua», а опис — заглушкою
        Assert.Null(details.Title);
        Assert.Null(details.DescriptionHtml);
    }

    /// <summary>Розмітка robota.ua (08.12.2026): під списком — блок «Рекомендовані вакансії» з чужими вакансіями.</summary>
    private static string SearchPage(string results) => $"""
        <html><head><title>Робота токар в Житомирі | robota.ua</title></head><body><main>
          {results}
          <alliance-recommended-vacancy-list><h2>Рекомендовані вакансії</h2>
            <alliance-vacancy-card-desktop><a href="/company14255730/vacancy10603253"><h2>Маркетолог, Таргетолог, SMM</h2></a></alliance-vacancy-card-desktop>
          </alliance-recommended-vacancy-list>
        </main></body></html>
        """;

    [Fact]
    public void ParseListPage_EmptySearch_IgnoresRecommendedVacancies()
    {
        // Живий прогін 08.12.2026: порожній пошук «токар» зберігав рекомендованих маркетологів як знайдене
        string html = SearchPage("""
            <h1>Робота підводний космонавт в Житомирі</h1><span>0 вакансій</span>
            <alliance-jobseeker-vacancies-empty-state><p>За вашим запитом поки немає вакансій</p></alliance-jobseeker-vacancies-empty-state>
            """);

        Assert.Empty(_parser.ParseListPage(html));
    }

    [Fact]
    public void ParseListPage_WithResults_SkipsTheRecommendedBlock()
    {
        string html = SearchPage("""
            <alliance-vacancy-card-desktop><a href="/company1/vacancy11400001"><h2>Токар</h2></a></alliance-vacancy-card-desktop>
            """);

        RawVacancy only = Assert.Single(_parser.ParseListPage(html));
        Assert.Equal(("11400001", "Токар"), (only.Id, only.Title));
    }

    [Fact]
    public void ParseListPage_PageNotFound_HasNoVacancies()
    {
        // Неправильний код міста в адресі: robota.ua показує «Схоже, такої сторінки не існує» з посиланнями на вакансії
        string html = """
            <html><body><alliance-not-found-block>Схоже, такої сторінки не існує :(</alliance-not-found-block>
            <a href="/company2/vacancy11400002"><h2>Будь-яка вакансія</h2></a></body></html>
            """;

        Assert.Empty(_parser.ParseListPage(html));
    }

    [Fact]
    public void BotCheckPage_DoesNotMistakeRealPageForCheck()
    {
        Assert.False(BotCheckPage.Is(Html.Load(RealJobPage).DocumentNode));
    }

    [Fact]
    public void BotCheckPage_RecognizesTitlelessCheckWithMarkerInsideNoscript()
    {
        // Перевірка Work.ua (грудень 2026): без <title>, єдиний challenge-елемент — у <noscript>.
        // Раніше браузер вважав її пройденою, і пошук писав «сайт змінив розмітку»
        const string workUaCheck = """
            <!DOCTYPE html><html lang="uk"><head><meta charset="UTF-8"></head><body>
            <div class="main-content"><noscript><div class="h2"><span id="challenge-error-text">Enable JavaScript and cookies to continue</span></div></noscript>
            <p>Перевірка надійності підключення до сайту.</p></div>
            <script>window._cf_chl_opt = { cType: 'managed' };</script></body></html>
            """;

        Assert.True(BotCheckPage.Is(Html.Load(workUaCheck).DocumentNode));
        Assert.Contains("id=\"challenge-error-text\"", BotCheckPage.PassedScript, StringComparison.Ordinal);
    }
}
