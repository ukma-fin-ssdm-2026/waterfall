// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.ComponentModel;
using System.Text.Json;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.SiteSearch;
using Waterfall.Client.ViewModels;

namespace Waterfall.Client.Services;

/// <summary>
/// REL-002 для панелі пошуку на сайтах: форми DOU, Work.ua, Djinni і Robota.ua записуються
/// в те саме сховище фільтрів (<see cref="IFilterStateStore"/>), що й локальні фільтри каталогу,
/// у момент зміни й відновлюються при наступному запуску, зокрема після аварійного завершення.
/// Окремий ключ: локальні фільтри каталогу зберігає сам CatalogViewModel, цей клас їх не чіпає.
/// </summary>
public sealed class SiteSearchFilterPersistence : IDisposable
{
    public const string StoreKey = "waterfall.filters.site-search";

    /// <summary>Довші рядки обрізаються: це захист від зіпсованого або підміненого файлу налаштувань.</summary>
    public const int MaxTextLength = 200;

    private static readonly HashSet<string> TrackedProperties =
        new(CatalogSiteFilterFields.All.Select(field => field.Name), StringComparer.Ordinal);

    private readonly CatalogViewModel _viewModel;
    private readonly IFilterStateStore _store;
    private bool _isRestoring;
    private bool _isDisposed;

    private SiteSearchFilterPersistence(CatalogViewModel viewModel, IFilterStateStore store)
    {
        _viewModel = viewModel;
        _store = store;
    }

    /// <summary>Відновлює збережені форми у <paramref name="viewModel"/> і далі записує кожну їхню зміну.</summary>
    public static SiteSearchFilterPersistence Attach(CatalogViewModel viewModel, IFilterStateStore store)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(store);

        SiteSearchFilterPersistence persistence = new(viewModel, store);
        persistence.Restore();
        viewModel.PropertyChanged += persistence.OnPropertyChanged;
        foreach (SelectableOption choice in AllChoices(viewModel))
        {
            choice.PropertyChanged += persistence.OnChoiceChanged;
        }

        return persistence;
    }

    public CatalogViewModel ViewModel => _viewModel;

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _viewModel.PropertyChanged -= OnPropertyChanged;
        foreach (SelectableOption choice in AllChoices(_viewModel))
        {
            choice.PropertyChanged -= OnChoiceChanged;
        }
    }

    /// <summary>Знімок поточних форм пошуку на сайтах.</summary>
    public static SiteSearchFilterState Capture(CatalogViewModel vm) => new()
    {
        Fields = CatalogSiteFilterFields.All.ToDictionary(field => field.Name, field => field.Get(vm), StringComparer.Ordinal),
        Choices = [.. AllChoices(vm).Where(choice => choice.IsSelected).Select(CatalogSiteFilterFields.ChoiceId)]
    };

    /// <summary>Рядок для сховища (source-generated JSON, працює й у trimmed-збірках).</summary>
    public static string Serialize(SiteSearchFilterState state) =>
        JsonSerializer.Serialize(state, ClientJsonContext.Default.SiteSearchFilterState);

    internal static string Clip(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= MaxTextLength ? value : value[..MaxTextLength];
    }

    private void Restore()
    {
        SiteSearchFilterState? state;
        try
        {
            // Зіпсований запис чи інша версія формату дають null: форми лишаються за замовчуванням
            state = FilterStateHelper.Read(_store, StoreKey, ClientJsonContext.Default.SiteSearchFilterState);
        }
        catch
        {
            // Недоступне сховище не повинне ламати запуск каталогу
            return;
        }

        if (state is null)
        {
            return;
        }

        _isRestoring = true;
        try
        {
            if (state.Fields is not null)
            {
                foreach (CatalogSiteFilterFields.Field field in CatalogSiteFilterFields.All)
                {
                    // Поле, якого немає в записі (старіша версія застосунку), лишається зі значенням за замовчуванням
                    if (state.Fields.TryGetValue(field.Name, out string? value) && value is not null)
                    {
                        field.Restore(_viewModel, value);
                    }
                }
            }

            HashSet<string> selected = new(state.Choices ?? [], StringComparer.Ordinal);
            foreach (SelectableOption choice in AllChoices(_viewModel))
            {
                choice.IsSelected = selected.Contains(CatalogSiteFilterFields.ChoiceId(choice));
            }
        }
        finally
        {
            _isRestoring = false;
        }
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not null && TrackedProperties.Contains(e.PropertyName))
        {
            SaveNow();
        }
    }

    private void OnChoiceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SelectableOption.IsSelected))
        {
            SaveNow();
        }
    }

    private void SaveNow()
    {
        if (_isRestoring || _isDisposed)
        {
            return;
        }

        try
        {
            _store.Set(StoreKey, Serialize(Capture(_viewModel)));
        }
        catch
        {
            // Недоступне сховище (непакований хост, повний диск) не повинне ламати роботу каталогу
        }
    }

    private static IEnumerable<SelectableOption> AllChoices(CatalogViewModel vm) =>
        CatalogSiteFilterFields.ChoiceGroups(vm).SelectMany(group => group);
}
