// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Collections.ObjectModel;
using System.ComponentModel;

namespace Waterfall.Client.Services;

/// <summary>
/// Спільні операції збереження/відновлення фільтрів для CatalogViewModel і DatabaseViewModel (REL-002).
/// Винесено окремо, щоб не дублювати однакові помічники в обох VM.
/// </summary>
internal static class FilterStateHelper
{
    public static void OnFilterPropertyChanged(
        bool isApplying,
        IReadOnlySet<string> persistedProperties,
        PropertyChangedEventArgs e,
        Action save)
    {
        if (!isApplying && e.PropertyName is not null && persistedProperties.Contains(e.PropertyName))
        {
            save();
        }
    }

    public static string Pick(string? value, IReadOnlyList<string> options, string fallback) =>
        value is not null && options.Contains(value, StringComparer.Ordinal) ? value : fallback;

    /// <summary>
    /// Динамічні переліки (категорії, міста) заповнюються після завантаження БД, тож на етапі відновлення
    /// перевіряємо значення лише якщо перелік уже відомий.
    /// </summary>
    public static string PickDynamic(string? value, IReadOnlyList<string> options, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback
        : options.Count > 1 && !options.Contains(value, StringComparer.Ordinal) ? fallback
        : value;

    public static void ReplaceWords(ObservableCollection<string> target, IEnumerable<string>? source)
    {
        target.Clear();
        if (source is null)
        {
            return;
        }

        foreach (string word in source.Where(w => !string.IsNullOrWhiteSpace(w)))
        {
            target.Add(word);
        }
    }
}
