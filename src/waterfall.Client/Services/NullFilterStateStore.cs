// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Client.Interfaces;

namespace Waterfall.Client.Services;

/// <summary>
/// Запасне сховище для VM, які створюються без UI (юніт-тести, design-time): нічого не зберігає.
/// </summary>
internal sealed class NullFilterStateStore : IFilterStateStore
{
    public static readonly NullFilterStateStore Instance = new();

    private NullFilterStateStore()
    {
    }

    public string? Get(string key) => null;

    public void Set(string key, string value)
    {
    }
}
