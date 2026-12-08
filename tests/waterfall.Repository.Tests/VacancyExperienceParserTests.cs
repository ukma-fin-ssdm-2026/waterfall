// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Text.RegularExpressions;
using Waterfall.Repository.Normalization;

namespace Waterfall.Repository.Tests;

/// <summary>
/// Тести запасного розбору досвіду з тексту: українські відмінки й множина, діапазони, місяці, англійські варіанти.
/// </summary>
public sealed class VacancyExperienceParserTests
{
    [Theory]
    [InlineData("1 рік досвіду", 12)]
    [InlineData("2 роки досвіду", 24)]
    [InlineData("5 років досвіду", 60)]
    [InlineData("від 2 років", 24)]
    [InlineData("від 1 року", 12)]
    [InlineData("2+ роки", 24)]
    [InlineData("5+ років", 60)]
    [InlineData("3-5 років", 36)]
    [InlineData("3–5 років", 36)]           // типографське тире
    [InlineData("Досвід роботи від 1 року.", 12)]
    [InlineData("6 міс. досвіду", 6)]
    [InlineData("10 місяців досвіду", 10)]
    [InlineData("2+ years", 24)]
    [InlineData("3 years of experience", 36)]
    [InlineData("1 year", 12)]
    [InlineData("без досвіду", 0)]
    [InlineData("Без досвіду", 0)]
    [InlineData("без жодного досвіду", 0)]
    [InlineData("no experience", 0)]
    [InlineData("0 років досвіду", 0)]
    public void FromText_ReadsMinimumExperience(string text, int expectedMonths)
    {
        Assert.Equal(expectedMonths, VacancyExperienceParser.FromText(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("не вказано")]
    [InlineData("до 2 років")]              // верхня межа — не мінімум
    [InlineData("Junior or Middle")]
    public void FromText_WithoutMinimum_ReturnsNull(string? text)
    {
        Assert.Null(VacancyExperienceParser.FromText(text));
    }

    [Fact]
    public void ParseMonths_PrefersExperienceFieldOverDescription()
    {
        Assert.Equal(12, VacancyExperienceParser.ParseMonths("1 рік досвіду", "Потрібно 5 років досвіду роботи з C#."));
    }

    [Fact]
    public void ParseMonths_FallsBackToDescription()
    {
        Assert.Equal(60, VacancyExperienceParser.ParseMonths("Не вказано", "Потрібно 5 років досвіду роботи з C#."));
    }

    [Fact]
    public void ParseMonths_WithoutAnySignal_ReturnsNull()
    {
        Assert.Null(VacancyExperienceParser.ParseMonths(null, "Цікавий проєкт у продуктовій команді."));
    }

    [Theory]
    [InlineData("від 1 до 3 років", 12)]
    [InlineData("1-3 роки", 12)]
    public void FromText_RangeWithUpperBound_TakesTheLowerOne(string text, int expectedMonths)
    {
        Assert.Equal(expectedMonths, VacancyExperienceParser.FromText(text));
    }

    [Fact]
    public void FromText_HandlesLongRepetitiveDescriptionWithoutTimeout()
    {
        string longText = string.Concat(Enumerable.Repeat("Без обмежень, без зайвих дзвінків, 0 прихованих умов. ", 400))
            + "Досвід роботи від 2 років.";
        Assert.Equal(24, VacancyExperienceParser.FromText(longText));
    }

    [Fact]
    public void FromText_WhenRegexTimesOut_ReturnsNull()
    {
        Regex backtrackingRegex = new(@"(a+)+$", RegexOptions.None, TimeSpan.FromMilliseconds(1));
        string adversarialInput = new string('a', 40) + "!";
        Assert.Null(VacancyExperienceParser.FromText(adversarialInput, backtrackingRegex, backtrackingRegex));
    }

    // Описи з бази, з яких раніше виходив хибний досвід (вік, вік компанії, рік заснування)
    [Theory]
    [InlineData("Наші очікування: Вік від 18 років; Досвід роботи не обов'язковий.", 0)]
    [InlineData("Вимоги: Вік кандидата від 30 до 45 років. Досвід роботи водієм від 2 років.", 24)]
    [InlineData("Шукаємо чоловіка з досвідом роботи від 2 років на складі.", 24)]
    [InlineData("Вже 32 роки «Південний» є надійним банком. Досвід роботи з DWH від 5 років.", 60)]
    [InlineData("Досвід у рекрутингу від 1 до 2 років.", 12)]
    [InlineData("Engineering company with over 22 years of experience in delivery.", null)]
    [InlineData("AUTOBAZA — це понад 25 років на ринку і 10 магазинів.", null)]
    [InlineData("Компанія з 1998 року допомагає бізнесу. Шукаємо бухгалтера.", null)]
    [InlineData("Кого ми шукаємо? Тобі вже є 18 років. Любиш спілкуватися з людьми.", null)]
    [InlineData("Працюємо понад 10 років. Навчимо всього.", null)]
    [InlineData("Досвід роботи — бажано до 2 років, головне мотивація.", null)]
    // Друга хвиля, з чистки бази (грудень 2026)
    [InlineData("Requirements:\n• 2+ years in Business, Data or Product Analysis", 24)]         // вимога під заголовком
    [InlineData("Яка кваліфікація та досвід необхідні\n2–4+ роки у B2B/B2C продажах", 24)]
    [InlineData("Який профбагаж потрібен?\n4+ років експертизи в роботі з Big Data", 48)]
    [InlineData("Досвід у ролі Head of PMO, PMO Lead, Senior Project Manager, Technical Project Manager, Delivery Manager, Portfolio Manager або на суміжній управлінській позиції від 2 років.", 24)]
    [InlineData("Розглянемо кандидатів як з досвідом, так і без. 200 грн/год", 0)]
    [InlineData("Графік роботи: Пн—Пт, 9:00–18:00;\nВипробувальний термін — 2 місяці;", null)]
    [InlineData("Досвід роботи з касою\nГрафік 2/2\nКомпанія працює 10 років", null)] // «досвід» за два рядки — не про це число
    [InlineData("Вимоги:\nВік від 18 до 40 років\nПунктуальність", null)]
    [InlineData("Що для нас важливо:\n• 5+ років у продуктовому менеджменті", 60)]                // заголовок без «досвіду»
    [InlineData("What makes you a gr8 fit:\nMust-have\n3+ years in L2 technical support", 36)]
    [InlineData("Чому ми:\n• 10 років на ринку\n• Офіс у центрі", null)]                           // пункт списку, але про компанію
    [InlineData("Досвід роботи у компанії: ми працюємо 7 років і маємо досвід у 40 країнах.", null)]
    [InlineData("Досвід роботи з людьми. Компанію засновано 5 років тому.", null)]
    [InlineData("Requirements:\n— 0,5+ years of experience in technical support", 6)]                 // старий розбір давав 60
    [InlineData("Що для нас важливо\n— від 0.5 років досвіду в продуктовій аналітиці", 6)]
    [InlineData("Досвід роботи від 1,5 року.", 18)]
    [InlineData("Викуп авто. Стань власником авто через 1.5 роки роботи.", null)]
    public void FromDescription_CountsOnlyNumbersAboutExperience(string description, int? expectedMonths)
    {
        Assert.Equal(expectedMonths, VacancyExperienceParser.FromDescription(description));
    }

    [Fact]
    public void ParseMonths_DescriptionWithCompanyAgeOnly_ReturnsNull()
    {
        Assert.Null(VacancyExperienceParser.ParseMonths(null, "Компанія працює на ринку 17 років і представлена у 40 країнах."));
    }
}
