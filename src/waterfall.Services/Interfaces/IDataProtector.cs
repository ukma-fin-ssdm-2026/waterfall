// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Services.Interfaces;

/// <summary>
/// Оборотне шифрування чутливих рядків (SEC-001). Контракт лишається в Services,
/// реалізація з ключем — лише на сервері (src/api), бо Services поширюється на MAUI-клієнта.
/// </summary>
public interface IDataProtector
{
    /// <summary>Шифрує рядок; результат містить префікс версії та випадковий nonce.</summary>
    string Protect(string plaintext);

    /// <summary>Розшифровує рядок; застарілий відкритий текст повертає без змін (поки не виконано backfill).</summary>
    string? Unprotect(string? ciphertext);

    /// <summary>Чи виглядає значення як шифроване (префікс поточної версії).</summary>
    bool IsProtected(string? value);
}
