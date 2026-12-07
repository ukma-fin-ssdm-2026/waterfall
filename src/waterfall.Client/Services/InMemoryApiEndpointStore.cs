// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Client.Interfaces;

namespace Waterfall.Client.Services;

/// <summary>
/// Сховище базової адреси API в оперативній пам'яті (використовується як стандартне в DI та тестах).
/// </summary>
public sealed class InMemoryApiEndpointStore : IApiEndpointStore
{
    private readonly Lock _sync = new();
    private Uri _baseAddress;

    public InMemoryApiEndpointStore(Uri defaultBaseAddress, bool restrictRemoteCleartextHttp = false)
    {
        ArgumentNullException.ThrowIfNull(defaultBaseAddress);
        DefaultBaseAddress = ApiEndpointUrl.EnsureTrailingSlash(defaultBaseAddress);
        _baseAddress = DefaultBaseAddress;
        RestrictRemoteCleartextHttp = restrictRemoteCleartextHttp;
    }

    public Uri BaseAddress
    {
        get
        {
            lock (_sync)
            {
                return _baseAddress;
            }
        }
    }

    public Uri DefaultBaseAddress { get; }

    public bool IsCustom => !ApiEndpointUrl.AreEquivalent(BaseAddress, DefaultBaseAddress);

    public bool RestrictRemoteCleartextHttp { get; }

    public event EventHandler<Uri>? BaseAddressChanged;

    public bool TrySetBaseAddress(string? rawUrl, out Uri? normalized, out string? error)
    {
        if (!ApiEndpointUrl.TryNormalize(rawUrl, RestrictRemoteCleartextHttp, out normalized, out error))
        {
            return false;
        }

        Uri target = normalized!;
        bool changed;
        lock (_sync)
        {
            changed = !ApiEndpointUrl.AreEquivalent(_baseAddress, target);
            _baseAddress = target;
        }

        if (changed)
        {
            BaseAddressChanged?.Invoke(this, target);
        }

        return true;
    }

    public void ResetToDefault()
    {
        bool changed;
        lock (_sync)
        {
            changed = !ApiEndpointUrl.AreEquivalent(_baseAddress, DefaultBaseAddress);
            _baseAddress = DefaultBaseAddress;
        }

        if (changed)
        {
            BaseAddressChanged?.Invoke(this, DefaultBaseAddress);
        }
    }
}
