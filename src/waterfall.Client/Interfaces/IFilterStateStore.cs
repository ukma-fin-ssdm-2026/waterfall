// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Client.Interfaces;

/// <summary>
/// Сховище активних фільтрів між запусками застосунку (REL-002).
/// Реалізація живе в UI-проєкті (Preferences), але сама модель і логіка — у клієнті, щоб бути тестованою в CI.
/// </summary>
public interface IFilterStateStore
{
    string? Get(string key);

    void Set(string key, string value);
}
