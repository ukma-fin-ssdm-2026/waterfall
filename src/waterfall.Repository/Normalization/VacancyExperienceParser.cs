// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Globalization;
using System.Text.RegularExpressions;

namespace Waterfall.Repository.Normalization;

/// <summary>
/// Витягує з тексту вакансії мінімальний необхідний досвід у місяцях. Потрібен як запасний варіант:
/// Djinni віддає точне число місяців, DOU — мітку з фасетної стрічки, а Work.ua та решта описів мають лише
/// текст на кшталт «Досвід роботи від 2 років», «2+ years» чи «без досвіду».
/// </summary>
public static partial class VacancyExperienceParser
{
    /// <summary>
    /// Більший «досвід» в описі майже завжди щось інше: вік компанії, рік заснування, вік кандидата.
    /// </summary>
    public const int MaxPlausibleMonths = 15 * 12;

    // Тайм-аут захищає від зависання регулярного виразу на шкідливому вводі (ReDoS)
    private const int RegexTimeoutMs = 500;

    // «без досвіду», «без жодного досвіду», «без опыту», «no experience», «0 років досвіду», «досвід не обов'язковий», «як з досвідом, так і без».
    // Перед нулем не має бути цифри: інакше «10 років на ринку» читалося б як «без досвіду»
    [GeneratedRegex(
        @"без\s+(?:жодного\s+)?(?:досвіду|опыту)|no\s+(?:prior\s+)?experience|without\s+experience"
        + @"|досвід(?:\s+роботи)?\s+не\s+(?:обов.?язков|потрібен|потрібний)"
        + @"|з\s+досвідом,?\s+(?:так\s+і|і|та|або|чи)\s+без(?!\p{L})"
        + @"|(?<![\d.,])0\s*(?:років|роки|рік|року|years?|yrs?)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: RegexTimeoutMs)]
    private static partial Regex NoExperienceRegex();

    // «1 рік», «2+ роки», «від 3 років», «2-3 роки», «від 1 до 3 років», «0,5+ years», «6 міс. досвіду», «2+ years», «3 years of experience».
    // Перед числом не має бути цифри: «з 1998 року» — це рік, а не 998 років досвіду
    [GeneratedRegex(
        @"(?<![\d.,])(?<num>\d{1,3}(?:[.,]\d)?)(?:\s*(?:[-–—]|до|to)\s*(?<num2>\d{1,3}(?:[.,]\d)?))?\s*\+?\s*(?<unit>років|роки|рік|року|р\.|years|year|yrs|yr|місяців|місяці|місяць|міс|months|month)(?![\p{L}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: RegexTimeoutMs)]
    private static partial Regex ExperienceRegex();

    // В описі число рахується досвідом лише поруч зі словом про досвід чи вимоги: у тому самому реченні
    // або в заголовку рядком вище («Requirements:» / «• 2+ years in Business Analysis»)
    [GeneratedRegex(
        @"досвід|стаж|експертиз|практик|experience|expertise|опыт|вимог|кваліфікац|requirement|qualification",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: RegexTimeoutMs)]
    private static partial Regex ExperienceWordRegex();

    // «вік від 18 років», «віком від 16 років», «громадян 18–24 років», «aged 18+»; межа слова — щоб не «чоловік»
    [GeneratedRegex(
        @"\bвік|\bвіц|громадян|\baged?\b|\bстарш|\bмолодш",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: RegexTimeoutMs)]
    private static partial Regex AgeWordRegex();

    // «до 2 років» безпосередньо перед числом — верхня межа, а не мінімум
    [GeneratedRegex(
        @"(?:^|\s)(?:до|up\s+to)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: RegexTimeoutMs)]
    private static partial Regex UpperBoundBeforeRegex();

    // Початок пункту списку перед числом: маркер і хіба що «від»/«понад»/«at least»
    [GeneratedRegex(
        @"^\s*(?:[-–—•*·▪✓✔➤►]\s*)?(?:від|понад|більше|мінімум|from|at\s+least|min\.?|over|more\s+than)?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: RegexTimeoutMs)]
    private static partial Regex ListItemStartRegex();

    // Вік компанії перед числом: «ми працюємо 7 років», «працює на ринку 17 років», «існуємо 10 років»
    [GeneratedRegex(
        @"\bпрацю(?:є|ємо|ють)\b|\bіснує|\bіснуємо|на\s+ринку|\bwe\s+have\s+been|\bfor\s+over\b|\bfounded",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: RegexTimeoutMs)]
    private static partial Regex CompanyAgeBeforeRegex();

    // …і після числа: «25 років на ринку», «5 років тому», «10 років поспіль», «years on the market»
    // («in business» не беремо: «2+ years in Business Analysis» — це вимога)
    [GeneratedRegex(
        @"^\s*(?:на\s+ринку|тому|поспіль|успішн|історі|ago|on\s+the\s+market|of\s+(?:history|operation|success))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: RegexTimeoutMs)]
    private static partial Regex CompanyAgeAfterRegex();

    private static readonly char[] SentenceEnds = ['.', '!', '?', ';', '\n'];

    private static readonly char[] SentenceEndsWithinLines = ['.', '!', '?', ';'];

    /// <summary>Скільки символів перед числом дивимося щонайбільше: речення з переліком посад буває довгим.</summary>
    private const int ContextBefore = 250;

    private static readonly HashSet<string> YearUnits =
        new(["рік", "роки", "років", "року", "р.", "year", "years", "yr", "yrs"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Мінімальний досвід у місяцях: спершу з поля досвіду, а якщо там нічого — з опису.
    /// null означає «досвід не вказано», а не «досвід не потрібен»: 0 — це саме «без досвіду».
    /// </summary>
    public static int? ParseMonths(string? experience, string? description = null) =>
        FromText(experience) ?? FromDescription(description);

    /// <summary>
    /// Мінімальний досвід із короткого поля досвіду («від 2 років», «без досвіду»), де кожне число — про досвід;
    /// «до N років» (верхня межа) не є мінімумом і дає null.
    /// </summary>
    public static int? FromText(string? text) =>
        FromText(text, NoExperienceRegex(), ExperienceRegex());

    internal static int? FromText(string? text, Regex noExperienceRegex, Regex experienceRegex)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string normalized = text.ToLowerInvariant();
        try
        {
            if (noExperienceRegex.IsMatch(normalized))
            {
                return 0;
            }

            // «до 2 років» описує верхню межу, тож нижньої межі з нього не виводимо
            if (normalized.Contains("до ", StringComparison.Ordinal) && !normalized.Contains("від ", StringComparison.Ordinal))
            {
                return null;
            }

            Match match = experienceRegex.Match(normalized);
            return match.Success ? ToMonths(match) : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    /// <summary>
    /// Мінімальний досвід з опису вакансії. В описі повно чисел із «років», що не про досвід
    /// («вік від 18 років», «25 років на ринку», «з 1998 року»), тож число береться лише тоді,
    /// коли в тому самому реченні йдеться про досвід, поруч немає віку, і значення правдоподібне.
    /// </summary>
    public static int? FromDescription(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string normalized = text.ToLowerInvariant();
        try
        {
            if (NoExperienceRegex().IsMatch(normalized))
            {
                return 0;
            }

            foreach (Match match in ExperienceRegex().Matches(normalized))
            {
                string before = SentenceBefore(normalized, match.Index);
                string after = SentenceAfter(normalized, match.Index + match.Length);

                // Пункт списку, що починається з числа («• 5+ років у менеджменті» під «Що для нас важливо:»),
                // — вимога, хоч би як звався заголовок; інакше потрібне слово про досвід поруч
                int lineStart = normalized.LastIndexOf('\n', Math.Max(0, match.Index - 1)) + 1;
                bool listItem = lineStart <= match.Index && ListItemStartRegex().IsMatch(normalized[lineStart..match.Index]);
                if (!listItem && !ExperienceWordRegex().IsMatch(before) && !ExperienceWordRegex().IsMatch(after))
                {
                    continue;
                }

                // Вік — у кількох словах перед числом («вік кандидата від 30 до 45 років»); шукаємо в усьому
                // реченні, а не у вирізаному хвості, щоб обрізане «чоловіка» не стало словом «віка».
                // Так само вік компанії: «ми працюємо 7 років», «25 років на ринку», «5 років тому»
                bool ageNearby = AgeWordRegex().Matches(before).Any(age => age.Index >= before.Length - 30)
                    || CompanyAgeBeforeRegex().Matches(before).Any(age => age.Index >= before.Length - 25)
                    || CompanyAgeAfterRegex().IsMatch(after);
                if (ageNearby || UpperBoundBeforeRegex().IsMatch(before))
                {
                    continue;
                }

                int months = ToMonths(match);
                if (months <= MaxPlausibleMonths)
                {
                    return months;
                }
            }

            return null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static int ToMonths(Match match)
    {
        decimal number = ParseNumber(match.Groups["num"].Value);
        if (match.Groups["num2"].Success)
        {
            // Діапазон «2-3 роки»: мінімум — менше число, навіть якщо на сайті його перевернули
            number = Math.Min(number, ParseNumber(match.Groups["num2"].Value));
        }

        // «0,5+ years» — півроку, а не 5 років
        string unit = match.Groups["unit"].Value;
        return (int)Math.Round(YearUnits.Contains(unit) ? number * 12 : number, MidpointRounding.AwayFromZero);
    }

    private static decimal ParseNumber(string value) =>
        decimal.Parse(value.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    /// <summary>
    /// Текст перед числом: поточне речення, а якщо це пункт списку — ще й рядок над ним (зазвичай заголовок).
    /// Далі не дивимося: у списку без крапок «досвід» з далекого пункту приписав би досвід будь-якому числу.
    /// </summary>
    private static string SentenceBefore(string text, int end)
    {
        if (end == 0)
        {
            return string.Empty;
        }

        int sentenceStart = text.LastIndexOfAny(SentenceEndsWithinLines, end - 1) + 1;
        int lineStart = text.LastIndexOf('\n', end - 1);
        int previousLineStart = lineStart > 0 ? text.LastIndexOf('\n', lineStart - 1) + 1 : 0;
        int start = Math.Max(Math.Max(sentenceStart, previousLineStart), end - ContextBefore);
        return text[start..end];
    }

    private static string SentenceAfter(string text, int start)
    {
        if (start >= text.Length)
        {
            return string.Empty;
        }

        int end = text.IndexOfAny(SentenceEnds, start);
        end = end < 0 ? text.Length : end;
        return text[start..Math.Min(end, start + 120)];
    }
}
