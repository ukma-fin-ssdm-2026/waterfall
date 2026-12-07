// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Client.Services;
using Waterfall.Client.ViewModels;

namespace waterfall.UI.Services;

/// <summary>
/// Підключає збереження форм пошуку на сайтах (REL-002) до того самого сховища Preferences,
/// що й фільтри каталогу (<see cref="PreferencesFilterStateStore"/>).
/// Attach викликається з кількох сторінок (CatalogPage на Windows, PhoneSectionHostPage на телефоні),
/// тож повторний виклик для того самого ViewModel нічого не робить.
/// </summary>
internal static class SiteSearchFilterPreferences
{
    private static SiteSearchFilterPersistence? _persistence;

    public static void Attach(CatalogViewModel viewModel)
    {
        if (ReferenceEquals(_persistence?.ViewModel, viewModel))
        {
            return;
        }

        _persistence?.Dispose();
        _persistence = SiteSearchFilterPersistence.Attach(viewModel, new PreferencesFilterStateStore());
    }
}
