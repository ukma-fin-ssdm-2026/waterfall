// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Client.Interfaces;

/// <summary>
/// Локальна конфігурація прямого (BYOK) ШІ-провайдера для офлайн-режиму:
/// OpenAI-сумісний Base URL, назва моделі та API-ключ (зберігається захищено).
/// </summary>
public interface ILocalAiConfigStore
{
    public const string DefaultBaseUrl = "https://openrouter.ai/api/v1";
    public const string DefaultModel = "openai/gpt-6-luna";

    /// <summary>Базова адреса OpenAI-сумісного API (завжди закінчується на «/»).</summary>
    Uri BaseUrl { get; }

    /// <summary>Адреса для відображення у UI без кінцевого «/».</summary>
    string DisplayBaseUrl => BaseUrl.AbsoluteUri.TrimEnd('/');

    /// <summary>Ідентифікатор моделі (наприклад, <c>openai/gpt-6-luna</c> або <c>anthropic/claude-haiku-5.5</c>).</summary>
    string Model { get; }

    /// <summary>Чи заборонено cleartext HTTP для віддалених хостів (на Android).</summary>
    bool RestrictRemoteCleartextHttp { get; }

    /// <summary>Чи збережено API-ключ у захищеному сховищі.</summary>
    bool HasApiKey { get; }

    /// <summary>Чи готова конфігурація до запитів (ключ збережено або локальний хост без ключа, і задано модель).</summary>
    bool IsConfigured { get; }

    /// <summary>Подія оновлення налаштувань BYOK ШІ.</summary>
    event EventHandler? ConfigChanged;

    /// <summary>Ініціалізує стан ключа із захищеного сховища (якщо ще не завантажено).</summary>
    Task EnsureLoadedAsync(CancellationToken ct = default);

    /// <summary>Повертає збережений API-ключ або <see langword="null"/>.</summary>
    Task<string?> GetApiKeyAsync(CancellationToken ct = default);

    /// <summary>
    /// Валідує та зберігає Base URL, модель і API-ключ.
    /// Якщо <paramref name="apiKey"/> порожній і вже є збережений ключ — лишає поточний ключ.
    /// Для локальних хостів (<c>localhost</c> / <c>10.0.2.2</c>, напр. Ollama) ключ не обов'язковий.
    /// </summary>
    Task<(bool Succeeded, string? Error)> SaveAsync(
        string? rawBaseUrl,
        string? model,
        string? apiKey,
        CancellationToken ct = default);

    /// <summary>Скидає URL і модель до значень за замовчуванням та видаляє збережений API-ключ.</summary>
    Task ClearAsync(CancellationToken ct = default);
}
