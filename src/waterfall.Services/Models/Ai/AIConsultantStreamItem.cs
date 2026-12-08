// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Services.Models.Ai;

/// <summary>
/// Елемент потоку відповіді ШІ-консультанта (те, що контролер перетворює на SSE-події
/// <c>delta</c> та <c>done</c>).
/// </summary>
public abstract record AIConsultantStreamItem;

/// <summary>
/// Чергова порція тексту відповіді.
/// </summary>
/// <param name="Text">Текст порції (ніколи не порожній).</param>
public sealed record AIConsultantDelta(string Text) : AIConsultantStreamItem;

/// <summary>
/// Відповідь повністю сформована й збережена; містить id повідомлення для події <c>done</c>.
/// </summary>
/// <param name="MessageId">Ідентифікатор збереженого повідомлення асистента.</param>
public sealed record AIConsultantCompleted(long MessageId) : AIConsultantStreamItem;

/// <summary>
/// Що консультант робить зараз (наприклад, шукає на сайтах); контролер віддає це подією <c>status</c>.
/// </summary>
/// <param name="Text">Короткий опис для користувача.</param>
public sealed record AIConsultantStatus(string Text) : AIConsultantStreamItem;

/// <summary>
/// Оновлений перелік вакансій після живого пошуку на сайтах; контролер віддає його подією <c>vacancies</c>.
/// </summary>
public sealed record AIConsultantVacancies(
    IReadOnlyList<Waterfall.Services.Models.Vacancies.VacancyDto> Items,
    bool Exact,
    IReadOnlyList<string> Relaxed,
    string? Disclaimer) : AIConsultantStreamItem;
