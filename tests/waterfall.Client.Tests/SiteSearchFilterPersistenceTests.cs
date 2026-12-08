// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: тести збереження й відновлення форм пошуку на сайтах (REL-002, issue #62); перевірено: dotnet test, самоперевірка автора (§8)

using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Time.Testing;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.SiteSearch;
using Waterfall.Client.Services;
using Waterfall.Client.ViewModels;

namespace Waterfall.Client.Tests;

/// <summary>
/// REL-002 для панелі пошуку на сайтах: форми DOU, Work.ua, Djinni і Robota.ua записуються в сховище фільтрів
/// у момент зміни, а новий екземпляр каталогу (наступний запуск після аварійного завершення) показує їх у тому самому стані.
/// </summary>
public class SiteSearchFilterPersistenceTests
{
    private const string Key = SiteSearchFilterPersistence.StoreKey;

    private readonly InMemoryFilterStateStore _store = new();

    [Fact]
    public void FirstLaunch_NothingSaved_KeepsDefaults_AndWritesNothing()
    {
        CatalogViewModel vm = NewViewModel();

        using SiteSearchFilterPersistence persistence = SiteSearchFilterPersistence.Attach(vm, _store);

        Assert.Equal("3", vm.WorkUaPagesToParse);
        Assert.DoesNotContain(vm.WorkUaCategoryChoices, c => c.IsSelected);
        Assert.False(_store.Values.ContainsKey(Key));
    }

    [Fact]
    public void SiteSearchForms_AreRestoredOnNextLaunch()
    {
        CatalogViewModel before = NewViewModel();
        SiteSearchFilterPersistence first = SiteSearchFilterPersistence.Attach(before, _store);
        before.DouSelectedCategory = before.DouCategoryOptions[3];
        before.DouIsRemote = true;
        before.WorkUaPagesToParse = "5";
        before.WorkUaSelectedCity = before.WorkUaCityOptions[2];
        before.WorkUaCategoryChoices.Single(c => c.Label == "Транспорт, автобізнес").IsSelected = true;
        before.WorkUaLanguageChoices[0].IsSelected = true;
        before.DjinniSelectedEnglish = before.DjinniEnglishOptions[2];
        before.DjinniHasReservation = true;
        before.RobotaUaSearchQuery = "водій";
        before.SiteKeywords = "логіст";
        first.Dispose();

        CatalogViewModel after = NewViewModel();
        using SiteSearchFilterPersistence second = SiteSearchFilterPersistence.Attach(after, _store);

        Assert.Equal(after.DouCategoryOptions[3], after.DouSelectedCategory);
        Assert.True(after.DouIsRemote);
        Assert.Equal("5", after.WorkUaPagesToParse);
        Assert.Equal(after.WorkUaCityOptions[2], after.WorkUaSelectedCity);
        Assert.Equal(["Транспорт, автобізнес"], after.WorkUaCategoryChoices.Where(c => c.IsSelected).Select(c => c.Label));
        Assert.True(after.WorkUaLanguageChoices[0].IsSelected);
        Assert.Equal(after.DjinniEnglishOptions[2], after.DjinniSelectedEnglish);
        Assert.True(after.DjinniHasReservation);
        Assert.Equal("водій", after.RobotaUaSearchQuery);
        Assert.Equal("логіст", after.SiteKeywords);
    }

    [Fact]
    public void TickingWorkUaSphere_IsWrittenImmediately()
    {
        CatalogViewModel vm = NewViewModel();
        using SiteSearchFilterPersistence persistence = SiteSearchFilterPersistence.Attach(vm, _store);

        vm.WorkUaCategoryChoices.Single(c => c.Label == "Транспорт, автобізнес").IsSelected = true;

        Assert.Equal(["category=24"], Saved().Choices);
    }

    /// <summary>
    /// Локальні фільтри каталогу має власний ключ CatalogViewModel; цей клас їх не записує й не перезаписує,
    /// а обидва знімки живуть в одному сховищі незалежно.
    /// </summary>
    [Fact]
    public async Task SiteForms_AndCatalogFilters_ShareTheStore_UnderSeparateKeys()
    {
        CatalogViewModel before = NewViewModel(_store);
        SiteSearchFilterPersistence first = SiteSearchFilterPersistence.Attach(before, _store);

        before.UnifiedOnlyWithSalary = true;
        before.NewBanListWord = "Gambling";
        await before.AddBanListWordCommand.ExecuteAsync(null);
        Assert.False(_store.Values.ContainsKey(Key));

        before.DjinniPagesToParse = "6";
        Assert.True(_store.Values.ContainsKey(Key));
        first.Dispose();

        CatalogViewModel after = NewViewModel(_store);
        using SiteSearchFilterPersistence second = SiteSearchFilterPersistence.Attach(after, _store);

        Assert.True(after.UnifiedOnlyWithSalary);
        Assert.Equal(["Gambling"], after.BanListWords);
        Assert.Equal("6", after.DjinniPagesToParse);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("000")]
    [InlineData("1000")]
    [InlineData("-3")]
    [InlineData("")]
    public void InvalidPageCount_KeepsDefault(string pages)
    {
        Store(new SiteSearchFilterState
        {
            Fields = new Dictionary<string, string> { [nameof(CatalogViewModel.DjinniPagesToParse)] = pages }
        });
        CatalogViewModel vm = NewViewModel();

        using SiteSearchFilterPersistence persistence = SiteSearchFilterPersistence.Attach(vm, _store);

        Assert.Equal("3", vm.DjinniPagesToParse);
    }

    [Fact]
    public void InvalidSiteValues_KeepDefaults_AndUnknownKeysAreIgnored()
    {
        Store(new SiteSearchFilterState
        {
            Fields = new Dictionary<string, string>
            {
                [nameof(CatalogViewModel.DouSelectedCity)] = "Атлантида",
                [nameof(CatalogViewModel.DouIsRemote)] = "можливо",
                [nameof(CatalogViewModel.SiteKeywords)] = new string('k', 5000),
                ["IsAdmin"] = "true"
            },
            Choices = ["category=24", "category=99999", "garbage"]
        });
        CatalogViewModel vm = NewViewModel();

        using SiteSearchFilterPersistence persistence = SiteSearchFilterPersistence.Attach(vm, _store);

        Assert.Equal(vm.DouCityOptions[0], vm.DouSelectedCity);
        Assert.False(vm.DouIsRemote);
        Assert.Equal(SiteSearchFilterPersistence.MaxTextLength, vm.SiteKeywords.Length);
        Assert.Equal(["Транспорт, автобізнес"], vm.WorkUaCategoryChoices.Where(c => c.IsSelected).Select(c => c.Label));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{"version":99,"fields":{"DouIsRemote":"true"}}""")]
    [InlineData("null")]
    public void DamagedOrForeignRecord_IsIgnored(string stored)
    {
        _store.Values[Key] = stored;
        CatalogViewModel vm = NewViewModel();

        using SiteSearchFilterPersistence persistence = SiteSearchFilterPersistence.Attach(vm, _store);

        Assert.False(vm.DouIsRemote);
        Assert.Equal("3", vm.WorkUaPagesToParse);
    }

    [Fact]
    public async Task ResetFilters_ClearsSavedSiteFormsToo()
    {
        CatalogViewModel vm = NewViewModel();
        using SiteSearchFilterPersistence persistence = SiteSearchFilterPersistence.Attach(vm, _store);
        vm.DouSelectedCategory = vm.DouCategoryOptions[3];
        vm.WorkUaCategoryChoices[0].IsSelected = true;

        await vm.ResetFiltersCommand.ExecuteAsync(null);

        SiteSearchFilterState saved = Saved();
        Assert.Equal(vm.DouCategoryOptions[0], saved.Fields![nameof(CatalogViewModel.DouSelectedCategory)]);
        Assert.Empty(saved.Choices!);
    }

    [Fact]
    public void AfterDispose_ChangesAreNoLongerWritten()
    {
        CatalogViewModel vm = NewViewModel();
        SiteSearchFilterPersistence persistence = SiteSearchFilterPersistence.Attach(vm, _store);

        persistence.Dispose();
        vm.DouIsRemote = true;
        vm.WorkUaCategoryChoices[0].IsSelected = true;

        Assert.False(_store.Values.ContainsKey(Key));
    }

    [Fact]
    public void BrokenStorage_DoesNotBreakTheCatalog()
    {
        CatalogViewModel vm = NewViewModel();

        using SiteSearchFilterPersistence persistence = SiteSearchFilterPersistence.Attach(vm, new ThrowingStore());
        vm.DouIsRemote = true;

        Assert.True(vm.DouIsRemote);
    }

    /// <summary>
    /// Кожне поле таблиці отримує значення, відмінне від стандартного, і після відновлення читається тим самим:
    /// ловить поле, яке читає одну властивість, а записує іншу, і стандартне значення поза списком варіантів.
    /// </summary>
    [Fact]
    public void EverySiteField_RoundTripsANonDefaultValue()
    {
        CatalogViewModel defaults = NewViewModel();
        Dictionary<string, string> expected = [];
        foreach (CatalogSiteFilterFields.Field field in CatalogSiteFilterFields.All)
        {
            string current = field.Get(defaults);
            expected[field.Name] = field.Kind switch
            {
                CatalogSiteFilterFields.FieldKind.Flag => current == "true" ? "false" : "true",
                CatalogSiteFilterFields.FieldKind.Pages => current == "7" ? "8" : "7",
                CatalogSiteFilterFields.FieldKind.Option => field.Options!(defaults).Last(o => o != current),
                _ => "значення " + field.Name
            };

            if (field.Kind == CatalogSiteFilterFields.FieldKind.Option)
            {
                Assert.Contains(current, field.Options!(defaults));
            }
        }

        Store(new SiteSearchFilterState { Fields = expected });
        CatalogViewModel restored = NewViewModel();
        using SiteSearchFilterPersistence persistence = SiteSearchFilterPersistence.Attach(restored, _store);

        Assert.Equal(expected, SiteSearchFilterPersistence.Capture(restored).Fields);
        Assert.Equal(CatalogSiteFilterFields.All.Count, CatalogSiteFilterFields.All.Select(f => f.Name).Distinct().Count());
    }

    private SiteSearchFilterState Saved() =>
        System.Text.Json.JsonSerializer.Deserialize<SiteSearchFilterState>(_store.Values[Key], System.Text.Json.JsonSerializerOptions.Web)!;

    private void Store(SiteSearchFilterState state) => _store.Values[Key] = SiteSearchFilterPersistence.Serialize(state);

    private static CatalogViewModel NewViewModel(IFilterStateStore? catalogFilterStore = null) =>
        new(new FakeGateway(), new StrongReferenceMessenger(), new FakeTimeProvider(), filterStateStore: catalogFilterStore);

    private sealed class ThrowingStore : IFilterStateStore
    {
        public string? Get(string key) => throw new IOException("сховище недоступне");

        public void Set(string key, string value) => throw new IOException("сховище недоступне");
    }
}
