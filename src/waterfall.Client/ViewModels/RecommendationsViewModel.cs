// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Waterfall.Client.Collections;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.Vacancies;

namespace Waterfall.Client.ViewModels;

/// <summary>
/// Вкладка «Рекомендації» (FR-006, US-004): персоналізовані вакансії на основі збережених вакансій та історії пошуків.
/// </summary>
public partial class RecommendationsViewModel : ObservableObject
{
    private const string InitialBasisText = "Збережіть або перегляньте кілька вакансій, щоб отримати персоналізовані рекомендації";

    private readonly IHttpGatewayService _gateway;
    private readonly IMessenger _messenger;
    private readonly IUrlLauncher? _urlLauncher;
    private readonly IDistanceCalculatorService? _distanceService;
    private readonly INavigationService? _navigation;
    private CancellationTokenSource? _loadCts;
    private bool _isDirty = true;

    public RecommendationsViewModel(
        IHttpGatewayService gateway,
        IMessenger messenger,
        IUrlLauncher? urlLauncher = null,
        IDistanceCalculatorService? distanceService = null,
        INavigationService? navigation = null)
    {
        _gateway = gateway;
        _messenger = messenger;
        _urlLauncher = urlLauncher;
        _distanceService = distanceService;
        _navigation = navigation;

        _messenger.Register<RecommendationsViewModel, VacancySaveChangedMessage>(this, static (vm, message) =>
        {
            if (message.IsSaved)
            {
                foreach (VacancyItemViewModel item in vm.Recommendations.Where(v => v.Id == message.VacancyId).ToList())
                {
                    item.Detach();
                    vm.Recommendations.Remove(item);
                }
            }

            if (vm.HasLoaded)
            {
                _ = vm.LoadRecommendationsInternalAsync(showSpinner: false);
            }
        });

        _messenger.Register<RecommendationsViewModel, VacancyViewedMessage>(this, static (vm, message) =>
        {
            foreach (VacancyItemViewModel item in vm.Recommendations.Where(v => v.Id == message.VacancyId))
            {
                item.IsViewed = message.IsViewed;
            }
        });

        _messenger.Register<RecommendationsViewModel, UserAuthStateChangedMessage>(this, static (vm, message) =>
        {
            vm._isDirty = true;
            if (!message.IsLoggedIn)
            {
                foreach (VacancyItemViewModel item in vm._recommendations)
                {
                    item.Detach();
                }

                vm._recommendations.Clear();
                vm.HasLoaded = false;
                vm.SavedCount = 0;
                vm.RecommendedBasisText = InitialBasisText;
                vm.OnPropertyChanged(nameof(IsEmpty));
            }
        });
    }

    private readonly BulkObservableCollection<VacancyItemViewModel> _recommendations = new();
    public ObservableCollection<VacancyItemViewModel> Recommendations => _recommendations;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool IsRefreshing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErrorActionText))]
    public partial bool RequiresLogin { get; private set; }

    public string ErrorActionText => RequiresLogin ? "Увійти" : "Повторити";

    [ObservableProperty]
    public partial string RecommendedBasisText { get; set; } = InitialBasisText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyDescription))]
    public partial int SavedCount { get; private set; }

    /// <summary>Скільки недавніх переглядів враховано при підборі (FR-006/US-004).</summary>
    [ObservableProperty]
    public partial int ViewCount { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasLoaded { get; private set; }

    public bool HasError => ErrorMessage is not null;

    /// <summary>
    /// Повідомлення за US-004 AC-2: якщо немає збережень або нових рекомендацій.
    /// </summary>
    public bool IsEmpty => HasLoaded && !IsLoading && ErrorMessage is null && Recommendations.Count == 0;

    public string EmptyTitle => SavedCount == 0 && ViewCount == 0
        ? "Ще немає збережених вакансій"
        : "Нових рекомендацій поки немає";

    public string EmptyDescription => SavedCount == 0 && ViewCount == 0
        ? "Почніть зберігати цікаві вакансії в каталозі (натисніть ♡), і ми автоматично підберемо для вас персоналізовані пропозиції"
        : "Ви вже переглянули або зберегли всі підходящі пропозиції — зазирніть у каталог після його оновлення";

    [RelayCommand(AllowConcurrentExecutions = true)]
    public Task EnsureLoadedAsync() => HasLoaded && !_isDirty
        ? Task.CompletedTask
        : LoadRecommendationsInternalAsync(showSpinner: !HasLoaded);

    [RelayCommand(AllowConcurrentExecutions = true)]
    public Task LoadRecommendationsAsync() => LoadRecommendationsInternalAsync(showSpinner: !HasLoaded);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task HandleErrorActionAsync() => RequiresLogin && _navigation is not null
        ? _navigation.GoToLoginAsync()
        : LoadRecommendationsInternalAsync(showSpinner: !HasLoaded);

    private async Task LoadRecommendationsInternalAsync(bool showSpinner)
    {
        _loadCts?.Cancel();
        CancellationTokenSource cts = new();
        _loadCts = cts;
        CancellationToken ct = cts.Token;

        ErrorMessage = null;
        RequiresLogin = false;
        IsLoading = showSpinner;
        try
        {
            RecommendationsResultDto result = await _gateway.GetRecommendationsAsync(ct: ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            SavedCount = result.SavedCount;
            ViewCount = result.ViewCount;
            RecommendedBasisText = FormatBasisText(result);

            List<VacancyItemViewModel> cards = result.Items
                .Where(v => !v.IsSaved)
                .Select(vacancy => new VacancyItemViewModel(
                    vacancy, _gateway, _messenger, msg => ErrorMessage = msg, _urlLauncher, _distanceService))
                .ToList();
            foreach (VacancyItemViewModel previous in _recommendations)
            {
                previous.Detach();
            }

            _recommendations.ReplaceAll(cards);

            HasLoaded = true;
            _isDirty = false;
        }
        catch (ApiException ex) when (!ct.IsCancellationRequested)
        {
            RequiresLogin = ex.StatusCode == HttpStatusCode.Unauthorized;
            ErrorMessage = ex.Message;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
         
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
                IsRefreshing = false;
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RefreshAsync()
    {
        try
        {
            await LoadRecommendationsInternalAsync(showSpinner: false);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    private static string FormatBasisText(RecommendationsResultDto result)
    {
        if (result.SavedCount <= 0 && result.ViewCount <= 0)
        {
            return InitialBasisText;
        }

        string keywords = string.Join(", ", result.BasisKeywords);
        string searches = string.Join(", ", result.BasisSearches);

        // Варіанти зі збереженнями лишаються незмінними: перегляди лише додають нові формулювання.
        if (result.ViewCount <= 0)
        {
            if (!string.IsNullOrEmpty(keywords) && !string.IsNullOrEmpty(searches))
            {
                return $"Підібрано на основі збережених вакансій ({keywords}) та пошуків ({searches})";
            }

            if (!string.IsNullOrEmpty(keywords))
            {
                return $"Підібрано на основі ваших збережених вакансій ({keywords})";
            }

            if (!string.IsNullOrEmpty(searches))
            {
                return $"Підібрано на основі ваших збережених вакансій та пошуків ({searches})";
            }

            return $"Підібрано на основі {result.SavedCount} збережених вакансій";
        }

        string basis = result.SavedCount > 0
            ? $"{result.SavedCount} збережених та {result.ViewCount} переглянутих вакансій"
            : $"{result.ViewCount} переглянутих вакансій";
        List<string> details = [];
        if (!string.IsNullOrEmpty(keywords))
        {
            details.Add($"ключові слова: {keywords}");
        }

        if (!string.IsNullOrEmpty(searches))
        {
            details.Add($"пошуки: {searches}");
        }

        return details.Count == 0
            ? $"Підібрано на основі {basis}"
            : $"Підібрано на основі {basis} ({string.Join("; ", details)})";
    }
}
