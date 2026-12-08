// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: план і стан живого пошуку на сайтах для ШІ-консультанта (issue #62); перевірено: AIConsultantLiveSearchTests, самоперевірка автора (§8)

using Waterfall.Services.Models.Vacancies;

namespace Waterfall.Services.Models.Ai;

/// <summary>
/// Що шукати на сайтах: один пошуковий запит, сайти, сторінки й умови, які сайти вміють застосувати самі.
/// </summary>
/// <param name="Sites">Сайти без повторів (1–4).</param>
/// <param name="Keywords">Пошуковий запит (до 100 символів).</param>
/// <param name="RemoteOnly">Лише віддалена робота.</param>
/// <param name="MinSalaryUsd">Зарплата від, USD (сайти, що підтримують цей фільтр).</param>
/// <param name="CitySlug">Місто латиницею в позначенні адрес сайтів (kyiv, lviv).</param>
/// <param name="Pages">Сторінок списку на кожному сайті (1–2).</param>
public sealed record LiveSearchPlan(
    IReadOnlyList<JobSource> Sites,
    string Keywords,
    bool RemoteOnly,
    int? MinSalaryUsd,
    string? CitySlug,
    int Pages);

/// <summary>Проміжний або підсумковий стан живого пошуку.</summary>
/// <param name="Message">Опис для користувача («Шукаю на Djinni, DOU…»).</param>
/// <param name="Completed">Останній елемент потоку.</param>
/// <param name="Vacancies">Знайдені вакансії; лише в останньому елементі.</param>
public sealed record LiveSearchProgress(
    string Message,
    bool Completed = false,
    IReadOnlyList<VacancyDto>? Vacancies = null);

/// <summary>Відповідь моделі на етапі відбору: номери найкращих кандидатів за спаданням відповідності.</summary>
public sealed class RerankResult
{
    [System.Text.Json.Serialization.JsonPropertyName("picks")]
    public RerankPick[]? Picks { get; set; }
}

/// <summary>Один відібраний кандидат.</summary>
public sealed class RerankPick
{
    /// <summary>Номер кандидата в переліку (з 1).</summary>
    [System.Text.Json.Serialization.JsonPropertyName("index")]
    public int Index { get; set; }

    /// <summary>Чому вакансія підходить (одне речення).</summary>
    [System.Text.Json.Serialization.JsonPropertyName("reason")]
    public string? Reason { get; set; }
}
