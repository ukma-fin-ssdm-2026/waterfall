// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Services.Configuration;

/// <summary>
/// Налаштування ШІ-консультанта (секція <c>AiConsultant</c> у appsettings.json).
/// </summary>
public sealed class AiConsultantOptions
{
    /// <summary>
    /// Ім'я секції конфігурації.
    /// </summary>
    public const string SectionName = "AiConsultant";

    /// <summary>
    /// Скільки останніх повідомлень діалогу передавати LLM як контекст (FR-009).
    /// </summary>
    public int HistoryMessages { get; set; } = 10;

    /// <summary>
    /// Скільки вакансій показувати у відповіді на один запит.
    /// </summary>
    public int MaxVacancies { get; set; } = 5;

    /// <summary>
    /// Ліміт запитів до ШІ на користувача за годину (THR-10, REL-003).
    /// </summary>
    public int MessagesPerHour { get; set; } = 20;

    /// <summary>
    /// Скільки кандидатів максимум збирати з бази й сайтів для відбору моделлю (5–100).
    /// </summary>
    public int CandidateLimit { get; set; } = 40;

    /// <summary>
    /// Якщо після відбору моделлю в базі лишилося менше доречних вакансій, консультант шукає на сайтах
    /// (0 — ніколи не шукати; поріг не більший за MaxVacancies, бо відбір більше не повертає).
    /// </summary>
    public int LiveSearchBelow { get; set; } = 5;

    /// <summary>
    /// Скільки чекати на живий пошук на сайтах; знайдене пізніше однаково потрапить у базу для наступних запитів.
    /// Разом із витягом (~7 с), відбором (~8 с) і відповіддю (~4 с) має вкладатися в 40 с PERF-002 (живий прогін
    /// 08.12.2026: 33–40 с). 20 с вистачає Robota.ua на список (рендериться ~10 с) і кілька сторінок вакансій
    /// з паузою 2 с; за 15 с він встигав 0–1 вакансію.
    /// </summary>
    public TimeSpan LiveSearchTimeout { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Скільки вакансій від сайтів, що вже закінчили, досить, щоб не чекати повільніших (0 — чекати всіх до тайм-ауту).
    /// Work.ua відповідає за секунди, Robota.ua — десятки секунд: без цього швидкий результат чекав би повільний сайт.
    /// </summary>
    public int LiveSearchEnough { get; set; } = 10;
}
