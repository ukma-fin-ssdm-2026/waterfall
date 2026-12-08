// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: живий пошук на сайтах для ШІ-консультанта (issue #62); перевірено: AIConsultantLiveSearchTests, самоперевірка автора (§8)

using Waterfall.Services.Models.Ai;

namespace Waterfall.Services.Interfaces;

/// <summary>
/// Живий пошук вакансій на сайтах (DOU, Djinni, Work.ua, Robota.ua) для ШІ-консультанта, коли в базі замало збігів.
/// Реалізація живе в шарі API поверх пошуку на сайтах (SiteSearchService): знайдене зберігається в спільну базу,
/// тож наступні запити знаходять його вже без сайтів.
/// </summary>
public interface ILiveVacancySearch
{
    /// <summary>
    /// Запускає пошук і віддає проміжні стани для користувача; останній елемент має <see cref="LiveSearchProgress.Completed"/> = true
    /// і знайдені вакансії (можливо, порожній перелік, якщо сайти не відповіли чи час вичерпано).
    /// </summary>
    IAsyncEnumerable<LiveSearchProgress> SearchAsync(Guid userId, LiveSearchPlan plan, CancellationToken ct = default);
}
