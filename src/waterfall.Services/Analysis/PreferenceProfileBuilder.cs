// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Repository.Entities;
using Waterfall.Services.Models.Ai;
using Waterfall.Services.Models.Vacancies;

namespace Waterfall.Services.Analysis;

/// <summary>
/// Будує <see cref="PreferenceProfile"/> зі збережених і (з меншою вагою) переглянутих вакансій
/// (FR-006, FR-010, US-004). Уся статистика — прості частоти й медіани без LLM, тому результат
/// детермінований. Збережені вакансії завжди впливають сильніше за переглянуті.
/// </summary>
public static class PreferenceProfileBuilder
{
    /// <summary>Скільки ключових слів максимум потрапляє в профіль (решта — шум).</summary>
    public const int MaxKeywords = 12;

    /// <summary>У скільки разів тег вакансії важить більше за слово з назви чи опису.</summary>
    public const int TagVoteWeight = 2;

    /// <summary>Вага переглянутої вакансії відносно збереженої (FR-006/US-004).</summary>
    public const double ViewedVacancyWeight = 0.4;

    /// <summary>Побудувати профіль лише зі збережених вакансій.</summary>
    public static PreferenceProfile Build(IEnumerable<VacancyDto> savedVacancies) =>
        Build(savedVacancies, []);

    /// <summary>
    /// Побудувати профіль із збережених і переглянутих вакансій. Перегляд важить
    /// <see cref="ViewedVacancyWeight"/>, щоб поодинокий випадковий перегляд не перебив явні збереження.
    /// </summary>
    public static PreferenceProfile Build(IEnumerable<VacancyDto> savedVacancies, IEnumerable<VacancyDto> viewedVacancies)
    {
        ArgumentNullException.ThrowIfNull(savedVacancies);
        ArgumentNullException.ThrowIfNull(viewedVacancies);

        List<(VacancyDto Vacancy, double Weight)> saved = savedVacancies
            .Where(v => v is not null)
            .Select(v => (v, 1.0))
            .ToList();
        List<(VacancyDto Vacancy, double Weight)> viewed = viewedVacancies
            .Where(v => v is not null)
            .Select(v => (v, ViewedVacancyWeight))
            .ToList();

        if (saved.Count == 0 && viewed.Count == 0)
        {
            return PreferenceProfile.Empty;
        }

        List<(VacancyDto Vacancy, double Weight)> all = [.. saved, .. viewed];

        return new PreferenceProfile
        {
            BasisCount = saved.Count + viewed.Count,
            CategoryWeights = BuildCategoryWeights(all),
            WorkFormatWeights = BuildWorkFormatWeights(all),
            MedianExperienceMonths = Median(
                (saved.Count > 0 ? saved : viewed)
                    .Where(item => item.Vacancy.ExperienceMonths is not null)
                    .Select(item => item.Vacancy.ExperienceMonths!.Value)
                    .ToList()),
            Salary = BuildSalary(all),
            KeywordWeights = BuildKeywordWeights(all)
        };
    }

    /// <summary>
    /// Частота широких категорій: вагова частка вакансій із категорією.
    /// Вакансії без категорії не збільшують знаменник, інакше частота штучно занижувалася б.
    /// </summary>
    private static IReadOnlyDictionary<string, double> BuildCategoryWeights(
        IReadOnlyList<(VacancyDto Vacancy, double Weight)> items)
    {
        List<(string Group, double Weight)> groups = items
            .Where(item => !string.IsNullOrWhiteSpace(item.Vacancy.CategoryGroup))
            .Select(item => (item.Vacancy.CategoryGroup!, item.Weight))
            .ToList();

        if (groups.Count == 0)
        {
            return new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        }

        double total = groups.Sum(item => item.Weight);
        Dictionary<string, double> weights = new(StringComparer.OrdinalIgnoreCase);
        foreach (IGrouping<string, (string Group, double Weight)> group in
                 groups.GroupBy(item => item.Group, item => item, StringComparer.OrdinalIgnoreCase))
        {
            weights[group.Key] = group.Sum(item => item.Weight) / total;
        }

        return weights
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Частота форматів роботи: вагова частка вакансій, де формат дозволений.
    /// Вакансія з кількома форматами додає голос кожному з них (сума ваг може перевищувати 1).
    /// </summary>
    private static IReadOnlyDictionary<WorkFormat, double> BuildWorkFormatWeights(
        IReadOnlyList<(VacancyDto Vacancy, double Weight)> items)
    {
        List<(VacancyDto Vacancy, double Weight)> withFormat = items
            .Where(item => item.Vacancy.WorkFormat != WorkFormat.None)
            .ToList();

        if (withFormat.Count == 0)
        {
            return new Dictionary<WorkFormat, double>();
        }

        double total = withFormat.Sum(item => item.Weight);
        Dictionary<WorkFormat, double> weights = [];
        foreach (WorkFormat format in new[] { WorkFormat.Remote, WorkFormat.Hybrid, WorkFormat.Office })
        {
            double weight = withFormat
                .Where(item => item.Vacancy.WorkFormat.HasFlag(format))
                .Sum(item => item.Weight);
            if (weight > 0)
            {
                weights[format] = weight / total;
            }
        }

        return weights;
    }

    /// <summary>
    /// Медіана досвіду: непарна кількість — середній елемент, парна — середнє двох середніх,
    /// округлене до цілого (детерміновано, без залежності від порядку вакансій).
    /// </summary>
    private static int? Median(IReadOnlyList<int> values)
    {
        if (values.Count == 0)
        {
            return null;
        }

        int[] sorted = values.OrderBy(value => value).ToArray();
        int middle = sorted.Length / 2;

        if (sorted.Length % 2 == 1)
        {
            return sorted[middle];
        }

        return (int)Math.Round((sorted[middle - 1] + sorted[middle]) / 2.0, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Типовий діапазон зарплати: беремо найпоширенішу (за вагою) валюту серед вакансій із зарплатою,
    /// а вакансії в інших валютах ігноруємо (курси не вигадуємо). Межі — медіани мінімумів і максимумів.
    /// </summary>
    private static SalaryPreference? BuildSalary(IReadOnlyList<(VacancyDto Vacancy, double Weight)> items)
    {
        List<(VacancyDto Vacancy, double Weight)> withSalary = items
            .Where(item => !string.IsNullOrWhiteSpace(item.Vacancy.Currency)
                && (item.Vacancy.SalaryMin is not null || item.Vacancy.SalaryMax is not null))
            .ToList();

        if (withSalary.Count == 0)
        {
            return null;
        }

        string chosen = withSalary
            .GroupBy(item => item.Vacancy.Currency.Trim().ToUpperInvariant(), StringComparer.Ordinal)
            .OrderByDescending(group => group.Sum(item => item.Weight))
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .First().Key;

        List<VacancyDto> group = withSalary
            .Where(item => string.Equals(item.Vacancy.Currency.Trim(), chosen, StringComparison.OrdinalIgnoreCase))
            .Select(item => item.Vacancy)
            .ToList();

        decimal? min = MedianDecimal(group
            .Where(v => v.SalaryMin is not null)
            .Select(v => v.SalaryMin!.Value)
            .ToList());

        decimal? max = MedianDecimal(group
            .Where(v => v.SalaryMax is not null)
            .Select(v => v.SalaryMax!.Value)
            .ToList());

        if (min is null && max is null)
        {
            return null;
        }

        // Вакансія з однією межею дає оцінку «точкою», а не половиною діапазону
        min ??= max;
        max ??= min;

        if (min > max)
        {
            (min, max) = (max, min);
        }

        return new SalaryPreference(chosen, min, max);
    }

    private static decimal? MedianDecimal(IReadOnlyList<decimal> values)
    {
        if (values.Count == 0)
        {
            return null;
        }

        decimal[] sorted = values.OrderBy(value => value).ToArray();
        int middle = sorted.Length / 2;

        if (sorted.Length % 2 == 1)
        {
            return sorted[middle];
        }

        return Math.Round((sorted[middle - 1] + sorted[middle]) / 2m, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Ваги ключових слів: нормована вагова частота токена в назвах, описах і тегах
    /// (тег важить <see cref="TagVoteWeight"/> голосів). Беремо топ <see cref="MaxKeywords"/>
    /// за вагою, за рівної ваги — за алфавітом (детермінований порядок).
    /// </summary>
    private static IReadOnlyDictionary<string, double> BuildKeywordWeights(
        IReadOnlyList<(VacancyDto Vacancy, double Weight)> items)
    {
        Dictionary<string, double> counts = new(StringComparer.Ordinal);

        foreach ((VacancyDto vacancy, double weight) in items)
        {
            foreach (string token in VacancyTextTokenizer.Tokenize(vacancy.Title))
            {
                counts[token] = counts.GetValueOrDefault(token) + weight;
            }

            foreach (string token in VacancyTextTokenizer.Tokenize(vacancy.Description))
            {
                counts[token] = counts.GetValueOrDefault(token) + weight;
            }

            foreach (string skill in vacancy.Skills)
            {
                foreach (string token in VacancyTextTokenizer.Tokenize(skill))
                {
                    counts[token] = counts.GetValueOrDefault(token) + TagVoteWeight * weight;
                }
            }
        }

        if (counts.Count == 0)
        {
            return new Dictionary<string, double>(StringComparer.Ordinal);
        }

        double total = items.Sum(item => item.Weight);

        return counts
            .Select(pair => (Token: pair.Key, Weight: Math.Clamp(pair.Value / total, 0, 1)))
            .OrderByDescending(pair => pair.Weight)
            .ThenBy(pair => pair.Token, StringComparer.Ordinal)
            .Take(MaxKeywords)
            .ToDictionary(pair => pair.Token, pair => pair.Weight, StringComparer.Ordinal);
    }
}
