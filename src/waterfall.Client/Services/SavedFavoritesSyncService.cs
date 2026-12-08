using System.Net;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using Waterfall.Client.Entities;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.SavedVacancies;
using Waterfall.Client.Models.Vacancies;
using Waterfall.Client.ViewModels;

namespace Waterfall.Client.Services;

/// <summary>
/// Двостороння best-effort синхронізація «Обраного»:
/// спочатку вивантажує локальні збереження, нотатки та tombstones (409/404 трактуються як успіх),
/// потім завантажує серверний список і зливає його без затирання локальних змін.
/// </summary>
public sealed class SavedFavoritesSyncService : ISavedFavoritesSyncService, IDisposable
{
    private readonly IHttpGatewayService _gateway;
    private readonly ILocalSavedVacancyStore _savedStore;
    private readonly ILocalVacancyStore? _localVacancyStore;
    private readonly IAuthTokenStore? _tokenStore;
    private readonly IMessenger? _messenger;
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private volatile bool _isSyncing;

    public SavedFavoritesSyncService(
        IHttpGatewayService gateway,
        ILocalSavedVacancyStore savedStore,
        ILocalVacancyStore? localVacancyStore = null,
        IAuthTokenStore? tokenStore = null,
        IMessenger? messenger = null)
    {
        _gateway = gateway;
        _savedStore = savedStore;
        _localVacancyStore = localVacancyStore;
        _tokenStore = tokenStore;
        _messenger = messenger;
    }

    public bool IsSyncing => _isSyncing;

    public async Task<string> ResolveOwnerKeyAsync(CancellationToken ct = default)
    {
        if (_tokenStore is null)
        {
            return ClientSavedVacancyDB.GuestOwnerKey;
        }

        string? token = await _tokenStore.GetTokenAsync(ct).ConfigureAwait(false);
        return ExtractOwnerKeyFromJwt(token);
    }

    public static string ExtractOwnerKeyFromJwt(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return ClientSavedVacancyDB.GuestOwnerKey;
        }

        string[] parts = token.Split('.');
        if (parts.Length < 2)
        {
            return ClientSavedVacancyDB.GuestOwnerKey;
        }

        try
        {
            string payload = parts[1].Replace('-', '+').Replace('_', '/');
            int mod = payload.Length % 4;
            if (mod > 0)
            {
                payload = payload.PadRight(payload.Length + (4 - mod), '=');
            }

            byte[] bytes = Convert.FromBase64String(payload);
            using JsonDocument doc = JsonDocument.Parse(Encoding.UTF8.GetString(bytes));
            if (doc.RootElement.TryGetProperty("sub", out JsonElement sub) && sub.ValueKind == JsonValueKind.String)
            {
                string? val = sub.GetString();
                if (!string.IsNullOrWhiteSpace(val))
                {
                    return val;
                }
            }

            if (doc.RootElement.TryGetProperty("nameid", out JsonElement nameId) && nameId.ValueKind == JsonValueKind.String)
            {
                string? val = nameId.GetString();
                if (!string.IsNullOrWhiteSpace(val))
                {
                    return val;
                }
            }
        }
        catch (FormatException)
        {
        }
        catch (JsonException)
        {
        }

        return ClientSavedVacancyDB.GuestOwnerKey;
    }

    public async Task<SavedFavoritesSyncResult> RekeyAndSyncGuestAsync(string userOwnerKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userOwnerKey)
            || string.Equals(userOwnerKey, ClientSavedVacancyDB.GuestOwnerKey, StringComparison.Ordinal))
        {
            return new SavedFavoritesSyncResult(false, ErrorMessage: "Некоректний ключ користувача.");
        }

        await _savedStore.RekeyGuestToUserAsync(userOwnerKey, ct).ConfigureAwait(false);
        return await SyncInternalAsync(userOwnerKey, ct).ConfigureAwait(false);
    }

    public async Task<SavedFavoritesSyncResult> SyncAsync(CancellationToken ct = default)
    {
        string ownerKey = await ResolveOwnerKeyAsync(ct).ConfigureAwait(false);
        if (string.Equals(ownerKey, ClientSavedVacancyDB.GuestOwnerKey, StringComparison.Ordinal))
        {
            return new SavedFavoritesSyncResult(false, ErrorMessage: "Потрібно увійти в обліковий запис.");
        }

        return await SyncInternalAsync(ownerKey, ct).ConfigureAwait(false);
    }

    private async Task<SavedFavoritesSyncResult> SyncInternalAsync(string ownerKey, CancellationToken ct)
    {
        await _syncLock.WaitAsync(ct).ConfigureAwait(false);
        _isSyncing = true;
        try
        {
            IReadOnlyList<ClientSavedVacancyDB> pending = await _savedStore.GetPendingAsync(ownerKey, ct).ConfigureAwait(false);

            int pushedSaves = 0;
            int pushedDeletes = 0;
            int failedCount = 0;
            List<Guid> syncedSaveIds = [];
            List<Guid> prunedDeleteIds = [];

            foreach (ClientSavedVacancyDB item in pending)
            {
                ct.ThrowIfCancellationRequested();
                if (item.IsDeleted)
                {
                    if (await TryPushDeleteAsync(item.VacancyId, ct).ConfigureAwait(false))
                    {
                        prunedDeleteIds.Add(item.VacancyId);
                        pushedDeletes++;
                    }
                    else
                    {
                        failedCount++;
                    }
                }
                else
                {
                    if (await TryPushSaveOrNotesAsync(item, ct).ConfigureAwait(false))
                    {
                        syncedSaveIds.Add(item.VacancyId);
                        pushedSaves++;
                    }
                    else
                    {
                        failedCount++;
                    }
                }
            }

            if (syncedSaveIds.Count > 0)
            {
                await _savedStore.MarkSyncedAsync(ownerKey, syncedSaveIds, ct).ConfigureAwait(false);
            }

            if (prunedDeleteIds.Count > 0)
            {
                await _savedStore.PruneTombstonesAsync(ownerKey, prunedDeleteIds, ct).ConfigureAwait(false);
            }

            IReadOnlyList<SavedVacancyDto> serverItems = await _gateway.GetSavedVacanciesAsync(ct).ConfigureAwait(false);

            if (_localVacancyStore is not null)
            {
                List<VacancyDto> serverVacancies = serverItems
                    .Where(s => s.Vacancy is not null)
                    .Select(s => s.Vacancy!)
                    .ToList();
                if (serverVacancies.Count > 0)
                {
                    await _localVacancyStore.SaveVacanciesAsync(serverVacancies, isSynced: true, ct).ConfigureAwait(false);
                }
            }

            (int added, int updated, int removed) = await _savedStore.UpsertFromServerAsync(ownerKey, serverItems, ct).ConfigureAwait(false);

            SavedFavoritesSyncResult result = new(
                Succeeded: failedCount == 0,
                PushedSaves: pushedSaves,
                PushedDeletes: pushedDeletes,
                PulledAdded: added,
                PulledUpdated: updated,
                PulledRemoved: removed,
                FailedCount: failedCount);

            if (pushedSaves > 0 || pushedDeletes > 0 || added > 0 || updated > 0 || removed > 0)
            {
                _messenger?.Send(new FavoritesSyncedMessage());
            }

            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            return new SavedFavoritesSyncResult(false, ErrorMessage: ex.Message);
        }
        finally
        {
            _isSyncing = false;
            _syncLock.Release();
        }
    }

    private async Task<bool> TryPushDeleteAsync(Guid vacancyId, CancellationToken ct)
    {
        try
        {
            await _gateway.UnsaveVacancyAsync(vacancyId, ct).ConfigureAwait(false);
            return true;
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // 404 при повторі DELETE означає, що запису вже немає на сервері
            return true;
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    private async Task<bool> TryPushSaveOrNotesAsync(ClientSavedVacancyDB item, CancellationToken ct)
    {
        try
        {
            await _gateway.SaveVacancyAsync(item.VacancyId, item.Notes, ct).ConfigureAwait(false);
            return true;
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            // 409: уже збережено на сервері — досилаємо актуальну нотатку (PUT)
            try
            {
                await _gateway.UpdateSavedNotesAsync(item.VacancyId, item.Notes, ct).ConfigureAwait(false);
                return true;
            }
            catch (Exception noteEx) when (noteEx is ApiException or HttpRequestException or TaskCanceledException)
            {
                return false;
            }
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    public void Dispose() => _syncLock.Dispose();
}
