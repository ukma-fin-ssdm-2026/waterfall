// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Client.Interfaces;

namespace Waterfall.Client.Services;

/// <summary>
/// Сховище конфігурації BYOK ШІ в оперативній пам'яті (для тестів та fallback-конфігурацій).
/// </summary>
public sealed class InMemoryLocalAiConfigStore : ILocalAiConfigStore
{
    private Uri _baseUrl;
    private string _model;
    private string? _apiKey;

    public InMemoryLocalAiConfigStore(bool restrictRemoteCleartextHttp = false)
    {
        RestrictRemoteCleartextHttp = restrictRemoteCleartextHttp;
        _baseUrl = ApiEndpointUrl.EnsureTrailingSlash(new Uri(ILocalAiConfigStore.DefaultBaseUrl));
        _model = ILocalAiConfigStore.DefaultModel;
    }

    public Uri BaseUrl => _baseUrl;

    public string Model => _model;

    public bool RestrictRemoteCleartextHttp { get; }

    public bool HasApiKey => !string.IsNullOrWhiteSpace(_apiKey);

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_model) &&
        (HasApiKey || ApiEndpointUrl.IsAndroidCleartextAllowedHost(_baseUrl.Host));

    public event EventHandler? ConfigChanged;

    public Task EnsureLoadedAsync(CancellationToken ct = default) => Task.CompletedTask;

    public Task<string?> GetApiKeyAsync(CancellationToken ct = default) => Task.FromResult(_apiKey);

    public Task<(bool Succeeded, string? Error)> SaveAsync(
        string? rawBaseUrl,
        string? model,
        string? apiKey,
        CancellationToken ct = default)
    {
        if (!ApiEndpointUrl.TryNormalize(rawBaseUrl, RestrictRemoteCleartextHttp, out Uri? normalized, out string? urlError))
        {
            return Task.FromResult<(bool, string?)>((false, urlError));
        }

        string trimmedModel = model?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedModel))
        {
            return Task.FromResult<(bool, string?)>((false, "Вкажіть назву моделі (наприклад, openai/gpt-6-luna або anthropic/claude-haiku-5.5)."));
        }

        string? trimmedKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();
        string? effectiveKey = trimmedKey ?? _apiKey;
        if (string.IsNullOrWhiteSpace(effectiveKey) && !ApiEndpointUrl.IsAndroidCleartextAllowedHost(normalized!.Host))
        {
            return Task.FromResult<(bool, string?)>((false, "Введіть API-ключ для віддаленого провайдера ШІ."));
        }

        _baseUrl = normalized!;
        _model = trimmedModel;
        _apiKey = effectiveKey;
        ConfigChanged?.Invoke(this, EventArgs.Empty);
        return Task.FromResult<(bool, string?)>((true, null));
    }

    public Task ClearAsync(CancellationToken ct = default)
    {
        _baseUrl = ApiEndpointUrl.EnsureTrailingSlash(new Uri(ILocalAiConfigStore.DefaultBaseUrl));
        _model = ILocalAiConfigStore.DefaultModel;
        _apiKey = null;
        ConfigChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }
}
