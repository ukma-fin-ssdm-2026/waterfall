// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Client.Interfaces;

/// <summary>
/// Поточна базова адреса Waterfall API, яку можна змінювати під час роботи застосунку
/// без перезапуску (наприклад, для підключення до віддаленого сервера чи Cloudflare Tunnel).
/// </summary>
public interface IApiEndpointStore
{
    /// <summary>Активна базова адреса API (завжди закінчується на «/»).</summary>
    Uri BaseAddress { get; }

    /// <summary>Базова адреса за замовчуванням для поточної платформи (завжди закінчується на «/»).</summary>
    Uri DefaultBaseAddress { get; }

    /// <summary>Чи задано користувацьку адресу, відмінну від типової.</summary>
    bool IsCustom { get; }

    /// <summary>
    /// Чи заборонено незахищений HTTP для віддалених хостів (на Android
    /// network_security_config дозволяє cleartext лише для localhost і 10.0.2.2).
    /// </summary>
    bool RestrictRemoteCleartextHttp { get; }

    /// <summary>Чи увімкнено явний офлайн-режим (без підключення до Waterfall API).</summary>
    bool IsOfflineMode => false;

    /// <summary>Зручне відображення активної адреси без кінцевого «/».</summary>
    string DisplayBaseAddress => BaseAddress.AbsoluteUri.TrimEnd('/');

    /// <summary>Подія зміни активної базової адреси.</summary>
    event EventHandler<Uri>? BaseAddressChanged;

    /// <summary>Подія перемикання офлайн-режиму.</summary>
    event EventHandler<bool>? OfflineModeChanged;

    /// <summary>
    /// Валідує, нормалізує та зберігає нову адресу API.
    /// Повертає <see langword="true"/>, якщо адреса коректна; інакше <paramref name="error"/> містить причину.
    /// </summary>
    bool TrySetBaseAddress(string? rawUrl, out Uri? normalized, out string? error);

    /// <summary>Повертає базову адресу до значення за замовчуванням для платформи.</summary>
    void ResetToDefault();

    /// <summary>Вмикає або вимикає явний офлайн-режим.</summary>
    void SetOfflineMode(bool offline);
}
