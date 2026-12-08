// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: живий пошук на сайтах для ШІ-консультанта поверх пошуку на запит (issue #62); перевірено: SiteSearchLiveVacancySearchTests, самоперевірка автора (§8)
// AI: ранній вихід, коли сайти, що вже закінчили, дали досить вакансій (LiveSearchEnough) (issue #62); перевірено: SiteSearchLiveVacancySearchTests, живий прогін 08.12.2026, самоперевірка автора (§8)
// AI: код міста в адресі окремо для Work.ua і Robota.ua (SiteCitySlugs) (issue #62); перевірено: SiteSearchLiveVacancySearchTests, живий прогін 08.12.2026, самоперевірка автора (§8)
// AI: при тайм-ауті віддає вакансії вже завершених сайтів, а не порожній список (issue #62); перевірено: SiteSearchLiveVacancySearchTests, живий прогін 08.12.2026, самоперевірка автора (§8)

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;
using Waterfall.Services.Configuration;
using Waterfall.Services.Interfaces;
using Waterfall.Services.Models.Ai;
using Waterfall.Services.Models.SiteSearch;
using Waterfall.Services.Models.Vacancies;

namespace Waterfall.Api.Workers;

/// <summary>
/// Живий пошук для ШІ-консультанта через той самий пошук на сайтах, що й панель фільтрів (<see cref="ISiteSearchService"/>):
/// один пакетний запит на обрані сайти, опитування стану й підсумок. Знайдене зберігається в спільну базу.
/// Якщо сайти не встигли за <see cref="AiConsultantOptions.LiveSearchTimeout"/>, консультант відповідає за тим, що є
/// (вакансії сайтів, які вже завершили):
/// пошук не скасовується й доповнить базу для наступних запитів.
/// </summary>
public sealed class SiteSearchLiveVacancySearch : ILiveVacancySearch
{
    /// <summary>Скільки сторінок вакансій Robota.ua читає живий пошук (консультант показує до 5 вакансій).</summary>
    public const int RobotaUaJobPages = 5;

    /// <summary>Як часто перевіряти стан пошуку.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    private readonly ISiteSearchService _siteSearch;
    private readonly IOptions<AiConsultantOptions> _options;
    private readonly TimeProvider _time;
    private readonly TimeSpan _pollInterval;

    public SiteSearchLiveVacancySearch(
        ISiteSearchService siteSearch,
        IOptions<AiConsultantOptions> options,
        TimeProvider? time = null)
        : this(siteSearch, options, time ?? TimeProvider.System, PollInterval)
    {
    }

    /// <summary>Для тестів: власний годинник і інтервал опитування.</summary>
    internal SiteSearchLiveVacancySearch(
        ISiteSearchService siteSearch,
        IOptions<AiConsultantOptions> options,
        TimeProvider time,
        TimeSpan pollInterval)
    {
        _siteSearch = siteSearch;
        _options = options;
        _time = time;
        _pollInterval = pollInterval;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<LiveSearchProgress> SearchAsync(
        Guid userId,
        LiveSearchPlan plan,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);

        // Попередній пошук консультанта міг лишитися дочитувати сайт у фоні: стаємо в чергу, а не відмовляємо
        MultiSiteSearchStart start = _siteSearch.StartBatch(BuildRequest(plan), userId, queueBehindActive: true);
        if (start.Status is null)
        {
            // Наприклад, у користувача вже йде пошук з панелі фільтрів
            yield return new LiveSearchProgress(
                $"Пошук на сайтах зараз недоступний: {start.Rejection ?? "спробуйте пізніше"}",
                Completed: true,
                Vacancies: []);
            yield break;
        }

        Guid batchId = start.Status.Id;
        DateTimeOffset deadline = _time.GetUtcNow() + _options.Value.LiveSearchTimeout;
        string? lastMessage = null;
        MultiSiteSearchStatusDto? status = start.Status;

        while (true)
        {
            if (status is null)
            {
                yield return new LiveSearchProgress("Пошук на сайтах завершився без результату.", Completed: true, Vacancies: []);
                yield break;
            }

            if (status.State is SiteSearchStates.Completed or SiteSearchStates.Failed)
            {
                IReadOnlyList<VacancyDto> found = status.Vacancies ?? [];
                yield return new LiveSearchProgress(DescribeFinished(status, found.Count), Completed: true, Vacancies: found);
                yield break;
            }

            string message = DescribeProgress(status);
            if (message != lastMessage)
            {
                lastMessage = message;
                yield return new LiveSearchProgress(message);
            }

            // Швидкі сайти вже дали досить: не чекаємо повільних, вони доповнять базу у фоні
            int enough = _options.Value.LiveSearchEnough;
            if (enough > 0 && status.Sites.Where(site => site.State == SiteSearchStates.Completed).Sum(site => site.Found) >= enough)
            {
                IReadOnlyList<VacancyDto> ready = await _siteSearch.GetFinishedBatchVacanciesAsync(batchId, userId, ct);
                if (ready.Count >= enough)
                {
                    yield return new LiveSearchProgress(
                        $"Знайдено досить вакансій ({ready.Count}) — решта сайтів доповнить базу у фоні.",
                        Completed: true,
                        Vacancies: ready);
                    yield break;
                }
            }

            if (_time.GetUtcNow() >= deadline)
            {
                // Сайти, що вже закінчили (наприклад, Work.ua за списком), не мають чекати найповільнішого
                // і не мають губитися: беремо їхні вакансії, решта сайтів доповнить базу у фоні
                IReadOnlyList<VacancyDto> finished = await _siteSearch.GetFinishedBatchVacanciesAsync(batchId, userId, ct);
                yield return new LiveSearchProgress(
                    finished.Count > 0
                        ? $"Не всі сайти встигли відповісти — відповідаю за тим, що вже знайдено ({finished.Count})."
                        : "Не всі сайти встигли відповісти — відповідаю за тим, що вже знайдено.",
                    Completed: true,
                    Vacancies: finished);
                yield break;
            }

            await Task.Delay(_pollInterval, _time, ct);
            status = await _siteSearch.GetBatchAsync(batchId, userId, ct);
        }
    }

    /// <summary>
    /// Пакетний запит: на кожен сайт той самий пошуковий запит; умови — лише ті, що сайт уміє застосувати сам.
    /// Work.ua читається лише за списком (секунди замість хвилини на сторінку), Robota.ua так не вміє.
    /// </summary>
    internal static MultiSiteSearchRequest BuildRequest(LiveSearchPlan plan) => new()
    {
        Requests = plan.Sites
            .Distinct()
            .Take(MultiSiteSearchRequest.MaxSites)
            .Select(site => new SiteSearchRequest
            {
                Source = site,
                Keywords = plan.Keywords,
                Remote = plan.RemoteOnly,
                // Зарплата «від» у доларах є лише в Djinni
                SalaryFrom = site == JobSource.Djinni ? plan.MinSalaryUsd : null,
                // DOU чекає назву міста кирилицею, решта сайтів — код з адреси, а Work.ua і Robota.ua пишуть його по-різному
                City = site == JobSource.Dou ? null : SiteCitySlugs.For(site, plan.CitySlug),
                Pages = site == JobSource.Dou ? 1 : Math.Clamp(plan.Pages, 1, SiteSearchRequest.MaxPages),
                ListOnly = site == JobSource.WorkUa,
                // Robota.ua без сторінки вакансії не дає опису, а кожна сторінка — 1–2 с у браузері:
                // читаємо лише найсвіжіші, інакше пошук тягнувся хвилинами й блокував наступний
                MaxJobPages = site == JobSource.RobotaUa ? RobotaUaJobPages : null
            })
            .ToList()
    };

    private static string DescribeProgress(MultiSiteSearchStatusDto status) =>
        "Шукаю на сайтах: " + string.Join(", ", status.Sites.Select(site => $"{SiteName(site.Source)} — {DescribeSite(site)}"));

    private static string DescribeSite(SiteSearchItemStatusDto site) => site.State switch
    {
        SiteSearchStates.Completed => $"готово ({site.Found})",
        SiteSearchStates.Failed => "не відповів",
        SiteSearchStates.Running => site.PagesTotal > 0 ? $"сторінка {Math.Min(site.PagesDone + 1, site.PagesTotal)} з {site.PagesTotal}" : "читаю",
        _ => "у черзі"
    };

    private static string DescribeFinished(MultiSiteSearchStatusDto status, int found) =>
        status.State == SiteSearchStates.Failed
            ? "Сайти не відповіли — відповідаю за тим, що є в базі."
            : $"На сайтах знайдено вакансій: {found}.";

    private static string SiteName(JobSource source) => source switch
    {
        JobSource.Djinni => "Djinni",
        JobSource.Dou => "DOU",
        JobSource.WorkUa => "Work.ua",
        JobSource.RobotaUa => "Robota.ua",
        _ => source.ToString()
    };
}
