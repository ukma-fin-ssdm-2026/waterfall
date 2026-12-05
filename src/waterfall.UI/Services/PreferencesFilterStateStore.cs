// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Client.Interfaces;

namespace waterfall.UI.Services;

/// <summary>
/// Зберігає знімки фільтрів у нативних налаштуваннях пристрою (REL-002).
/// Один ключ на вкладку; самі дані серіалізує клієнтський шар через AOT-безпечний JsonSerializerContext.
/// </summary>
internal sealed class PreferencesFilterStateStore : IFilterStateStore
{
    public string? Get(string key) => Preferences.Default.Get<string?>(key, defaultValue: null);

    public void Set(string key, string value) => Preferences.Default.Set(key, value);
}
