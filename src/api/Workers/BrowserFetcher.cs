// AI: отримання сторінок, захищених перевіркою на ботів (Cloudflare), через справжній браузер; перевірено: юніт-тести JobParserServiceTests з підробленим браузером, самоперевірка автора (§8)
// AI: перевірка Cloudflare розпізнається незалежно від мови браузера, сторінка вакансії robota.ua чекає опису (issue #62); перевірено: ручна перевірка robota.ua 14.11.2026, самоперевірка автора (§8)
// AI: один Chrome на машину (%LOCALAPPDATA%\waterfall\chrome) замість копії в кожній теці збірки (issue #62); перевірено: ручний запуск API з пошуком на robota.ua 08.12.2026, самоперевірка автора (§8)
// AI: перемикач WATERFALL_BROWSER_VISIBLE для ручного проходження перевірки Cloudflare, журнал часу етапів сторінки (issue #62); перевірено: живий прогін 08.12.2026, самоперевірка автора (§8)
// AI: окрема черга для кожного сайту замість одного замка на весь браузер: Work.ua і Robota.ua читаються паралельно (issue #62); перевірено: живий прогін 08.12.2026, самоперевірка автора (§8)
// AI: список Robota.ua не чекає 12 с, якщо сайт уже відповів «вакансій немає» чи «сторінки не існує» (issue #62); перевірено: живий прогін 08.12.2026, самоперевірка автора (§8)
// AI: закриття Chromium, що лишився після аварійного завершення API й тримає профіль (issue #62); перевірено: живий прогін 08.12.2026 з примусово зупиненим API, самоперевірка автора (§8)

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using PuppeteerSharp;
namespace Waterfall.Api.Workers;

public interface IBrowserFetcher
{
    Task<string> GetPageAsync(string url, CancellationToken ct = default);
}

[ExcludeFromCodeCoverage] // SonarQube не буде штрафувати за запуск реального процесу браузера
public sealed class BrowserFetcher : IBrowserFetcher, IAsyncDisposable
{
    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";

    private readonly ILogger<BrowserFetcher> _logger;
    private IBrowser? _browser;
    private readonly ConcurrentDictionary<string, IPage> _sessionPages = new(StringComparer.OrdinalIgnoreCase);
    // Хости, де Cloudflare уже пройдено в цій сесії: сюди звертаються вкладки різних сайтів одночасно
    private readonly ConcurrentDictionary<string, bool> _warmedHosts = new(StringComparer.OrdinalIgnoreCase);

    // Кожен сайт має свою вкладку й свою чергу: Work.ua не чекає, поки Robota.ua вичитає свої сторінки
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _hostLocks = new(StringComparer.OrdinalIgnoreCase);

    // Запуск самого браузера — один на всіх
    private readonly SemaphoreSlim _launchLock = new(1, 1);

    public BrowserFetcher(ILogger<BrowserFetcher> logger)
    {
        _logger = logger;
    }

    private async Task<IBrowser> EnsureBrowserAsync(CancellationToken ct)
    {
        if (_browser is { IsClosed: false })
        {
            return _browser;
        }

        await _launchLock.WaitAsync(ct);
        try
        {
            return _browser is { IsClosed: false } ? _browser : await LaunchBrowserAsync();
        }
        finally
        {
            _launchLock.Release();
        }
    }

    private async Task<IBrowser> LaunchBrowserAsync()
    {

        _logger.LogInformation("Ініціалізація Chromium з постійним профілем...");

        // Один Chrome на машину, а не копія (~440 МБ) у кожній теці збірки чи тестів
        var fetcher = new PuppeteerSharp.BrowserFetcher(new BrowserFetcherOptions { Path = SharedBrowserDirectory() });
        PuppeteerSharp.BrowserData.InstalledBrowser installed = await fetcher.DownloadAsync();

        // 1. Папка для збереження сесії, кешу та cookies (не забудьте додати .bot-profile/ у .gitignore)
        string profileDir = Path.Combine(AppContext.BaseDirectory, ".bot-profile");

        string executable = installed.GetExecutablePath();
        LaunchOptions options = new()
        {
            ExecutablePath = executable,
            Headless = false,          // 2. Для першого запуску робимо видимим, щоб зберегти сесію
            UserDataDir = profileDir,  // 3. ОСЬ ГОЛОВНЕ: всі куки та Cloudflare clearance зберігаються сюди
            Args =
            [
                // Прибрали "--headless=new", щоб вікно гарантовано відкрилося на екрані
                // Прибрали "--no-sandbox" заради SonarQube (Security Rating A)
                "--disable-blink-features=AutomationControlled",
                "--disable-dev-shm-usage",
                "--window-size=1920,1080",
                // WATERFALL_BROWSER_VISIBLE=1 — вікно на екрані, щоб пройти перевірку Cloudflare вручну, коли пропуск у профілі сплив
                Environment.GetEnvironmentVariable("WATERFALL_BROWSER_VISIBLE") == "1" ? "--window-position=100,100" : "--window-position=-2000,-2000"
            ],
            IgnoredDefaultArgs = ["--enable-automation"]
        };

        try
        {
            _browser = await Puppeteer.LaunchAsync(options);
        }
        catch (ProcessException ex) when (ex.Message.Contains("already running", StringComparison.OrdinalIgnoreCase))
        {
            // Профіль тримає Chromium, що лишився після аварійного завершення API (процес API вбили, і браузер
            // не закрився). Без цього всі пошуки на Work.ua і Robota.ua мовчки давали б 0
            int closed = CloseLeftoverBrowsers(executable);
            if (closed == 0)
            {
                throw new InvalidOperationException(
                    $"Профіль браузера {profileDir} зайнятий іншим Chromium, і закрити його не вдалося " +
                    "(можливо, його запущено від адміністратора). Закрийте процеси chrome з цим профілем і повторіть пошук.",
                    ex);
            }

            _logger.LogWarning(
                "Профіль браузера {Profile} тримав Chromium, що лишився після аварійного завершення API; закрито процесів: {Count}.",
                profileDir,
                closed);
            _browser = await Puppeteer.LaunchAsync(options);
        }

        return _browser;
    }

    /// <summary>
    /// Закриває процеси Chromium з нашої окремої теки браузера (<see cref="SharedBrowserDirectory"/>). Звичайний
    /// Chrome користувача встановлено деінде, тож його це не зачіпає. Викликається лише тоді, коли профіль уже зайнятий,
    /// тобто цей застосунок власного браузера ще не має; браузер іншого запущеного API з тим самим профілем теж закриється.
    /// </summary>
    private static int CloseLeftoverBrowsers(string executable)
    {
        int closed = 0;
        foreach (System.Diagnostics.Process process in System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable)))
        {
            using (process)
            {
                try
                {
                    if (!string.Equals(process.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(5000);
                    closed++;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // Чужий процес без доступу (запущений від адміністратора) або вже завершився
                }
            }
        }

        return closed;
    }

    /// <summary>
    /// Спільна тека браузера для всіх збірок: %LOCALAPPDATA%\waterfall\chrome (на Linux — ~/.local/share/waterfall/chrome).
    /// Змінна середовища WATERFALL_BROWSER_DIR задає іншу теку, наприклад на диску з вільним місцем.
    /// </summary>
    private static string SharedBrowserDirectory()
    {
        string? configured = Environment.GetEnvironmentVariable("WATERFALL_BROWSER_DIR");
        string directory = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "waterfall", "chrome")
            : configured;
        Directory.CreateDirectory(directory);
        return directory;
    }

    private async Task<IPage> GetOrCreateSessionPageAsync(IBrowser browser, string host)
    {
        if (_sessionPages.TryGetValue(host, out IPage? existing) && !existing.IsClosed)
        {
            return existing;
        }

        _warmedHosts.TryRemove(host, out _);
        IPage page = await browser.NewPageAsync();
        await page.SetViewportAsync(new ViewPortOptions { Width = 1920, Height = 1080 });
        await page.SetUserAgentAsync(BrowserUserAgent);
        await page.EvaluateExpressionOnNewDocumentAsync("Object.defineProperty(navigator, 'webdriver', { get: () => undefined });");
        await page.SetRequestInterceptionAsync(true);
        page.Request += async (_, e) =>
        {
            try
            {
                if (e.Request.ResourceType is ResourceType.Image or ResourceType.Media or ResourceType.Font)
                {
                    await e.Request.AbortAsync();
                }
                else
                {
                    await e.Request.ContinueAsync();
                }
            }
            catch
            {
               
            }
        };

        _sessionPages[host] = page;
        return page;
    }

    public async Task<string> GetPageAsync(string url, CancellationToken ct = default)
    {
        string host = new Uri(url).Host;
        SemaphoreSlim hostLock = _hostLocks.GetOrAdd(host, _ => new SemaphoreSlim(1, 1));
        await hostLock.WaitAsync(ct);
        try
        {
            IBrowser browser = await EnsureBrowserAsync(ct);
            IPage page = await GetOrCreateSessionPageAsync(browser, host);
            bool hadWarmSession = _warmedHosts.ContainsKey(host);

            bool isRobota = host.Contains("robota.ua", StringComparison.OrdinalIgnoreCase);

            // Для SSR-сайтів (Work.ua) після першого проходження Cloudflare завантажуємо наступні сторінки
            // через fetch() прямо у прогрітій сесії браузера (~100-250 мс замість повної навігації).
            if (hadWarmSession && !isRobota)
            {
                string? fastHtml = await TryFastFetchAsync(page, url, ct);
                if (fastHtml is not null)
                {
                    if (_logger.IsEnabled(LogLevel.Debug))
                    {
                        _logger.LogDebug("FastFetch через прогріту сесію: {Url}", url);
                    }

                    return fastHtml;
                }

                _warmedHosts.TryRemove(host, out _);
            }

            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug("Відкриваємо через headless браузер: {Url}", url);
            }

            // Час кожного етапу — у журнал рівня Debug: так видно, що саме гальмує (навігація, Cloudflare чи вміст)
            System.Diagnostics.Stopwatch stage = System.Diagnostics.Stopwatch.StartNew();
            await page.GoToAsync(url, new NavigationOptions
            {
                WaitUntil = [WaitUntilNavigation.DOMContentLoaded],
                Timeout = 35000
            });
            long navigationMs = stage.ElapsedMilliseconds;

            try
            {
                await page.WaitForFunctionAsync(BotCheckPage.PassedScript, new WaitForFunctionOptions { Timeout = 20000 });
            }
            catch (WaitTaskTimeoutException)
            {
                _warmedHosts.TryRemove(host, out _);
                throw new TimeoutException($"Cloudflare не пропустив {url} за 20 секунд.");
            }

            _warmedHosts[host] = true;
            long checkMs = stage.ElapsedMilliseconds - navigationMs;

            bool isRobotaList = isRobota && url.Contains("/zapros", StringComparison.OrdinalIgnoreCase);
            bool isRobotaJobPage = isRobota && url.Contains("/vacancy", StringComparison.OrdinalIgnoreCase);

            if (isRobotaList)
            {
                await page.Mouse.MoveAsync(200, 200);
                await page.Mouse.MoveAsync(400, 500);

                try
                {
                    // Чекаємо карток або явної відповіді «вакансій немає» / «сторінки не існує»: без цього
                    // порожній пошук щоразу вичікував повні 12 секунд (живий прогін 08.12.2026)
                    await page.WaitForFunctionAsync($@"() => {{
                        const links = document.querySelectorAll('main a[href*=""/company""], main a[href*=""/vacancy""]');
                        return links.length > 0 || !!document.querySelector('{RobotaUaParser.EmptyStateTag}, {RobotaUaParser.NotFoundTag}');
                    }}", new WaitForFunctionOptions { Timeout = 12000 });
                }
                catch (WaitTaskTimeoutException)
                {
                    _logger.LogWarning("Robota.ua (список): картки не з'явилися за 12 секунд.");
                }

                await Task.Delay(300, ct);
            }
            else if (isRobotaJobPage)
            {
                try
                {
                    await page.WaitForSelectorAsync("#description-wrap, h1[data-id='vacancy-title']", new WaitForSelectorOptions { Timeout = 12000 });
                }
                catch (WaitTaskTimeoutException)
                {
                    _logger.LogWarning("Robota.ua (вакансія): опис не з'явився за 12 секунд: {Url}", url);
                }

                await Task.Delay(200, ct);
            }

            string content = await page.GetContentAsync();
            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug(
                    "Браузер: {Url} — навігація {Navigation} мс, перевірка Cloudflare {Check} мс, очікування вмісту {Content} мс",
                    url,
                    navigationMs,
                    checkMs,
                    stage.ElapsedMilliseconds - navigationMs - checkMs);
            }

            // Друга лінія: якщо перевірку не розпізнав скрипт у браузері, сторінка перевірки не має піти парсеру
            // як «порожній список» (у лозі це виглядало як «сайт змінив розмітку»)
            if (BotCheckPage.Is(Html.Load(content).DocumentNode))
            {
                _warmedHosts.TryRemove(host, out _);
                throw new TimeoutException($"Cloudflare не пропустив {url}: браузер отримав сторінку перевірки.");
            }

            return content;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Помилка під час завантаження через браузер URL: {Url}", url);
            throw;
        }
        finally
        {
            hostLock.Release();
        }
    }

    private async Task<string?> TryFastFetchAsync(IPage page, string url, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            string? html = await page.EvaluateFunctionAsync<string?>(
                """
                async (targetUrl) => {
                    try {
                        const response = await fetch(targetUrl, {
                            credentials: 'include',
                            headers: { 'Accept': 'text/html,application/xhtml+xml,*/*' }
                        });
                        if (!response.ok) return null;
                        return await response.text();
                    } catch {
                        return null;
                    }
                }
                """,
                url);

            if (string.IsNullOrWhiteSpace(html) || !html.Contains("<html", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (BotCheckPage.Is(Html.Load(html).DocumentNode))
            {
                return null;
            }

            return html;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug(ex, "FastFetch не вдався для {Url}, переходимо на повну навігацію.", url);
            }

            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (IPage page in _sessionPages.Values)
        {
            try
            {
                if (!page.IsClosed)
                {
                    await page.CloseAsync();
                }
            }
            catch
            {
            }
        }
        _sessionPages.Clear();

        if (_browser != null)
        {
            await _browser.CloseAsync();
            await _browser.DisposeAsync();
        }
        _launchLock.Dispose();
        foreach (SemaphoreSlim hostLock in _hostLocks.Values)
        {
            hostLock.Dispose();
        }
    }
}
