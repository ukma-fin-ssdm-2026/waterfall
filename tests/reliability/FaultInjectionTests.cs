// AI: Тести ін'єкції збоїв (Fault Injection) зовнішніх залежностей (Lab 9, Домашнє завдання 2)
// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Net;
using Microsoft.Extensions.Logging;
using Waterfall.Api.Workers;
using Waterfall.Repository.Entities;
using Waterfall.Repository.Interfaces;
using Waterfall.Services;
using Waterfall.Services.Interfaces;
using Waterfall.Services.Models.Vacancies;

namespace Waterfall.Reliability.Tests;

/// <summary>
/// Тести зовнішньої відмови: використання тестового дублера HttpMessageHandler
/// для імітації мережевих збоїв (обрив з'єднання, таймаут, 503 Service Unavailable, перевантаження семафора)
/// та перевірка реакції безпечної відмови (Safe Degradation / Fallback).
/// </summary>
public class FaultInjectionTests
{
    private const string KyivWikipediaJson = """
    {
        "query": {
            "pages": {
                "123": {
                    "index": 1,
                    "title": "Київ",
                    "coordinates": [
                        { "lat": 50.4501, "lon": 30.5234 }
                    ]
                }
            }
        }
    }
    """;

    [Fact]
    public async Task GeoLocationService_WhenPhotonThrowsConnectionRefused_FallsBackToWikipediaGracefully()
    {
        // Arrange - ін'єкція збою: Photon падає з Socket/Connection Refused
        FaultInjectingHttpHandler faultHandler = new(
            photonFault: new HttpRequestException("З'єднання розірвано віддаленим вузлом (Connection refused)."),
            wikiResponse: KyivWikipediaJson);

        using HttpClient httpClient = new(faultHandler);
        FakeGeoCacheRepository cache = new();
        GeoLocationService service = new(cache, httpClient, photonDelay: TimeSpan.Zero);

        // Act
        (double Latitude, double Longitude)? result = await service.GetCoordinatesAsync("Київ, вул. Хрещатик, 1");

        // Assert - система не впала, а безпечно отримала координати із запасного джерела (Wikipedia)
        Assert.NotNull(result);
        Assert.Equal(50.4501, result.Value.Latitude, precision: 4);
        Assert.Equal(30.5234, result.Value.Longitude, precision: 4);

        // Переконуємося, що ін'єкція збою дійсно спрацювала
        Assert.True(faultHandler.PhotonCallsCount > 0, "Запит до Photon мав відбутися перед переходом до fallback.");
        Assert.True(faultHandler.WikiCallsCount > 0, "Запит до Wikipedia повинен був виконатися як fallback.");
    }

    [Fact]
    public async Task GeoLocationService_WhenPhotonTimesOut_FallsBackToWikipediaGracefully()
    {
        // Arrange - ін'єкція збою: Photon перевищує таймаут (TaskCanceledException)
        FaultInjectingHttpHandler faultHandler = new(
            photonFault: new TaskCanceledException("Час очікування відповіді від Photon вичерпано (Timeout)."),
            wikiResponse: KyivWikipediaJson);

        using HttpClient httpClient = new(faultHandler);
        FakeGeoCacheRepository cache = new();
        GeoLocationService service = new(cache, httpClient, photonDelay: TimeSpan.Zero);

        // Act
        (double Latitude, double Longitude)? result = await service.GetCoordinatesAsync("Київ, вул. Хрещатик, 1");

        // Assert
        Assert.NotNull(result);
        Assert.Equal(50.4501, result.Value.Latitude, precision: 4);
        Assert.Equal(30.5234, result.Value.Longitude, precision: 4);
    }

    [Fact]
    public async Task GeoLocationService_WhenAllExternalServicesFail_ReturnsNullSafelyWithoutCrashing()
    {
        // Arrange - ін'єкція тотального збою мережі (і Photon, і Wikipedia недоступні)
        FaultInjectingHttpHandler faultHandler = new(
            photonFault: new HttpRequestException("503 Service Unavailable"),
            wikiFault: new HttpRequestException("DNS resolution failed for uk.wikipedia.org"));

        using HttpClient httpClient = new(faultHandler);
        FakeGeoCacheRepository cache = new();
        GeoLocationService service = new(cache, httpClient, photonDelay: TimeSpan.Zero);

        // Act - не повинно викидати неперехоплений виняток назовні
        (double Latitude, double Longitude)? result = await service.GetCoordinatesAsync("Львів");

        // Assert - безпечна деградація: повертається null
        Assert.Null(result);
    }

    [Fact]
    public async Task SiteCrawler_WhenRobotsTxtConnectionDrops_PausesSiteLogsWarningAndSkipsSubsequentCrawl()
    {
        // Arrange — FIND-01: обрив мережевого з'єднання під час завантаження robots.txt
        RobotsFaultHandler handler = new(failRobots: true);
        StaticHttpClientFactory httpFactory = new(handler);
        RecordingLogger logger = new();
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        StubJobSiteParser site = new();

        SiteCrawler crawler = new(
            site,
            pages: 1,
            requestDelay: TimeSpan.Zero,
            httpClientFactory: httpFactory,
            logger: logger,
            time: clock,
            readJobPages: false,
            followRobotsTxt: true);

        // Act 1 — перший обхід: обрив robots.txt зупиняє обхід, ставить паузу та пише попередження в журнал
        List<RawVacancy> firstAttempt = await crawler.CrawlAsync(CancellationToken.None);

        // Assert 1
        Assert.Empty(firstAttempt);
        Assert.Equal(1, handler.RobotsCalls);
        Assert.Equal(0, handler.ListPageCalls);
        Assert.Contains(logger.Entries, e =>
            e.Level == LogLevel.Warning &&
            e.Message.Contains("robots.txt", StringComparison.OrdinalIgnoreCase));

        // Act 2 — повторний обхід до завершення паузи не робить нових HTTP-запитів
        List<RawVacancy> duringPause = await crawler.CrawlAsync(CancellationToken.None);
        Assert.Empty(duringPause);
        Assert.Equal(1, handler.RobotsCalls);
        Assert.Equal(0, handler.ListPageCalls);

        // Act 3 — після спливу паузи (>1 год) і відновлення сайту обхід успішно відновлюється
        clock.Advance(TimeSpan.FromMinutes(61));
        handler.FailRobots = false;
        List<RawVacancy> afterRecovery = await crawler.CrawlAsync(CancellationToken.None);

        Assert.Single(afterRecovery);
        Assert.Equal(2, handler.RobotsCalls);
        Assert.Equal(1, handler.ListPageCalls);
    }

    /// <summary>
    /// Тестовий дублер HttpMessageHandler, що імітує вибіркове падіння окремих зовнішніх API.
    /// </summary>
    private sealed class FaultInjectingHttpHandler : HttpMessageHandler
    {
        private readonly Exception? _photonFault;
        private readonly Exception? _wikiFault;
        private readonly string? _photonResponse;
        private readonly string? _wikiResponse;

        public int PhotonCallsCount { get; private set; }
        public int WikiCallsCount { get; private set; }

        public FaultInjectingHttpHandler(
            Exception? photonFault = null,
            Exception? wikiFault = null,
            string? photonResponse = null,
            string? wikiResponse = null)
        {
            _photonFault = photonFault;
            _wikiFault = wikiFault;
            _photonResponse = photonResponse;
            _wikiResponse = wikiResponse;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string host = request.RequestUri?.Host ?? string.Empty;

            if (host.Contains("photon"))
            {
                PhotonCallsCount++;
                if (_photonFault != null)
                {
                    throw _photonFault;
                }

                HttpResponseMessage msg = new(HttpStatusCode.OK)
                {
                    Content = new StringContent(_photonResponse ?? "{\"type\":\"FeatureCollection\",\"features\":[]}")
                };
                return Task.FromResult(msg);
            }

            if (host.Contains("wikipedia"))
            {
                WikiCallsCount++;
                if (_wikiFault != null)
                {
                    throw _wikiFault;
                }

                HttpResponseMessage msg = new(HttpStatusCode.OK)
                {
                    Content = new StringContent(_wikiResponse ?? "{\"query\":{\"pages\":{}}}")
                };
                return Task.FromResult(msg);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class FakeGeoCacheRepository : IGeoLocationCacheRepository
    {
        public Task<IReadOnlyList<GeoLocationCacheDB>> GetAllCachedAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<GeoLocationCacheDB>>(new List<GeoLocationCacheDB>());

        public Task<GeoLocationCacheDB?> GetByAddressAsync(string address, CancellationToken ct = default) =>
            Task.FromResult<GeoLocationCacheDB?>(null);

        public Task<GeoLocationCacheDB> SetCoordinatesAsync(string address, double latitude, double longitude, CancellationToken ct = default) =>
            Task.FromResult(new GeoLocationCacheDB { NormalizedAddress = address, Latitude = latitude, Longitude = longitude });

        public Task UpsertRangeAsync(IEnumerable<GeoLocationCacheDB> items, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    private sealed class RobotsFaultHandler(bool failRobots) : HttpMessageHandler
    {
        public bool FailRobots { get; set; } = failRobots;
        public int RobotsCalls { get; private set; }
        public int ListPageCalls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith("/robots.txt", StringComparison.OrdinalIgnoreCase))
            {
                RobotsCalls++;
                if (FailRobots)
                {
                    throw new HttpRequestException("З'єднання розірвано під час читання robots.txt (Connection reset by peer).");
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("User-agent: *\nAllow: /\n")
                });
            }

            ListPageCalls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html><body>ok</body></html>")
            });
        }
    }

    private sealed class StaticHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class StubJobSiteParser : IJobSiteParser
    {
        public string Name => "stub.example.ua";
        public Uri Home => new("https://stub.example.ua");
        public string? ListPageUrl(int page) => page == 1 ? "https://stub.example.ua/jobs?page=1" : null;

        public List<RawVacancy> ParseListPage(string html) =>
        [
            new RawVacancy
            {
                Id = "stub-1",
                Title = "Backend .NET Developer",
                Company = "StubCo",
                Location = "Київ",
                Salary = "$3000",
                Url = "https://stub.example.ua/jobs/stub-1",
                DescriptionHtml = "C# / ASP.NET Core",
                Category = ".NET",
                Source = JobSource.Djinni
            }
        ];

        public RawVacancy ParseJobPage(string html) => throw new NotSupportedException();
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }
}

