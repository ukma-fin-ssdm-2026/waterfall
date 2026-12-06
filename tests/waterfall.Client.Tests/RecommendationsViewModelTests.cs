// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using CommunityToolkit.Mvvm.Messaging;
using Waterfall.Client.Models.Vacancies;
using Waterfall.Client.ViewModels;

namespace Waterfall.Client.Tests;

public class RecommendationsViewModelTests
{
    private static VacancyDto CreateVacancy(Guid id, string title, bool isSaved = false) => new()
    {
        Id = id,
        Title = title,
        Company = "Test Corp",
        Location = "Київ",
        Category = ".NET",
        Schedule = "Full-time",
        Experience = "1 year",
        Source = JobSource.Djinni,
        SourceUrl = "https://djinni.co/jobs/1",
        PublishedAt = DateTimeOffset.UtcNow,
        IsSaved = isSaved
    };

    [Fact]
    public async Task LoadRecommendations_LoadsUnsavedVacancies_AndFormatsBasisText()
    {
        FakeGateway gateway = new();
        WeakReferenceMessenger messenger = new();
        RecommendationsViewModel vm = new(gateway, messenger);

        Task loadTask = vm.LoadRecommendationsCommand.ExecuteAsync(null);

        FakeGateway.RecommendationCall call = await gateway.WaitForRecommendationCallAsync(1);
        Guid id1 = Guid.NewGuid();
        Guid id2 = Guid.NewGuid();
        call.Response.SetResult(new RecommendationsResultDto
        {
            Items = [CreateVacancy(id1, "Python Dev", isSaved: false), CreateVacancy(id2, "Saved Python", isSaved: true)],
            SavedCount = 3,
            BasisKeywords = ["Python", "Django"],
            BasisSearches = ["FastAPI"]
        });

        await loadTask;

        Assert.True(vm.HasLoaded);
        Assert.False(vm.IsLoading);
        Assert.Single(vm.Recommendations);
        Assert.Equal(id1, vm.Recommendations[0].Id);
        Assert.False(vm.IsEmpty);
        Assert.Contains("Python, Django", vm.RecommendedBasisText);
        Assert.Contains("FastAPI", vm.RecommendedBasisText);
    }

    [Fact]
    public async Task LoadRecommendations_WhenNoSavedVacancies_ShowsInitialPrompt()
    {
        FakeGateway gateway = new();
        WeakReferenceMessenger messenger = new();
        RecommendationsViewModel vm = new(gateway, messenger);

        Task loadTask = vm.LoadRecommendationsCommand.ExecuteAsync(null);

        FakeGateway.RecommendationCall call = await gateway.WaitForRecommendationCallAsync(1);
        call.Response.SetResult(new RecommendationsResultDto
        {
            Items = [],
            SavedCount = 0,
            BasisKeywords = [],
            BasisSearches = []
        });

        await loadTask;

        Assert.True(vm.HasLoaded);
        Assert.True(vm.IsEmpty);
        Assert.Equal(0, vm.SavedCount);
        Assert.Equal("Ще немає збережених вакансій", vm.EmptyTitle);
        Assert.Contains("зберігати", vm.EmptyDescription, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LoadRecommendations_ViewOnlyUser_ShowsViewBasedBasisText()
    {
        FakeGateway gateway = new();
        WeakReferenceMessenger messenger = new();
        RecommendationsViewModel vm = new(gateway, messenger);

        Task loadTask = vm.LoadRecommendationsCommand.ExecuteAsync(null);
        FakeGateway.RecommendationCall call = await gateway.WaitForRecommendationCallAsync(1);
        call.Response.SetResult(new RecommendationsResultDto
        {
            Items = [CreateVacancy(Guid.NewGuid(), "Python Dev")],
            SavedCount = 0,
            ViewCount = 2,
            BasisKeywords = ["Python"],
            BasisSearches = []
        });
        await loadTask;

        Assert.Equal(2, vm.ViewCount);
        Assert.Contains("переглянутих вакансій", vm.RecommendedBasisText, StringComparison.Ordinal);
        Assert.Contains("Python", vm.RecommendedBasisText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadRecommendations_WithViewsButNoNewItems_UsesNewEmptyState()
    {
        FakeGateway gateway = new();
        WeakReferenceMessenger messenger = new();
        RecommendationsViewModel vm = new(gateway, messenger);

        Task loadTask = vm.LoadRecommendationsCommand.ExecuteAsync(null);
        FakeGateway.RecommendationCall call = await gateway.WaitForRecommendationCallAsync(1);
        call.Response.SetResult(new RecommendationsResultDto
        {
            Items = [],
            SavedCount = 0,
            ViewCount = 3
        });
        await loadTask;

        Assert.True(vm.IsEmpty);
        Assert.Equal("Нових рекомендацій поки немає", vm.EmptyTitle);
        Assert.DoesNotContain("зберігати", vm.EmptyDescription, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LoadRecommendations_HandlesApiException()
    {
        FakeGateway gateway = new();
        WeakReferenceMessenger messenger = new();
        RecommendationsViewModel vm = new(gateway, messenger);

        Task loadTask = vm.LoadRecommendationsCommand.ExecuteAsync(null);

        FakeGateway.RecommendationCall call = await gateway.WaitForRecommendationCallAsync(1);
        call.Response.SetException(new ApiException(System.Net.HttpStatusCode.InternalServerError, null, "Server error"));

        await loadTask;

        Assert.True(vm.HasError);
        Assert.Equal("Server error", vm.ErrorMessage);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task VacancySaveChangedMessage_RemovesSavedItemAndDynamicallyReloads()
    {
        FakeGateway gateway = new();
        StrongReferenceMessenger messenger = new();
        RecommendationsViewModel vm = new(gateway, messenger);

        Task loadTask = vm.LoadRecommendationsCommand.ExecuteAsync(null);
        FakeGateway.RecommendationCall call1 = await gateway.WaitForRecommendationCallAsync(1);
        Guid savedId = Guid.NewGuid();
        Guid javaId = Guid.NewGuid();
        call1.Response.SetResult(new RecommendationsResultDto
        {
            Items = [CreateVacancy(savedId, "Python Vacancy", isSaved: false)],
            SavedCount = 1,
            BasisKeywords = ["Python"]
        });
        await loadTask;

        Assert.Single(vm.Recommendations);

        // Користувач зберігає вакансію -> вона одразу зникає зі списку і підтягуються оновлені рекомендації
        messenger.Send(new VacancySaveChangedMessage(savedId, true));

        Assert.Empty(vm.Recommendations);

        TaskCompletionSource reloadDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.Recommendations.CollectionChanged += (_, _) =>
        {
            if (vm.Recommendations.Count == 1)
            {
                reloadDone.TrySetResult();
            }
        };

        FakeGateway.RecommendationCall call2 = await gateway.WaitForRecommendationCallAsync(2);
        call2.Response.SetResult(new RecommendationsResultDto
        {
            Items = [CreateVacancy(javaId, "Java Vacancy", isSaved: false)],
            SavedCount = 2,
            BasisKeywords = ["Python", "Java"]
        });

        await reloadDone.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(vm.Recommendations);
        Assert.Equal(javaId, vm.Recommendations[0].Id);
        Assert.Contains("Java", vm.RecommendedBasisText);
    }

    [Fact]
    public async Task Refresh_ReloadsRecommendations()
    {
        FakeGateway gateway = new();
        WeakReferenceMessenger messenger = new();
        RecommendationsViewModel vm = new(gateway, messenger);

        Task refreshTask = vm.RefreshCommand.ExecuteAsync(null);
        FakeGateway.RecommendationCall call = await gateway.WaitForRecommendationCallAsync(1);
        call.Response.SetResult(new RecommendationsResultDto
        {
            Items = [],
            SavedCount = 2
        });
        await refreshTask;

        Assert.True(vm.HasLoaded);
        Assert.True(vm.IsEmpty);
        Assert.Equal("Нових рекомендацій поки немає", vm.EmptyTitle);
    }

    [Theory]
    [InlineData(new[] { "Python" }, new string[0], "Підібрано на основі ваших збережених вакансій (Python)")]
    [InlineData(new string[0], new[] { "Java" }, "Підібрано на основі ваших збережених вакансій та пошуків (Java)")]
    [InlineData(new string[0], new string[0], "Підібрано на основі 2 збережених вакансій")]
    public async Task LoadRecommendations_FormatsBasisTextForAllCombinations(
        string[] keywords,
        string[] searches,
        string expectedBasisText)
    {
        FakeGateway gateway = new();
        StrongReferenceMessenger messenger = new();
        RecommendationsViewModel vm = new(gateway, messenger);

        Task loadTask = vm.LoadRecommendationsCommand.ExecuteAsync(null);
        FakeGateway.RecommendationCall call = await gateway.WaitForRecommendationCallAsync(1);
        call.Response.SetResult(new RecommendationsResultDto
        {
            Items = [],
            SavedCount = 2,
            BasisKeywords = keywords,
            BasisSearches = searches
        });
        await loadTask;

        Assert.Equal(expectedBasisText, vm.RecommendedBasisText);
    }

    [Fact]
    public async Task EnsureLoaded_SkipsWhenClean_ReloadsAfterAuthChange()
    {
        FakeGateway gateway = new();
        StrongReferenceMessenger messenger = new();
        RecommendationsViewModel vm = new(gateway, messenger);

        Task firstLoad = vm.EnsureLoadedCommand.ExecuteAsync(null);
        FakeGateway.RecommendationCall call1 = await gateway.WaitForRecommendationCallAsync(1);
        call1.Response.SetResult(new RecommendationsResultDto
        {
            Items = [CreateVacancy(Guid.NewGuid(), "First", isSaved: false)],
            SavedCount = 1
        });
        await firstLoad;

        await vm.EnsureLoadedCommand.ExecuteAsync(null);
        Assert.Single(gateway.RecommendationCalls);

        messenger.Send(new UserAuthStateChangedMessage(true, "other@test.com"));
        Task reloadTask = vm.EnsureLoadedCommand.ExecuteAsync(null);
        FakeGateway.RecommendationCall call2 = await gateway.WaitForRecommendationCallAsync(2);
        call2.Response.SetResult(new RecommendationsResultDto
        {
            Items = [CreateVacancy(Guid.NewGuid(), "Second", isSaved: false)],
            SavedCount = 2
        });
        await reloadTask;

        Assert.Equal(2, gateway.RecommendationCalls.Count);
        Assert.Equal("Second", vm.Recommendations[0].Title);
    }
}
