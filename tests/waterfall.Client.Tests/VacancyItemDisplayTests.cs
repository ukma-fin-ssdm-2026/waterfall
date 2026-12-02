using CommunityToolkit.Mvvm.Messaging;
using Waterfall.Client.Models.Vacancies;
using Waterfall.Client.ViewModels;

namespace Waterfall.Client.Tests;

public sealed class VacancyItemDisplayTests
{
    private readonly FakeGateway _gateway = new();
    private readonly StrongReferenceMessenger _messenger = new();

    private VacancyItemViewModel CreateItem(
        string company = "Acme Corp",
        bool isViewed = false,
        DateTimeOffset publishedAt = default,
        DateTimeOffset firstSeenAt = default,
        DateTimeOffset lastSeenAt = default)
    {
        return new VacancyItemViewModel(
            new VacancyDto
            {
                Id = Guid.NewGuid(),
                Title = "Software Engineer",
                Company = company,
                Description = "C#",
                Skills = ["C#"],
                IsViewed = isViewed,
                PublishedAt = publishedAt,
                FirstSeenAt = firstSeenAt,
                LastSeenAt = lastSeenAt
            },
            _gateway,
            _messenger,
            _ => { });
    }

    [Fact]
    public void Company_ReturnsVacancyCompany()
    {
        VacancyItemViewModel item = CreateItem(company: "SoftServe");

        Assert.Equal("SoftServe", item.Company);
    }

    [Theory]
    [InlineData(false, "Позначити як переглянуто")]
    [InlineData(true, "Зняти позначку переглянуто")]
    public void ViewedButtonText_ReflectsIsViewedState(bool isViewed, string expectedText)
    {
        VacancyItemViewModel item = CreateItem(isViewed: isViewed);

        Assert.Equal(expectedText, item.ViewedButtonText);
    }

    [Fact]
    public void DatesDisplay_WhenBothPublishedAndParsedPresent_JoinsWithMiddleDot()
    {
        DateTimeOffset pub = new(2026, 11, 10, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset seen = new(2026, 11, 12, 10, 0, 0, TimeSpan.Zero);
        VacancyItemViewModel item = CreateItem(publishedAt: pub, lastSeenAt: seen);

        Assert.Equal($"{item.PublishedAtDisplay} · {item.ParsedAtDisplay}", item.DatesDisplay);
        Assert.True(item.HasDatesDisplay);
    }

    [Fact]
    public void DatesDisplay_WhenOnlyPublishedPresent_ReturnsPublishedAtDisplay()
    {
        DateTimeOffset pub = new(2026, 11, 10, 10, 0, 0, TimeSpan.Zero);
        VacancyItemViewModel item = CreateItem(publishedAt: pub);

        Assert.Equal(item.PublishedAtDisplay, item.DatesDisplay);
        Assert.True(item.HasDatesDisplay);
    }

    [Fact]
    public void DatesDisplay_WhenOnlyFirstSeenPresent_FallsBackToFirstSeenAndReturnsParsedAtDisplay()
    {
        DateTimeOffset firstSeen = new(2026, 11, 11, 10, 0, 0, TimeSpan.Zero);
        VacancyItemViewModel item = CreateItem(firstSeenAt: firstSeen);

        Assert.Equal(item.ParsedAtDisplay, item.DatesDisplay);
        Assert.True(item.HasDatesDisplay);
    }

    [Fact]
    public void DatesDisplay_WhenNeitherDatePresent_ReturnsEmpty()
    {
        VacancyItemViewModel item = CreateItem();

        Assert.Equal(string.Empty, item.DatesDisplay);
        Assert.False(item.HasDatesDisplay);
    }
}
