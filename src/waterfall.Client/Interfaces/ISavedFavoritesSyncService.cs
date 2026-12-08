namespace Waterfall.Client.Interfaces;

public sealed record SavedFavoritesSyncResult(
    bool Succeeded,
    int PushedSaves = 0,
    int PushedDeletes = 0,
    int PulledAdded = 0,
    int PulledUpdated = 0,
    int PulledRemoved = 0,
    int FailedCount = 0,
    string? ErrorMessage = null);

/// <summary>
/// Синхронізація локального списку «Обраного» між клієнтською SQLite-базою та сервером.
/// </summary>
public interface ISavedFavoritesSyncService
{
    bool IsSyncing { get; }

    /// <summary>Повертає ключ власника для поточного стану авторизації (userId або "guest").</summary>
    Task<string> ResolveOwnerKeyAsync(CancellationToken ct = default);

    /// <summary>Вивантажує очікуючі локальні зміни на сервер і завантажує серверний знімок.</summary>
    Task<SavedFavoritesSyncResult> SyncAsync(CancellationToken ct = default);

    /// <summary>Переносить гостьові збереження на авторизованого користувача й одразу синхронізує їх.</summary>
    Task<SavedFavoritesSyncResult> RekeyAndSyncGuestAsync(string userOwnerKey, CancellationToken ct = default);
}
