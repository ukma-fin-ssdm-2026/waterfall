// Імітація Preferences для тестів відновлення фільтрів (REL-002).

using Waterfall.Client.Interfaces;

namespace Waterfall.Client.Tests;

internal sealed class InMemoryFilterStateStore : IFilterStateStore
{
    public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

    public string? Get(string key) => Values.TryGetValue(key, out string? value) ? value : null;

    public void Set(string key, string value) => Values[key] = value;
}
