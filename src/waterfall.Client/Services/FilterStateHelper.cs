// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.Filters;

namespace Waterfall.Client.Services;

/// <summary>
/// Спільні операції збереження/відновлення фільтрів для CatalogViewModel і DatabaseViewModel (REL-002).
/// Винесено окремо, щоб не дублювати однакові помічники в обох VM.
/// </summary>
internal static class FilterStateHelper
{
    /// <summary>
    /// Читає версійований знімок; пошкоджений JSON або застаріла версія дають null (VM лишає значення за замовчуванням).
    /// </summary>
    public static T? Read<T>(IFilterStateStore store, string key, JsonTypeInfo<T> typeInfo)
        where T : class, IFilterSnapshot
    {
        string? json = store.Get(key);
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            T? state = JsonSerializer.Deserialize(json, typeInfo);
            return state is null || state.Version != 1 ? null : state;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Підписує VM на зміни фільтрів і списків слів; під час відновлення модуль-прапорець блокує запис.</summary>
    public static void Attach(
        INotifyPropertyChanged viewModel,
        IReadOnlySet<string> persistedProperties,
        Func<bool> isApplying,
        Action save,
        ObservableCollection<string> whiteList,
        ObservableCollection<string> banList)
    {
        viewModel.PropertyChanged += (_, e) => OnFilterPropertyChanged(isApplying(), persistedProperties, e, save);
        whiteList.CollectionChanged += (_, _) => save();
        banList.CollectionChanged += (_, _) => save();
    }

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
