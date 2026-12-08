using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Waterfall.Client.Collections;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.Vacancies;
using Waterfall.Client.Services;

namespace Waterfall.Client.ViewModels;

/// <summary>
/// Базова ViewModel із клієнтською пагінацією списку вакансій (<see cref="VacancyPager"/>) та ледачою матеріалізацією карток поточної сторінки.
/// </summary>
public abstract class PagedVacancyListViewModel : ObservableObject
{
    protected PagedVacancyListViewModel()
    {
        Pager = new VacancyPager(() => ShowCurrentPage());
        Pager.PropertyChanged += OnPagerPropertyChanged;
    }

    public VacancyPager Pager { get; }

    /// <summary>Поточна сторінка каталогу (нумерація з 1).</summary>
    public int CurrentPage
    {
        get => Pager.CurrentPage;
        set => Pager.CurrentPage = value;
    }

    public int TotalPages => Pager.TotalPages;

    public bool HasPreviousPage => Pager.HasPreviousPage;

    public bool HasNextPage => Pager.HasNextPage;

    /// <summary>Пейджер показуємо лише коли є що гортати.</summary>
    public bool IsPagerVisible => Pager.IsPagerVisible;

    public string PageText => Pager.PageText;

    public IRelayCommand FirstPageCommand => Pager.FirstPageCommand;

    public IRelayCommand PrevPageCommand => Pager.PrevPageCommand;

    public IRelayCommand NextPageCommand => Pager.NextPageCommand;

    public IRelayCommand LastPageCommand => Pager.LastPageCommand;

    public IRelayCommand<int> SetPageSizeCommand => Pager.SetPageSizeCommand;

    /// <summary>Виводить на екран лише поточну сторінку з уже відфільтрованого списку DTO.</summary>
    protected abstract void ShowCurrentPage();

    protected void DetachPager() => Pager.PropertyChanged -= OnPagerPropertyChanged;

    protected Task DismissPagedItemAsync(
        BulkObservableCollection<VacancyItemViewModel> vacancies,
        List<VacancyDto> filteredDtos,
        Guid vacancyId,
        Func<VacancyItemViewModel, bool> shouldDismiss,
        Action<int> updateCount,
        Func<VacancyDto, VacancyItemViewModel> createCard,
        string emptyPropertyName)
    {
        VacancyItemViewModel? item = vacancies.FirstOrDefault(v => v.Id == vacancyId);
        if (item is null)
        {
            return Task.CompletedTask;
        }

        return item.DismissAsync(
            () => shouldDismiss(item),
            () =>
            {
                int pageBefore = Pager.CurrentPage;
                filteredDtos.RemoveAll(dto => dto.Id == vacancyId);
                updateCount(filteredDtos.Count);
                Pager.UpdateTotalCount(filteredDtos.Count);

                // Оновлюємо видиму сторінку інкрементально (Remove/Add замість Reset), щоб CollectionView не скидав скрол угору.
                if (Pager.CurrentPage != pageBefore || !vacancies.Remove(item))
                {
                    ShowCurrentPage();
                    return;
                }

                item.Detach();

                (int skip, int take) = Pager.GetSlice(filteredDtos.Count);
                while (vacancies.Count < take)
                {
                    int nextIndex = skip + vacancies.Count;
                    if (nextIndex >= filteredDtos.Count)
                    {
                        break;
                    }

                    vacancies.Add(createCard(filteredDtos[nextIndex]));
                }

                OnPropertyChanged(emptyPropertyName);
            });
    }

    protected void MaterializeCurrentPage(
        IReadOnlyList<VacancyDto> filteredDtos,
        BulkObservableCollection<VacancyItemViewModel> vacancies,
        Func<VacancyDto, VacancyItemViewModel> createCard,
        IDistanceCalculatorService? distanceService,
        ref CancellationTokenSource? distancePrefetchCts,
        string emptyPropertyName)
    {
        (int skip, int take) = Pager.GetSlice(filteredDtos.Count);
        if (Pager.TotalPages == 0)
        {
            distancePrefetchCts?.Cancel();
            foreach (VacancyItemViewModel previous in vacancies)
            {
                previous.Detach();
            }

            vacancies.ReplaceAll([]);
            OnPropertyChanged(emptyPropertyName);
            return;
        }

        List<VacancyItemViewModel> page = new(take);
        for (int i = 0; i < take; i++)
        {
            page.Add(createCard(filteredDtos[skip + i]));
        }

        // Картки попередньої сторінки відпускаємо, щоб не тримати тисячі VM у памʼяті.
        foreach (VacancyItemViewModel previous in vacancies)
        {
            previous.Detach();
        }

        vacancies.ReplaceAll(page);
        OnPropertyChanged(emptyPropertyName);

        distancePrefetchCts?.Cancel();
        CancellationTokenSource prefetchCts = new();
        distancePrefetchCts = prefetchCts;
        _ = VacancyFilterEngine.PrefetchDistancesAsync(page, distanceService, prefetchCts.Token);
    }

    private void OnPagerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VacancyPager.CurrentPage)
            or nameof(VacancyPager.TotalPages)
            or nameof(VacancyPager.HasPreviousPage)
            or nameof(VacancyPager.HasNextPage)
            or nameof(VacancyPager.IsPagerVisible)
            or nameof(VacancyPager.PageText))
        {
            OnPropertyChanged(e.PropertyName);
        }
    }

    /// <summary>Чи дозволено картці зберігання: JobSeeker або гість (локально); Analyst/Admin — ні.</summary>
    protected static bool CanSaveForCards(bool canTrackViews, bool isUserLoggedIn) => canTrackViews || !isUserLoggedIn;

    /// <summary>Локально збережені id (включно з несинхронізованими) для об'єднання з серверним прапорцем.</summary>
    protected HashSet<Guid> LocalSavedIds { get; private set; } = [];

    /// <summary>Накладає локальний набір збережених на DTO (union: серверне «збережено» ніколи не знімається).</summary>
    protected VacancyDto ApplyLocalSaved(VacancyDto dto) =>
        dto.IsSaved || LocalSavedIds.Contains(dto.Id) ? dto with { IsSaved = true } : dto;

    /// <summary>
    /// Підтягує локально збережені id (включно з несинхронізованими) й позначає збереженими
    /// картки та DTO-списки. Тільки об'єднання (union): серверне «збережено» ніколи не знімається.
    /// </summary>
    protected async Task RefreshLocalSavedOverlayAsync(
        ILocalSavedVacancyStore? savedStore,
        ISavedFavoritesSyncService? favoritesSync,
        BulkObservableCollection<VacancyItemViewModel> vacancies,
        CancellationToken ct,
        params List<VacancyDto>[] dtoLists)
    {
        if (savedStore is null || favoritesSync is null)
        {
            return;
        }

        IReadOnlySet<Guid> ids;
        try
        {
            string ownerKey = await favoritesSync.ResolveOwnerKeyAsync(ct);
            ids = await savedStore.GetSavedVacancyIdsAsync(ownerKey, ct);
        }
        catch
        {
            return;
        }

        LocalSavedIds = [.. ids];
        foreach (VacancyItemViewModel item in vacancies)
        {
            if (LocalSavedIds.Contains(item.Id))
            {
                item.IsSaved = true;
            }
        }

        foreach (List<VacancyDto> list in dtoLists)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (!list[i].IsSaved && LocalSavedIds.Contains(list[i].Id))
                {
                    list[i] = list[i] with { IsSaved = true };
                }
            }
        }
    }
}
