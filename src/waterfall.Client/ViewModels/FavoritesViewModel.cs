// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Waterfall.Client.Collections;
using Waterfall.Client.Entities;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.SavedVacancies;

namespace Waterfall.Client.ViewModels;

/// <summary>
/// Вкладка «Обране»: збережені вакансії, найновіші зверху.
/// Перезавантажується при кожному відкритті вкладки (нові збереження з каталогу);
/// прибрана з «Обраного» вакансія (тут чи в каталозі) зникає зі списку одразу.
/// </summary>
public partial class FavoritesViewModel : ObservableObject
{
    private readonly IHttpGatewayService _gateway;
    private readonly IMessenger _messenger;
    private readonly IUrlLauncher? _urlLauncher;
    private readonly IDistanceCalculatorService? _distanceService;
    private readonly INavigationService? _navigation;
    private readonly ILocalSavedVacancyStore? _savedStore;
    private readonly ISavedFavoritesSyncService? _favoritesSync;
    private readonly ILocalVacancyStore? _localVacancyStore;
    private bool _isGuestOwner;
    private CancellationTokenSource? _loadCts;
    private bool _isDirty = true;

    public FavoritesViewModel(
        IHttpGatewayService gateway,
        IMessenger messenger,
        IUrlLauncher? urlLauncher = null,
        IDistanceCalculatorService? distanceService = null,
        INavigationService? navigation = null,
        ILocalSavedVacancyStore? savedStore = null,
        ISavedFavoritesSyncService? favoritesSync = null,
        ILocalVacancyStore? localVacancyStore = null)
    {
        _gateway = gateway;
        _messenger = messenger;
        _urlLauncher = urlLauncher;
        _distanceService = distanceService;
        _navigation = navigation;
        _savedStore = savedStore;
        _favoritesSync = favoritesSync;
        _localVacancyStore = localVacancyStore;

        messenger.Register<FavoritesViewModel, VacancySaveChangedMessage>(this, static (vm, message) =>
        {
            if (message.IsSaved)
            {
                VacancyItemViewModel? existing = vm.Vacancies.FirstOrDefault(v => v.Id == message.VacancyId);
                if (existing is not null)
                {
                    existing.IsSaved = true;
                    existing.IsDismissing = false;
                }

                vm._isDirty = true;
                _ = vm.RefreshUnsyncedFlagAsync();
                return; // Додані в каталозі чи оновлені нотатки з'являться при наступному відкритті вкладки.
            }

            foreach (VacancyItemViewModel item in vm.Vacancies.Where(v => v.Id == message.VacancyId).ToList())
            {
                item.IsSaved = false;
                _ = item.DismissAsync(
                    () => !item.IsSaved && vm.Vacancies.Contains(item),
                    () =>
                    {
                        item.Detach();
                        vm.Vacancies.Remove(item);
                        vm.OnCountChanged();
                    });
            }
        });

        messenger.Register<FavoritesViewModel, VacancyViewedMessage>(this, static (vm, message) =>
        {
            foreach (VacancyItemViewModel item in vm.Vacancies.Where(v => v.Id == message.VacancyId))
            {
                item.IsViewed = message.IsViewed;
            }
        });

        messenger.Register<FavoritesViewModel, UserAuthStateChangedMessage>(this, static (vm, message) =>
        {
            vm._isDirty = true;
            if (!message.IsLoggedIn)
            {
                foreach (VacancyItemViewModel item in vm._vacancies)
                {
                    item.Detach();
                }

                vm._vacancies.Clear();
                vm.HasLoaded = false;
                vm.OnCountChanged();
            }
        });

        // Фонова синхронізація змінила локальний стан — список вкладки треба оновити при відкритті,
        // а прапорець несинхронізованих — одразу.
        messenger.Register<FavoritesViewModel, FavoritesSyncedMessage>(this, static (vm, message) =>
        {
            _ = message;
            vm._isDirty = true;
            _ = vm.RefreshUnsyncedFlagAsync();
        });

        // Імпорт прогресу (FR-013) додає збережені на сервері — список вкладки треба оновити при відкритті.
        messenger.Register<FavoritesViewModel, UserProgressImportedMessage>(this, static (vm, message) =>
        {
            if (message.SavedImported > 0)
            {
                vm._isDirty = true;
            }
        });
    }

    private readonly BulkObservableCollection<VacancyItemViewModel> _vacancies = new();
    public ObservableCollection<VacancyItemViewModel> Vacancies => _vacancies;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool IsRefreshing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(ShowTotal))]
    public partial string? ErrorMessage { get; set; }

    /// <summary>
    /// Є локальні зміни, ще не підтверджені сервером. Вкладка показує одну підказку
    /// (гостю — увійти для синхронізації, авторизованому — дочекатися мережі).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SyncHintText))]
    public partial bool HasUnsyncedItems { get; set; }

    public string? SyncHintText => !HasUnsyncedItems
        ? null
        : _isGuestOwner
            ? "Обране ще не синхронізовано із сервером. Увійдіть, щоб синхронізувати."
            : "Є несинхронізовані зміни — вони надішлються автоматично, коли з'явиться мережа.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErrorActionText))]
    public partial bool RequiresLogin { get; private set; }

    public string ErrorActionText => RequiresLogin ? "Увійти" : "Повторити";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(ShowTotal))]
    public partial bool HasLoaded { get; private set; }

    public bool HasError => ErrorMessage is not null;

    /// <summary>
    /// Список завантажено, але збережених вакансій немає.
    /// </summary>
    public bool IsEmpty => HasLoaded && !IsLoading && ErrorMessage is null && Vacancies.Count == 0;

    public bool ShowTotal => HasLoaded && !HasError && Vacancies.Count > 0;

    public string TotalText => $"Збережено вакансій: {Vacancies.Count}";

    /// <summary>
    /// Відкриття вкладки / «Повторити»: завантажити актуальний список.
    /// Поточні картки лишаються на екрані, доки не прийде відповідь.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task EnsureLoadedAsync() => HasLoaded && !_isDirty
        ? Task.CompletedTask
        : LoadCoreAsync(showSpinner: !HasLoaded);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task LoadAsync() => LoadCoreAsync(showSpinner: !HasLoaded);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task HandleErrorActionAsync() => RequiresLogin && _navigation is not null
        ? _navigation.GoToLoginAsync()
        : LoadCoreAsync(showSpinner: !HasLoaded);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RefreshAsync()
    {
        try
        {
            await LoadCoreAsync(showSpinner: false);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    private async Task LoadCoreAsync(bool showSpinner)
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
            if (_savedStore is not null && _favoritesSync is not null)
            {
                await LoadLocalAsync(ct);
            }
            else
            {
                await LoadServerAsync(ct);
            }

            HasLoaded = true;
            _isDirty = false;
        }
        catch (ApiException ex) when (!ct.IsCancellationRequested)
        {
            RequiresLogin = ex.StatusCode == HttpStatusCode.Unauthorized;
            ErrorMessage = ex.Message;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            ErrorMessage = ex.Message;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Замінено новішим завантаженням.
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
                OnCountChanged();
            }
        }
    }

    /// <summary>
    /// Local-first завантаження: best-effort синхронізація (пропускається для гостя),
    /// потім картки будуються з локальної SQLite — вкладка працює повністю офлайн.
    /// </summary>
    private async Task LoadLocalAsync(CancellationToken ct)
    {
        string ownerKey = await _favoritesSync!.ResolveOwnerKeyAsync(ct);
        _isGuestOwner = string.Equals(ownerKey, ClientSavedVacancyDB.GuestOwnerKey, StringComparison.Ordinal);
        if (!_isGuestOwner)
        {
            try
            {
                await _favoritesSync.SyncAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Офлайн або частковий збій — показуємо локальний стан.
            }
        }

        IReadOnlyList<LocalSavedVacancyEntry> entries = await _savedStore!.GetByOwnerAsync(ownerKey, ct);
        HasUnsyncedItems = entries.Any(e => !e.Favorite.IsSynced);
        List<VacancyItemViewModel> cards = entries
            .Where(e => e.Vacancy is not null)
            .OrderByDescending(e => e.Favorite.SavedAt)
            .Select(entry => new VacancyItemViewModel(
                entry.Vacancy! with { IsSaved = true }, _gateway, _messenger, message => ErrorMessage = message, _urlLauncher, _distanceService,
                notes: entry.Favorite.Notes,
                savedStore: _savedStore, favoritesSync: _favoritesSync, localVacancyStore: _localVacancyStore))
            .ToList();
        foreach (VacancyItemViewModel previous in _vacancies)
        {
            previous.Detach();
        }

        _vacancies.ReplaceAll(cards);
    }

    private async Task LoadServerAsync(CancellationToken ct)
    {
        IReadOnlyList<SavedVacancyDto> saved = await _gateway.GetSavedVacanciesAsync(ct);
        List<VacancyItemViewModel> cards = saved
            .Where(s => s.Vacancy is not null)
            .OrderByDescending(s => s.SavedAt)
            .Select(entry => new VacancyItemViewModel(
                entry.Vacancy! with { IsSaved = true }, _gateway, _messenger, message => ErrorMessage = message, _urlLauncher, _distanceService,
                notes: entry.Notes))
            .ToList();
        foreach (VacancyItemViewModel previous in _vacancies)
        {
            previous.Detach();
        }

        _vacancies.ReplaceAll(cards);
    }

    private void OnCountChanged()
    {
        OnPropertyChanged(nameof(TotalText));
        OnPropertyChanged(nameof(ShowTotal));
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>
    /// Перечитує прапорець несинхронізованих змін із локального сховища (після toggle на вкладці
    /// або фонової синхронізації); повний список карток оновлюється при наступному відкритті.
    /// </summary>
    private async Task RefreshUnsyncedFlagAsync()
    {
        if (_savedStore is null || _favoritesSync is null)
        {
            return;
        }

        try
        {
            string ownerKey = await _favoritesSync.ResolveOwnerKeyAsync(CancellationToken.None);
            _isGuestOwner = string.Equals(ownerKey, ClientSavedVacancyDB.GuestOwnerKey, StringComparison.Ordinal);
            IReadOnlyList<LocalSavedVacancyEntry> entries = await _savedStore.GetByOwnerAsync(ownerKey, CancellationToken.None);
            HasUnsyncedItems = entries.Any(e => !e.Favorite.IsSynced);
        }
        catch
        {
            // Прапорець — лише підказка; провал не має ламати вкладку.
        }
    }
}
