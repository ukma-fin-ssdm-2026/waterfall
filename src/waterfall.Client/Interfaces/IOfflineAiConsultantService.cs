// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Client.Models.Ai;
using Waterfall.Client.Models.Vacancies;

namespace Waterfall.Client.Interfaces;

/// <summary>
/// Прямий клієнтський ШІ-консультант (BYOK) для роботи в офлайн-режимі без Waterfall API сервера.
/// Використовує той самий потік <see cref="AiStreamEvent"/>, що й серверний шлюз.
/// </summary>
public interface IOfflineAiConsultantService
{
    /// <summary>Надсилає повідомлення користувача напряму до налаштованого OpenAI-сумісного LLM із контекстом локальної БД.</summary>
    IAsyncEnumerable<AiStreamEvent> SendMessageAsync(string text, CancellationToken ct = default);

    /// <summary>Аналізує 1–3 передані вакансії напряму через налаштований OpenAI-сумісний LLM.</summary>
    IAsyncEnumerable<AiStreamEvent> AnalyzeVacanciesAsync(IReadOnlyList<VacancyDto> vacancies, CancellationToken ct = default);

    /// <summary>Очищає локальну історію діалогу.</summary>
    void ResetConversation();
}
