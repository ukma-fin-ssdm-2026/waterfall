// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: тести всіх гілок SalaryText/SourceText, CompanyLine, StatusText (Lab 06); перевірено: dotnet test, звіт покриття.

using System.Net;
using System.Text;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Data.Sqlite;
using Waterfall.Client.Entities;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.SavedVacancies;
using Waterfall.Client.Models.Vacancies;
using Waterfall.Client.Services;
using Waterfall.Client.ViewModels;

namespace Waterfall.Client.Tests;

public class VacancyItemViewModelTests
{
    private readonly FakeGateway _gateway = new();
    private readonly List<string> _errors = [];
    private readonly List<VacancySaveChangedMessage> _sent = [];
    private readonly StrongReferenceMessenger _messenger = new();

    public VacancyItemViewModelTests()
    {
        _messenger.Register<VacancySaveChangedMessage>(this, (_, m) => _sent.Add(m));
    }

    private VacancyItemViewModel Item(
        bool isSaved = false, decimal? min = null, decimal? max = null,
        JobSource source = JobSource.Unknown, bool isActive = true,
        string company = "Genesis", string location = "", string title = "Senior .NET") =>
        new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            IsSaved = isSaved,
            SalaryMin = min,
            SalaryMax = max,
            Currency = "USD",
            Source = source,
            IsActive = isActive,
            Company = company,
            Location = location,
            Title = title,
            Description = "Опис",
            Skills = ["C#", "Kafka"]
        }, _gateway, _messenger, _errors.Add);

    [Theory]
    [InlineData(4000, 5500, "4\u00A0000–5\u00A0500 USD")]
    [InlineData(4000, 4000, "4\u00A0000 USD")]
    [InlineData(4000, null, "від 4\u00A0000 USD")]
    [InlineData(null, 5500, "до 5\u00A0500 USD")]
    [InlineData(null, null, null)]
    public void SalaryText_CoversAllRangeShapes(int? min, int? max, string? expected)
    {
        VacancyItemViewModel item = Item(min: (decimal?)min, max: (decimal?)max);

        Assert.Equal(expected, item.SalaryText);
        Assert.Equal(expected is not null, item.HasSalary);
    }

    [Theory]
    [InlineData(JobSource.WorkUa, "Work.ua")]
    [InlineData(JobSource.RobotaUa, "Robota.ua")]
    [InlineData(JobSource.Djinni, "Djinni")]
    [InlineData(JobSource.Dou, "DOU")]
    [InlineData(JobSource.Unknown, null)]
    public void SourceText_MapsEverySource(JobSource source, string? expected)
    {
        Assert.Equal(expected, Item(source: source).SourceText);
    }

    [Theory]
    [InlineData("", "Genesis")]
    [InlineData("   ", "Genesis")]
    [InlineData("Київ", "Genesis · Київ")]
    public void CompanyLine_HandlesMissingLocation(string location, string expected)
    {
        Assert.Equal(expected, Item(location: location).CompanyLine);
    }

    [Theory]
    [InlineData(true, "Активна")]
    [InlineData(false, "Архівна")]
    public void StatusText_ReflectsActivity(bool isActive, string expected)
    {
        VacancyItemViewModel item = Item(isActive: isActive);

        Assert.Equal(expected, item.StatusText);
        Assert.Equal(isActive, item.IsActive);
    }

    [Theory]
    [InlineData(false, "save", true)]
    [InlineData(true, "unsave", false)]
    public async Task Toggle_CallsServerAndFlipsState(bool initiallySaved, string expectedAction, bool expectedSaved)
    {
        VacancyItemViewModel item = Item(isSaved: initiallySaved);

        await item.ToggleSaveCommand.ExecuteAsync(null);

        Assert.Equal((expectedAction, item.Id), Assert.Single(_gateway.ToggleCalls));
        Assert.Equal(expectedSaved, item.IsSaved);
        Assert.Equal(expectedSaved ? "★ Збережено" : "☆ Зберегти", item.SaveButtonText);
        Assert.Equal(new VacancySaveChangedMessage(item.Id, expectedSaved), Assert.Single(_sent));
    }

    [Theory]
    [InlineData(false, HttpStatusCode.Conflict, true)]
    [InlineData(true, HttpStatusCode.NotFound, false)]
    public async Task Toggle_ServerAlreadyInTargetState_SyncsWithoutError(bool initiallySaved, HttpStatusCode status, bool expectedSaved)
    {
        VacancyItemViewModel item = Item(isSaved: initiallySaved);
        _gateway.ToggleError = new ApiException(status, null, "already");

        await item.ToggleSaveCommand.ExecuteAsync(null);

        Assert.Equal(expectedSaved, item.IsSaved);
        Assert.Empty(_errors);
        Assert.Equal(new VacancySaveChangedMessage(item.Id, expectedSaved), Assert.Single(_sent));
    }

    [Fact]
    public async Task Toggle_RealFailure_KeepsStateAndReportsMessage()
    {
        VacancyItemViewModel item = Item(isSaved: false);
        _gateway.ToggleError = new ApiException(HttpStatusCode.NotFound, null, "Вакансію не знайдено.");

        await item.ToggleSaveCommand.ExecuteAsync(null);

        Assert.False(item.IsSaved);
        Assert.Equal(["Вакансію не знайдено."], _errors);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task OpenSource_WithValidUrl_CallsLauncher()
    {
        FakeUrlLauncher launcher = new();
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Senior .NET",
            Description = "Опис",
            Company = "Tech",
            SourceUrl = "https://djinni.co/jobs/720001-senior-net-developer/"
        }, _gateway, _messenger, _errors.Add, launcher);

        await item.OpenSourceCommand.ExecuteAsync(null);

        Assert.Equal(new Uri("https://djinni.co/jobs/720001-senior-net-developer/"), launcher.LaunchedUri);
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task OpenSource_WhenLauncherFails_ReportsError()
    {
        FakeUrlLauncher launcher = new() { ReturnResult = false };
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Senior .NET",
            Description = "Опис",
            Company = "Tech",
            SourceUrl = "https://djinni.co/jobs/720001-senior-net-developer/"
        }, _gateway, _messenger, _errors.Add, launcher);

        await item.OpenSourceCommand.ExecuteAsync(null);

        Assert.Equal(["Не вдалося відкрити посилання у браузері."], _errors);
    }

    [Fact]
    public async Task OpenSource_WhenNoUrl_DoesNotCallLauncher()
    {
        FakeUrlLauncher launcher = new();
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Senior .NET",
            Description = "Опис",
            Company = "Tech",
            SourceUrl = ""
        }, _gateway, _messenger, _errors.Add, launcher);

        await item.OpenSourceCommand.ExecuteAsync(null);

        Assert.Null(launcher.LaunchedUri);
        Assert.Empty(_errors);
    }

    [Fact]
    public void AddressDisplay_PrefersFullAddressOverLocation()
    {
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend Dev",
            Description = "Desc",
            Location = "Київ",
            FullAddress = "вул. Володимирська, 10, Київ"
        }, _gateway, _messenger, _errors.Add);

        Assert.Equal("вул. Володимирська, 10, Київ", item.AddressDisplay);
        Assert.True(item.HasAddress);
    }

    [Fact]
    public void AddressDisplay_FallsBackToLocation_WhenFullAddressEmpty()
    {
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend Dev",
            Description = "Desc",
            Location = "Дніпро",
            FullAddress = null
        }, _gateway, _messenger, _errors.Add);

        Assert.Equal("Дніпро", item.AddressDisplay);
        Assert.False(item.HasFullAddress);
        Assert.True(item.HasAddress);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Не вказано")]
    public void AddressDisplay_HidesRow_WhenLocationMissingOrPlaceholderAndFullAddressEmpty(string location)
    {
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend Dev",
            Description = "Desc",
            Location = location,
            FullAddress = null
        }, _gateway, _messenger, _errors.Add);

        Assert.Equal(string.Empty, item.AddressDisplay);
        Assert.False(item.HasFullAddress);
        Assert.False(item.HasAddress);
    }

    [Theory]
    [InlineData(1.5, "1.5 км від вас")]
    [InlineData(0.8, "800 м від вас")]
    [InlineData(null, "Не вдалося розрахувати")]
    public async Task RefreshDistance_FormatsDistanceCorrectly(double? km, string? expectedText)
    {
        FakeDistanceService service = new() { DistanceToReturn = km };
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend Dev",
            Description = "Desc",
            Location = "Київ",
            FullAddress = "вул. Мечникова, 2"
        }, _gateway, _messenger, _errors.Add, distanceService: service);

        await item.RefreshDistanceAsync();

        Assert.Equal(expectedText, item.DistanceText);
        Assert.Equal(expectedText is not null, item.HasDistanceText);
    }

    [Fact]
    public async Task ToggleViewedCommand_MarksAndUnmarksAndPersistsViaGateway()
    {
        Guid id = Guid.NewGuid();
        List<VacancyViewedMessage> messages = [];
        _messenger.Register<VacancyViewedMessage>(this, (_, m) => messages.Add(m));

        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = id,
            Title = "Backend Dev",
            Description = "Desc",
            IsViewed = false
        }, _gateway, _messenger, _errors.Add);

        Assert.False(item.IsViewed);

        await item.ToggleViewedCommand.ExecuteAsync(null);
        Assert.True(item.IsViewed);
        Assert.Contains(id, _gateway.RecordedVacancyViews);

        await item.ToggleViewedCommand.ExecuteAsync(null);
        Assert.False(item.IsViewed);
        Assert.Contains(id, _gateway.UnmarkedVacancyViews);

        Assert.Equal([new VacancyViewedMessage(id, true, Explicit: true), new VacancyViewedMessage(id, false, Explicit: true)], messages);
    }

    [Fact]
    public async Task NonJobSeeker_CanMarkViewedFalse_DoesNotRecordViewOrMarkViewed()
    {
        Guid id = Guid.NewGuid();
        List<VacancyViewedMessage> messages = [];
        _messenger.Register<VacancyViewedMessage>(this, (_, m) => messages.Add(m));
        FakeUrlLauncher launcher = new();

        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = id,
            Title = "Backend Dev",
            Description = "Desc",
            SourceUrl = "https://djinni.co/jobs/123",
            IsViewed = true
        }, _gateway, _messenger, _errors.Add, launcher, canMarkViewed: false);

        Assert.False(item.CanMarkViewed);
        Assert.False(item.IsViewed);

        await item.ToggleViewedCommand.ExecuteAsync(null);
        item.ToggleDetailsCommand.Execute(null);
        await item.OpenSourceCommand.ExecuteAsync(null);

        Assert.False(item.IsViewed);
        Assert.Empty(_gateway.RecordedVacancyViews);
        Assert.Empty(_gateway.UnmarkedVacancyViews);
        Assert.Empty(messages);
    }

    [Fact]
    public void DatesDisplay_FormatsPublishedAndParsedDates()
    {
        DateTimeOffset published = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset parsed = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);

        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend Dev",
            Description = "Desc",
            PublishedAt = published,
            LastSeenAt = parsed
        }, _gateway, _messenger, _errors.Add);

        Assert.True(item.HasDatesDisplay);
        Assert.Equal($"Опубл. {published.ToLocalTime():dd.MM.yyyy}", item.PublishedAtDisplay);
        Assert.Equal($"Спаршено {parsed.ToLocalTime():dd.MM.yyyy}", item.ParsedAtDisplay);
        Assert.Equal($"{item.PublishedAtDisplay} · {item.ParsedAtDisplay}", item.DatesDisplay);
    }

    [Fact]
    public async Task RefreshDistance_SetsNoInternetText_WhenNetworkThrows()
    {
        FakeDistanceService service = new() { ThrowNetworkError = true };
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend Dev",
            Description = "Desc",
            Location = "Київ",
            FullAddress = "вул. Мечникова, 2"
        }, _gateway, _messenger, _errors.Add, distanceService: service);

        await item.RefreshDistanceAsync();

        Assert.Equal("Немає інтернету", item.DistanceText);
        Assert.True(item.HasDistanceText);
    }

    [Fact]
    public async Task RefreshDistance_SetsNull_ForRemoteVacancies()
    {
        FakeDistanceService service = new() { DistanceToReturn = 5.0 };
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend Dev",
            Description = "Desc",
            Location = "Remote",
            FullAddress = "Віддалено"
        }, _gateway, _messenger, _errors.Add, distanceService: service);

        await item.RefreshDistanceAsync();

        Assert.Null(item.DistanceText);
        Assert.False(item.HasDistanceText);
    }

    [Fact]
    public async Task Messenger_UserAddressChangedMessage_RefreshesDistance()
    {
        FakeDistanceService service = new() { DistanceToReturn = 2.0 };
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend Dev",
            Description = "Desc",
            FullAddress = "вул. Ярославів Вал, 1"
        }, _gateway, _messenger, _errors.Add, distanceService: service);

        await item.RefreshDistanceAsync();
        Assert.Equal("2.0 км від вас", item.DistanceText);
        Assert.Equal(2.0, item.DistanceKm);

        service.DistanceToReturn = 4.2;
        _messenger.Send(new UserAddressChangedMessage("вул. Саксаганського, 40"));

        // Messenger triggers RefreshDistanceAsync asynchronously; give brief time
        await Task.Delay(50);
        Assert.Equal("4.2 км від вас", item.DistanceText);
        Assert.Equal(4.2, item.DistanceKm);

        // Коли користувач виходить з системи — адреса очищується, відстань зникає з картки
        service.UserAddress = null;
        _messenger.Send(new UserAddressChangedMessage(null));
        await Task.Delay(50);
        Assert.Null(item.DistanceText);
        Assert.Null(item.DistanceKm);
        Assert.False(item.HasDistanceText);
    }

    [Fact]
    public async Task InitialDistanceKm_And_OnDistanceCalculated_AreHandledCorrectly()
    {
        Guid vacancyId = Guid.NewGuid();
        Guid? reportedId = null;
        double? reportedKm = null;

        FakeDistanceService service = new()
        {
            DistanceToReturn = 7.3
        };

        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = vacancyId,
            Title = "Backend Dev",
            Location = "Київ, вул. Велика Васильківська 10",
            Company = "Tech"
        }, _gateway, _messenger, _errors.Add,
        distanceService: service,
        onDistanceCalculated: (id, km) =>
        {
            reportedId = id;
            reportedKm = km;
        },
        initialDistanceKm: 3.5);

        Assert.Equal(3.5, item.DistanceKm);
        Assert.Equal("3.5 км від вас", item.DistanceText);

        await item.RefreshDistanceAsync();
        Assert.Equal(7.3, item.DistanceKm);
        Assert.Equal("7.3 км від вас", item.DistanceText);
        Assert.Equal(vacancyId, reportedId);
        Assert.Equal(7.3, reportedKm);
    }

    [Fact]
    public async Task ToggleMap_ExpandsAndResolvesCoordinates_WhenValidAddress()
    {
        FakeDistanceService service = new()
        {
            CoordinatesToReturn = (50.4378, 30.5220)
        };

        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = ".NET Dev",
            Company = "Gulliver Corp",
            Location = "Київ",
            FullAddress = "Київ, Спортивна площа, 1а",
            Skills = ["C#"]
        }, _gateway, _messenger, _errors.Add, distanceService: service);

        Assert.False(item.IsMapExpanded);
        Assert.Equal("Показати на мапі", item.MapToggleText);
        Assert.Null(item.MapHtml);

        await item.ToggleMapCommand.ExecuteAsync(null);

        Assert.True(item.IsMapExpanded);
        Assert.Equal("Приховати мапу", item.MapToggleText);
        Assert.True(item.HasMapCoordinates);
        Assert.Equal(50.4378, item.MapLatitude);
        Assert.Equal(30.5220, item.MapLongitude);
        Assert.Equal("50.4378, 30.5220", item.MapCoordinatesDisplay);
        Assert.NotNull(item.MapHtml);
        Assert.Contains("50.437800", item.MapHtml);
        Assert.Contains("30.522000", item.MapHtml);
        Assert.False(item.HasMapError);

        // Повторний клік згортає карту без повторних запитів
        await item.ToggleMapCommand.ExecuteAsync(null);
        Assert.False(item.IsMapExpanded);
        Assert.Equal("Показати на мапі", item.MapToggleText);
        Assert.NotNull(item.MapHtml); // Кеш збережено
    }

    [Theory]
    [InlineData("Remote", "Вакансія віддалена (Remote), фізичний офіс відсутній.")]
    [InlineData("Віддалено", "Вакансія віддалена (Remote), фізичний офіс відсутній.")]
    [InlineData("", "Точну адресу офісу не вказано.")]
    [InlineData("Київ", "Точну адресу офісу не вказано.")]
    public async Task ToggleMap_ShowsError_WhenOfficeAddressNotApplicable(string location, string expectedError)
    {
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "QA Lead",
            Company = "Tech Inc",
            Location = location,
            FullAddress = null,
            Skills = ["QA"]
        }, _gateway, _messenger, _errors.Add);

        await item.ToggleMapCommand.ExecuteAsync(null);

        Assert.True(item.IsMapExpanded);
        Assert.True(item.HasMapError);
        Assert.Equal(expectedError, item.MapErrorMessage);
        Assert.Null(item.MapHtml);
        Assert.False(item.HasMapCoordinates);
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("", null, false)]
    [InlineData("   ", null, false)]
    [InlineData("Київ", null, false)]
    [InlineData("Львів", null, false)]
    [InlineData("м. Київ", null, false)]
    [InlineData("Київ, Львів", null, false)]
    [InlineData("Україна", null, false)]
    [InlineData("Київ", "Київ", false)]
    [InlineData("Київ", "   ", false)]
    [InlineData("Remote", null, false)]
    [InlineData("remote", null, false)]
    [InlineData("Віддалено", null, false)]
    [InlineData("Дистанційно", null, false)]
    [InlineData("Віддалена робота", null, false)]
    [InlineData("За кордоном", null, false)]
    [InlineData("Київ", "Віддалено", false)]
    [InlineData("Київ, вул. Хрещатик 1", null, true)]
    [InlineData("Remote", "Київ, вул. Хрещатик 1", true)]
    [InlineData("Київ", "вул. Хрещатик, 1", true)]
    [InlineData("Київ", "вул. Мечникова", true)]
    [InlineData("Київ", "БЦ Парус", true)]
    [InlineData("Київ", "UNIT.City", true)]
    public void CanShowOnMap_ReflectsExactOfficeAvailability(string? location, string? fullAddress, bool expected)
    {
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Senior .NET",
            Company = "Tech Inc",
            Location = location ?? string.Empty,
            FullAddress = fullAddress,
            Skills = ["C#"]
        }, _gateway, _messenger, _errors.Add);

        Assert.Equal(expected, item.CanShowOnMap);
    }

    [Fact]
    public async Task Constructor_IsLazyForDistance_And_EnsureDistanceLoadedDeduplicatesSameAddress()
    {
        FakeDistanceService service = new() { DistanceToReturn = 3.2 };
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend Dev",
            Description = "Desc",
            Location = "Київ",
            FullAddress = "вул. Мечникова, 2"
        }, _gateway, _messenger, _errors.Add, distanceService: service);

        await Task.Delay(30);
        Assert.Equal(0, service.DistanceCallCount);
        Assert.Null(item.DistanceText);

        await item.EnsureDistanceLoadedAsync();
        await item.EnsureDistanceLoadedAsync();

        Assert.Equal(1, service.DistanceCallCount);
        Assert.Equal("3.2 км від вас", item.DistanceText);
    }

    [Fact]
    public async Task Distance_IsComputed_ForExactAddressInSameCity()
    {
        FakeDistanceService service = new() { DistanceToReturn = 2.5, UserAddress = "Київ, вул. Хрещатик, 22" };
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend Dev",
            Description = "Desc",
            Location = "Київ",
            FullAddress = "Київ, вул. Мечникова, 2"
        }, _gateway, _messenger, _errors.Add, distanceService: service);

        Assert.True(item.CanShowOnMap);

        await item.EnsureDistanceLoadedAsync();

        Assert.Equal(1, service.DistanceCallCount);
        Assert.Equal(2.5, item.DistanceKm);
        Assert.Equal("2.5 км від вас", item.DistanceText);
    }

    [Fact]
    public async Task Distance_IsSilent_ForExactAddressInAnotherCity()
    {
        FakeDistanceService service = new() { DistanceToReturn = 5.0, UserAddress = "Київ, вул. Хрещатик, 22" };
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend Dev",
            Description = "Desc",
            Location = "Львів",
            FullAddress = "Львів, вул. Соборна, 12"
        }, _gateway, _messenger, _errors.Add, distanceService: service);

        Assert.True(item.CanShowOnMap);

        await item.EnsureDistanceLoadedAsync();
        await item.RefreshDistanceAsync();

        _messenger.Send(new UserAddressChangedMessage(service.UserAddress));
        await Task.Delay(50);

        Assert.Equal(0, service.DistanceCallCount);
        Assert.Null(item.DistanceKm);
        Assert.Null(item.DistanceText);
        Assert.False(item.HasDistanceText);
    }

    [Theory]
    [InlineData("Київ", null)]
    [InlineData("Київ", "   ")]
    [InlineData("", null)]
    [InlineData("Remote", "Віддалено")]
    public async Task Distance_IsSilent_WithoutExactOfficeAddress(string location, string? fullAddress)
    {
        FakeDistanceService service = new() { DistanceToReturn = 3.0 };
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend Dev",
            Description = "Desc",
            Location = location,
            FullAddress = fullAddress
        }, _gateway, _messenger, _errors.Add, distanceService: service);

        Assert.False(item.CanShowOnMap);

        await item.EnsureDistanceLoadedAsync();
        await item.RefreshDistanceAsync();

        Assert.Equal(0, service.DistanceCallCount);
        Assert.Null(item.DistanceText);
        Assert.False(item.HasDistanceText);
    }

    [Fact]
    public void CachedInitialDistance_IsIgnored_ForAnotherCity()
    {
        FakeDistanceService service = new() { UserAddress = "Київ, вул. Хрещатик, 22" };
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend Dev",
            Description = "Desc",
            Location = "Львів",
            FullAddress = "Львів, вул. Соборна, 12"
        }, _gateway, _messenger, _errors.Add, distanceService: service, initialDistanceKm: 540.0);

        Assert.Null(item.DistanceKm);
        Assert.Null(item.DistanceText);
    }

    [Fact]
    public async Task Distance_FallsBackToCompute_WhenUserCityIsUnclassifiable()
    {
        FakeDistanceService service = new() { DistanceToReturn = 4.1, UserAddress = "Бровари, вул. Гагаріна 5" };
        VacancyItemViewModel item = new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend Dev",
            Description = "Desc",
            Location = "Київ",
            FullAddress = "Київ, вул. Мечникова, 2"
        }, _gateway, _messenger, _errors.Add, distanceService: service);

        await item.RefreshDistanceAsync();

        Assert.Equal(1, service.DistanceCallCount);
        Assert.Equal(4.1, item.DistanceKm);
        Assert.Equal("4.1 км від вас", item.DistanceText);
    }

    [Theory]
    [InlineData(null, false, null)]
    [InlineData("   ", false, null)]
    [InlineData("  Перевірити команду  ", true, "Нотатка: Перевірити команду")]
    public void NotesDisplay_TrimsAndHidesEmptyValues(string? rawNotes, bool expectedHasNotes, string? expectedDisplay)
    {
        VacancyItemViewModel item = new(
            new VacancyDto { Id = Guid.NewGuid(), Title = "Backend", Description = "Desc" },
            _gateway,
            _messenger,
            _errors.Add,
            notes: rawNotes);

        Assert.Equal(expectedHasNotes, item.HasNotes);
        Assert.Equal(expectedDisplay, item.NotesDisplay);
    }

    [Fact]
    public async Task CanSaveFalse_SuppressesInitialSavedStateAndBlocksToggle()
    {
        VacancyItemViewModel item = new(
            new VacancyDto { Id = Guid.NewGuid(), Title = "Backend", Description = "Desc", IsSaved = true },
            _gateway,
            _messenger,
            _errors.Add,
            canSave: false);

        Assert.False(item.CanSave);
        Assert.False(item.IsSaved);

        await item.ToggleSaveCommand.ExecuteAsync(null);

        Assert.Empty(_gateway.ToggleCalls);
        Assert.Empty(_sent);
    }

    [Fact]
    public void CanUseAiFalse_BlocksAnalyzeAndSelection()
    {
        VacancySelectionState selection = new();
        List<AnalyzeVacancyRequestedMessage> aiRequests = [];
        _messenger.Register<AnalyzeVacancyRequestedMessage>(this, (_, m) => aiRequests.Add(m));

        VacancyItemViewModel item = new(
            new VacancyDto { Id = Guid.NewGuid(), Title = "Backend", Description = "Desc" },
            _gateway,
            _messenger,
            _errors.Add,
            canUseAi: false,
            selectionState: selection);

        item.ToggleSelectionCommand.Execute(null);
        item.AnalyzeWithAiCommand.Execute(null);

        Assert.Equal(0, selection.Count);
        Assert.False(item.IsSelected);
        Assert.Empty(aiRequests);
    }

    [Fact]
    public void VacancySelectionState_CapsAtThree_RaisesLimitEvent_AndSendsGroupMessage()
    {
        VacancySelectionState selection = new();
        List<AnalyzeVacanciesRequestedMessage> groupMessages = [];
        _messenger.Register<AnalyzeVacanciesRequestedMessage>(this, (_, m) => groupMessages.Add(m));

        VacancyItemViewModel CreateCard(string title) => new(
            new VacancyDto { Id = Guid.NewGuid(), Title = title, Description = "Desc" },
            _gateway,
            _messenger,
            _errors.Add,
            selectionState: selection);

        VacancyItemViewModel c1 = CreateCard("V1");
        VacancyItemViewModel c2 = CreateCard("V2");
        VacancyItemViewModel c3 = CreateCard("V3");
        VacancyItemViewModel c4 = CreateCard("V4");
        int limitHits = 0;
        c4.SelectionLimitReached += (_, _) => limitHits++;

        c1.ToggleSelectionCommand.Execute(null);
        c2.ToggleSelectionCommand.Execute(null);
        c3.ToggleSelectionCommand.Execute(null);
        c4.ToggleSelectionCommand.Execute(null);

        Assert.Equal(3, selection.Count);
        Assert.True(c1.IsSelected);
        Assert.False(c4.IsSelected);
        Assert.True(c4.IsSelectionLocked);
        Assert.Equal(1, limitHits);
        Assert.Equal("ШІ-аналіз (3)", c1.SelectionBadgeText);

        c1.AnalyzeWithAiCommand.Execute(null);

        AnalyzeVacanciesRequestedMessage sent = Assert.Single(groupMessages);
        Assert.Equal(["V1", "V2", "V3"], sent.Vacancies.Select(v => v.Title));
        Assert.Equal(0, selection.Count);
        Assert.False(c2.IsSelected);
    }

    private static VacancyItemViewModel SavedItemWithNotes(FakeGateway gateway, StrongReferenceMessenger messenger, List<string> errors, string? notes) =>
        new(new VacancyDto
        {
            Id = Guid.NewGuid(),
            Title = "Backend",
            Description = "Desc",
            IsSaved = true
        }, gateway, messenger, errors.Add, notes: notes);

    [Fact]
    public async Task EditNotesAsync_UpdatesNote_NotifiesUi_AndRefreshesFavorites()
    {
        VacancyItemViewModel item = SavedItemWithNotes(_gateway, _messenger, _errors, "Old note");
        List<string?> changed = [];
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await item.EditNotesCommand.ExecuteAsync("  New note  ");

        (Guid VacancyId, string? Notes) call = Assert.Single(_gateway.UpdateNotesCalls);
        Assert.Equal(item.Id, call.VacancyId);
        Assert.Equal("New note", call.Notes);
        Assert.Equal("New note", item.Notes);
        Assert.True(item.HasNotes);
        Assert.Equal("Нотатка: New note", item.NotesDisplay);
        Assert.Contains(nameof(VacancyItemViewModel.Notes), changed);
        Assert.Contains(nameof(VacancyItemViewModel.HasNotes), changed);
        Assert.Contains(nameof(VacancyItemViewModel.NotesDisplay), changed);
        VacancySaveChangedMessage message = Assert.Single(_sent);
        Assert.Equal(item.Id, message.VacancyId);
        Assert.True(message.IsSaved);
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task EditNotesAsync_FirstNote_CanBeAddedToSavedVacancy()
    {
        VacancyItemViewModel item = SavedItemWithNotes(_gateway, _messenger, _errors, null);

        await item.EditNotesCommand.ExecuteAsync("Перша нотатка");

        Assert.Equal("Перша нотатка", item.Notes);
        Assert.True(item.HasNotes);
        Assert.Equal("Нотатка: Перша нотатка", item.NotesDisplay);
        Assert.Single(_gateway.UpdateNotesCalls);
    }

    [Fact]
    public async Task EditNotesAsync_EmptyInput_ClearsNote()
    {
        VacancyItemViewModel item = SavedItemWithNotes(_gateway, _messenger, _errors, "Old note");

        await item.EditNotesCommand.ExecuteAsync("   ");

        Assert.Null(item.Notes);
        Assert.False(item.HasNotes);
        Assert.Null(item.NotesDisplay);
        Assert.Null(Assert.Single(_gateway.UpdateNotesCalls).Notes);
    }

    [Fact]
    public async Task EditNotesAsync_WhenNotSaved_IsDisabledAndDoesNotCallGateway()
    {
        VacancyItemViewModel item = new(
            new VacancyDto { Id = Guid.NewGuid(), Title = "Backend", Description = "Desc" },
            _gateway, _messenger, _errors.Add, notes: "Old");

        Assert.False(item.CanEditNotes);
        Assert.False(item.EditNotesCommand.CanExecute(null));
        await item.EditNotesCommand.ExecuteAsync("New");

        Assert.Empty(_gateway.UpdateNotesCalls);
        Assert.Equal("Old", item.Notes);
    }

    [Fact]
    public async Task EditNotesAsync_WhenGatewayFails_ReportsErrorAndKeepsNote()
    {
        _gateway.UpdateNotesError = new ApiException(HttpStatusCode.BadRequest, null, "Сервер відхилив нотатку");
        VacancyItemViewModel item = SavedItemWithNotes(_gateway, _messenger, _errors, "Old note");

        await item.EditNotesCommand.ExecuteAsync("New note");

        Assert.Equal("Old note", item.Notes);
        Assert.Equal("Сервер відхилив нотатку", Assert.Single(_errors));
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task EditNotesAsync_WhenNoteTooLong_ReportsErrorWithoutRequest()
    {
        VacancyItemViewModel item = SavedItemWithNotes(_gateway, _messenger, _errors, null);

        await item.EditNotesCommand.ExecuteAsync(new string('x', 501));

        Assert.Empty(_gateway.UpdateNotesCalls);
        Assert.Single(_errors);
        Assert.Null(item.Notes);
    }

    private sealed class FakeDistanceService : IDistanceCalculatorService
    {
        public string? UserAddress { get; set; } = "вул. Хрещатик, 22, Київ";
        public double? DistanceToReturn { get; set; } = 1.5;
        public (double Lat, double Lon)? CoordinatesToReturn { get; set; } = (50.4501, 30.5234);
        public bool ThrowNetworkError { get; set; }
        public int DistanceCallCount { get; private set; }

        public Task<double?> CalculateDistanceKmAsync(string destinationAddress, CancellationToken ct = default)
        {
            DistanceCallCount++;
            if (ThrowNetworkError)
            {
                throw new HttpRequestException("Немає інтернету");
            }

            return Task.FromResult(DistanceToReturn);
        }

        public Task<(double Lat, double Lon)?> ResolveCoordinatesAsync(string address, CancellationToken ct = default)
        {
            if (ThrowNetworkError)
            {
                throw new HttpRequestException("Немає інтернету");
            }

            return Task.FromResult(CoordinatesToReturn);
        }
    }

    private sealed class FakeUrlLauncher : Waterfall.Client.Interfaces.IUrlLauncher
    {
        public Uri? LaunchedUri { get; private set; }
        public bool ReturnResult { get; set; } = true;
        public Exception? ExceptionToThrow { get; set; }

        public Task<bool> OpenAsync(Uri uri)
        {
            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            LaunchedUri = uri;
            return Task.FromResult(ReturnResult);
        }
    }

    private sealed class StubFavoritesSync(string ownerKey, bool succeed = true) : ISavedFavoritesSyncService
    {
        public int SyncCalls { get; private set; }

        public bool ThrowOnResolve { get; set; }

        public bool IsSyncing => false;

        public Task<string> ResolveOwnerKeyAsync(CancellationToken ct = default) =>
            ThrowOnResolve
                ? Task.FromException<string>(new InvalidOperationException("no owner"))
                : Task.FromResult(ownerKey);

        public Task<SavedFavoritesSyncResult> SyncAsync(CancellationToken ct = default)
        {
            SyncCalls++;
            return Task.FromResult(new SavedFavoritesSyncResult(succeed));
        }

        public Task<SavedFavoritesSyncResult> RekeyAndSyncGuestAsync(string userOwnerKey, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private static string NewTempDbPath() => Path.Combine(Path.GetTempPath(), $"wf-card-{Guid.NewGuid():N}.db");

    private static void DeleteTempDb(string dbPath)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(dbPath))
        {
            File.Delete(dbPath);
        }
    }

    private static VacancyDto CardDto(Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        Title = "Senior .NET",
        Company = "Genesis",
        Location = "",
        Description = "Опис",
        Skills = ["C#", "Kafka"],
        Source = JobSource.Unknown,
        IsActive = true
    };

    private VacancyItemViewModel LocalItem(
        EfLocalSavedVacancyStore store,
        EfLocalVacancyStore vacStore,
        ISavedFavoritesSyncService? sync,
        Guid? id = null) =>
        new(CardDto(id), _gateway, _messenger, _errors.Add,
            savedStore: store, favoritesSync: sync, localVacancyStore: vacStore);

    [Fact]
    public async Task ToggleSave_LocalStore_PersistsOfflineAndMarksPending()
    {
        string dbPath = NewTempDbPath();
        try
        {
            EfLocalSavedVacancyStore store = new(dbPath);
            EfLocalVacancyStore vacStore = new(dbPath);
            _gateway.ToggleError = new ApiException(null, null, "Немає інтернету");

            VacancyItemViewModel item = LocalItem(store, vacStore, sync: null);
            await item.ToggleSaveCommand.ExecuteAsync(null);

            Assert.True(item.IsSaved);
            Assert.True(item.IsSyncPending);
            Assert.Equal("⏳ Очікує синхронізації", item.PendingSyncText);
            Assert.Empty(_errors);
            Assert.Empty(_gateway.ToggleCalls);
            IReadOnlyList<LocalSavedVacancyEntry> entries =
                await store.GetByOwnerAsync(ClientSavedVacancyDB.GuestOwnerKey);
            LocalSavedVacancyEntry saved = Assert.Single(entries);
            Assert.False(saved.Favorite.IsSynced);
            Assert.NotNull(saved.Vacancy);
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }

    [Fact]
    public async Task ToggleSave_LocalStoreCapReached_ReportsErrorAndKeepsUnsaved()
    {
        string dbPath = NewTempDbPath();
        try
        {
            EfLocalSavedVacancyStore store = new(dbPath);
            EfLocalVacancyStore vacStore = new(dbPath);
            for (int i = 0; i < ILocalSavedVacancyStore.MaxFavoritesCount; i++)
            {
                await store.UpsertLocalSaveAsync(ClientSavedVacancyDB.GuestOwnerKey, Guid.NewGuid());
            }

            VacancyItemViewModel item = LocalItem(store, vacStore, sync: null);
            await item.ToggleSaveCommand.ExecuteAsync(null);

            Assert.False(item.IsSaved);
            Assert.False(item.IsSyncPending);
            Assert.Single(_errors);
            Assert.Contains("500", _errors[0]);
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }

    [Fact]
    public async Task ToggleSave_WithSyncService_PushesAndClearsPending()
    {
        string dbPath = NewTempDbPath();
        try
        {
            EfLocalSavedVacancyStore store = new(dbPath);
            EfLocalVacancyStore vacStore = new(dbPath);
            Guid id = Guid.NewGuid();
            _gateway.Saved = () => [new SavedVacancyDto { VacancyId = id, SavedAt = DateTimeOffset.UtcNow }];
            InMemoryTokenStore tokens = new();
            tokens.Token = Jwt("""{"sub":"user-1"}""");
            using SavedFavoritesSyncService sync = new(_gateway, store, vacStore, tokens);

            VacancyItemViewModel item = LocalItem(store, vacStore, sync, id: id);
            await item.ToggleSaveCommand.ExecuteAsync(null);

            Assert.True(item.IsSaved);
            Assert.False(item.IsSyncPending);
            Assert.Empty(_errors);
            Assert.Empty(await store.GetPendingAsync("user-1"));
            LocalSavedVacancyEntry entry = Assert.Single(await store.GetByOwnerAsync("user-1"));
            Assert.True(entry.Favorite.IsSynced);
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }

    private static string Jwt(string payloadJson)
    {
        static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{B64("""{"alg":"HS256","typ":"JWT"}""")}.{B64(payloadJson)}.sig";
    }

    [Fact]
    public async Task ToggleUnsave_LocalStore_CreatesTombstoneKeptUntilSync()
    {
        string dbPath = NewTempDbPath();
        try
        {
            EfLocalSavedVacancyStore store = new(dbPath);
            EfLocalVacancyStore vacStore = new(dbPath);
            Guid id = Guid.NewGuid();
            await store.UpsertLocalSaveAsync(ClientSavedVacancyDB.GuestOwnerKey, id);
            await store.MarkSyncedAsync(ClientSavedVacancyDB.GuestOwnerKey, [id]);

            VacancyItemViewModel item = LocalItem(store, vacStore, sync: null, id: id);
            item.IsSaved = true;
            await item.ToggleSaveCommand.ExecuteAsync(null);

            Assert.False(item.IsSaved);
            Assert.True(item.IsSyncPending);
            Assert.Empty(await store.GetByOwnerAsync(ClientSavedVacancyDB.GuestOwnerKey));
            ClientSavedVacancyDB tombstone =
                Assert.Single(await store.GetPendingAsync(ClientSavedVacancyDB.GuestOwnerKey));
            Assert.True(tombstone.IsDeleted);
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }

    [Fact]
    public async Task ToggleSave_FailedPush_KeepsPendingFlag()
    {
        string dbPath = NewTempDbPath();
        try
        {
            EfLocalSavedVacancyStore store = new(dbPath);
            EfLocalVacancyStore vacStore = new(dbPath);
            StubFavoritesSync sync = new("user-1", succeed: false);

            VacancyItemViewModel item = LocalItem(store, vacStore, sync);
            await item.ToggleSaveCommand.ExecuteAsync(null);

            Assert.True(item.IsSaved);
            Assert.True(item.IsSyncPending);
            Assert.Equal(1, sync.SyncCalls);
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }

    [Fact]
    public async Task ToggleSave_ResolveOwnerThrows_FallsBackToGuest()
    {
        string dbPath = NewTempDbPath();
        try
        {
            EfLocalSavedVacancyStore store = new(dbPath);
            EfLocalVacancyStore vacStore = new(dbPath);
            StubFavoritesSync sync = new("user-1") { ThrowOnResolve = true };

            VacancyItemViewModel item = LocalItem(store, vacStore, sync);
            await item.ToggleSaveCommand.ExecuteAsync(null);

            Assert.True(item.IsSaved);
            Assert.Single(await store.GetByOwnerAsync(ClientSavedVacancyDB.GuestOwnerKey));
            Assert.Equal(0, sync.SyncCalls);
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }

    [Fact]
    public async Task EditNotes_NoLocalRow_FallsBackToServerPut()
    {
        string dbPath = NewTempDbPath();
        try
        {
            EfLocalSavedVacancyStore store = new(dbPath);
            EfLocalVacancyStore vacStore = new(dbPath);
            Guid id = Guid.NewGuid();
            VacancyItemViewModel item = LocalItem(store, vacStore, sync: null, id: id);
            item.IsSaved = true;

            await item.EditNotesCommand.ExecuteAsync("  серверна  ");

            Assert.Equal("серверна", item.Notes);
            Assert.Single(_gateway.UpdateNotesCalls, c => c.VacancyId == id && c.Notes == "серверна");
            Assert.False(item.IsSyncPending);
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }

    [Fact]
    public async Task EditNotes_LocalStore_UpdatesLocallyAndMarksPending()
    {
        string dbPath = NewTempDbPath();
        try
        {
            EfLocalSavedVacancyStore store = new(dbPath);
            EfLocalVacancyStore vacStore = new(dbPath);
            Guid id = Guid.NewGuid();
            await store.UpsertLocalSaveAsync(ClientSavedVacancyDB.GuestOwnerKey, id);

            VacancyItemViewModel item = LocalItem(store, vacStore, sync: null, id: id);
            item.IsSaved = true;
            await item.EditNotesCommand.ExecuteAsync("  нова нотатка  ");

            Assert.Equal("нова нотатка", item.Notes);
            Assert.True(item.IsSyncPending);
            Assert.Empty(_errors);
            LocalSavedVacancyEntry entry =
                Assert.Single(await store.GetByOwnerAsync(ClientSavedVacancyDB.GuestOwnerKey));
            Assert.Equal("нова нотатка", entry.Favorite.Notes);
            Assert.False(entry.Favorite.IsSynced);
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }
}

