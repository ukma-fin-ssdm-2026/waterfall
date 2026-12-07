// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Client.Interfaces;
using Waterfall.Client.Services;

namespace waterfall.UI.Services;

/// <summary>
/// Зберігає базову адресу Waterfall API у <see cref="Preferences.Default"/> між запусками.
/// Якщо користувацьку адресу не задано або вона пошкоджена — використовує типову адресу платформи.
/// </summary>
public sealed class PreferencesApiEndpointStore : IApiEndpointStore
{
    private const string PreferenceKey = "waterfall_api_base_url";

    private readonly Lock _sync = new();
    private Uri _baseAddress;

    public PreferencesApiEndpointStore(Uri defaultBaseAddress, bool restrictRemoteCleartextHttp)
    {
        ArgumentNullException.ThrowIfNull(defaultBaseAddress);
        DefaultBaseAddress = ApiEndpointUrl.EnsureTrailingSlash(defaultBaseAddress);
        RestrictRemoteCleartextHttp = restrictRemoteCleartextHttp;
        _baseAddress = LoadSavedOrDefault();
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

        Persist(ApiEndpointUrl.AreEquivalent(target, DefaultBaseAddress) ? null : target.AbsoluteUri);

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

        Persist(null);

        if (changed)
        {
            BaseAddressChanged?.Invoke(this, DefaultBaseAddress);
        }
    }

    private Uri LoadSavedOrDefault()
    {
        try
        {
            string? saved = Preferences.Default.Get<string?>(PreferenceKey, null);
            if (!string.IsNullOrWhiteSpace(saved) &&
                ApiEndpointUrl.TryNormalize(saved, RestrictRemoteCleartextHttp, out Uri? parsed, out _))
            {
                return parsed!;
            }
        }
        catch
        {
            // Ignore Preferences access errors in unsupported/unpackaged hosts.
        }

        return DefaultBaseAddress;
    }

    private static void Persist(string? value)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                Preferences.Default.Remove(PreferenceKey);
            }
            else
            {
                Preferences.Default.Set(PreferenceKey, value);
            }
        }
        catch
        {
            // Ignore Preferences persistence errors in unsupported/unpackaged hosts.
        }
    }
}
