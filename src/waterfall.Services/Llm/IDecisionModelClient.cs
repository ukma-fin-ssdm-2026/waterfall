// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Services.Llm;

/// <summary>
/// Результат оцінювання одного кандидата моделлю рішень (<c>type: "score"</c>).
/// </summary>
/// <param name="Key">Ключ питання з запиту (наприклад, <c>"c1"</c>).</param>
/// <param name="Score">Очікувана оцінка за шкалою рубрики (0..2).</param>
/// <param name="StrongProbability">Ймовірність найвищого рівня рубрики (<c>"2"</c>).</param>
public sealed record DecisionScoreResult(string Key, double Score, double StrongProbability);

/// <summary>
/// Клієнт OpenRouter Decisions API (наприклад, <c>liquid/d1.3-ultra</c>): повертає калібровані
/// ймовірності в одному прямому проході без генерації вихідних токенів.
/// </summary>
public interface IDecisionModelClient
{
    /// <summary>
    /// Оцінити ймовірність <c>P(search)</c> того, що повідомлення вимагає пошуку чи зміни фільтра.
    /// Повертає <c>null</c>, якщо модель рішень не налаштована або недоступна.
    /// </summary>
    Task<double?> ClassifySearchIntentProbabilityAsync(string state, CancellationToken ct = default);

    /// <summary>
    /// Оцінити список кандидатів за 3-рівневою шкалою (0..2) в одному запиті.
    /// Повертає <c>null</c>, якщо модель рішень не налаштована або недоступна.
    /// </summary>
    Task<IReadOnlyList<DecisionScoreResult>?> ScoreCandidatesAsync(
        string state,
        IReadOnlyList<(string Key, string Instructions)> questions,
        CancellationToken ct = default);
}
