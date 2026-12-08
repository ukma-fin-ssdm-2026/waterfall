// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Client.Interfaces;
using Waterfall.Client.Services;

namespace waterfall.UI.Services;

/// <summary>
/// Зберігає Base URL та модель BYOK ШІ у <see cref="Preferences.Default"/>,
/// а API-ключ — виключно у захищеному сховищі платформи (<see cref="ISecureStorage"/>).
/// </summary>
public sealed class SecureLocalAiConfigStore : ILocalAiConfigStore
{
    private const string BaseUrlKey = "waterfall_byok_ai_base_url";
    private const string ModelKey = "waterfall_byok_ai_model";
    private const string ApiKeyStorageKey = "waterfall_byok_ai_api_key";

    private readonly ISecureStorage _secureStorage;
    private readonly Lock _sync = new();
    private Uri _baseUrl;
    private string _model;
    private string? _cachedApiKey;
    private bool _keyLoaded;

    public SecureLocalAiConfigStore(ISecureStorage secureStorage, bool restrictRemoteCleartextHttp)
    {
        _secureStorage = secureStorage;
        RestrictRemoteCleartextHttp = restrictRemoteCleartextHttp;
        _baseUrl = LoadSavedBaseUrl();
        _model = LoadSavedModel();
    }

    public Uri BaseUrl
    {
        get
        {
            lock (_sync)
            {
                return _baseUrl;
            }
        }
    }

    public string Model
    {
        get
        {
            lock (_sync)
            {
                return _model;
            }
        }
    }

    public bool RestrictRemoteCleartextHttp { get; }

    public bool HasApiKey
    {
        get
        {
            lock (_sync)
            {
                return !string.IsNullOrWhiteSpace(_cachedApiKey);
            }
        }
    }

    public bool IsConfigured
    {
        get
        {
            lock (_sync)
            {
                return !string.IsNullOrWhiteSpace(_model) &&
                    (!string.IsNullOrWhiteSpace(_cachedApiKey) || ApiEndpointUrl.IsAndroidCleartextAllowedHost(_baseUrl.Host));
            }
        }
    }

    public event EventHandler? ConfigChanged;

    public async Task EnsureLoadedAsync(CancellationToken ct = default)
    {
        if (_keyLoaded)
        {
            return;
        }

        string? key = null;
        try
        {
            key = await _secureStorage.GetAsync(ApiKeyStorageKey);
        }
        catch
        {
            // Ignore SecureStorage errors in unsupported/unpackaged hosts.
        }

        lock (_sync)
        {
            _cachedApiKey = string.IsNullOrWhiteSpace(key) ? null : key.Trim();
            _keyLoaded = true;
        }
    }

    public async Task<string?> GetApiKeyAsync(CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        lock (_sync)
        {
            return _cachedApiKey;
        }
    }

    public async Task<(bool Succeeded, string? Error)> SaveAsync(
        string? rawBaseUrl,
        string? model,
        string? apiKey,
        CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);

        if (!ApiEndpointUrl.TryNormalize(rawBaseUrl, RestrictRemoteCleartextHttp, out Uri? normalized, out string? urlError))
        {
            return (false, urlError);
        }

        string trimmedModel = model?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedModel))
        {
            return (false, "Вкажіть назву моделі (наприклад, openai/gpt-6-luna або anthropic/claude-haiku-5.5).");
        }

        string? trimmedKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();
        string? existingKey;
        lock (_sync)
        {
            existingKey = _cachedApiKey;
        }

        string? effectiveKey = trimmedKey ?? existingKey;
        if (string.IsNullOrWhiteSpace(effectiveKey) && !ApiEndpointUrl.IsAndroidCleartextAllowedHost(normalized!.Host))
        {
            return (false, "Введіть API-ключ для віддаленого провайдера ШІ.");
        }

        if (trimmedKey is not null)
        {
            try
            {
                await _secureStorage.SetAsync(ApiKeyStorageKey, trimmedKey);
            }
            catch
            {
                // Keep key in memory for current session if SecureStorage is unavailable.
            }
        }

        PersistPreferences(normalized!, trimmedModel);

        lock (_sync)
        {
            _baseUrl = normalized!;
            _model = trimmedModel;
            _cachedApiKey = effectiveKey;
            _keyLoaded = true;
        }

        ConfigChanged?.Invoke(this, EventArgs.Empty);
        return (true, null);
    }

    public Task ClearAsync(CancellationToken ct = default)
    {
        try
        {
            _secureStorage.Remove(ApiKeyStorageKey);
        }
        catch
        {
            // Ignore SecureStorage errors.
        }

        try
        {
            Preferences.Default.Remove(BaseUrlKey);
            Preferences.Default.Remove(ModelKey);
        }
        catch
        {
            // Ignore Preferences errors.
        }

        lock (_sync)
        {
            _baseUrl = ApiEndpointUrl.EnsureTrailingSlash(new Uri(ILocalAiConfigStore.DefaultBaseUrl));
            _model = ILocalAiConfigStore.DefaultModel;
            _cachedApiKey = null;
            _keyLoaded = true;
        }

        ConfigChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    private Uri LoadSavedBaseUrl()
    {
        try
        {
            string? saved = Preferences.Default.Get<string?>(BaseUrlKey, null);
            if (!string.IsNullOrWhiteSpace(saved) &&
                ApiEndpointUrl.TryNormalize(saved, RestrictRemoteCleartextHttp, out Uri? parsed, out _))
            {
                return parsed!;
            }
        }
        catch
        {
            // Ignore Preferences errors.
        }

        return ApiEndpointUrl.EnsureTrailingSlash(new Uri(ILocalAiConfigStore.DefaultBaseUrl));
    }

    private static string LoadSavedModel()
    {
        try
        {
            string? saved = Preferences.Default.Get<string?>(ModelKey, null);
            if (!string.IsNullOrWhiteSpace(saved))
            {
                return saved.Trim();
            }
        }
        catch
        {
            // Ignore Preferences errors.
        }

        return ILocalAiConfigStore.DefaultModel;
    }

    private static void PersistPreferences(Uri baseUrl, string model)
    {
        try
        {
            Preferences.Default.Set(BaseUrlKey, baseUrl.AbsoluteUri);
            Preferences.Default.Set(ModelKey, model);
        }
        catch
        {
            // Ignore Preferences errors.
        }
    }
}
