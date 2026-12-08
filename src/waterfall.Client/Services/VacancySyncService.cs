// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Net;
using CommunityToolkit.Mvvm.Messaging;
using Waterfall.Client.Entities;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.Vacancies;
using Waterfall.Client.ViewModels;

namespace Waterfall.Client.Services;

/// <summary>
/// Реалізація двосторонньої синхронізації бази вакансій між локальною SQLite БД клієнта та сервером.
/// Підтримує пакетне вивантаження великої кількості офлайн-вакансій, дельта-синхронізацію за LastSyncedAt
/// та повну синхронізацію.
/// </summary>
public sealed class VacancySyncService : IVacancySyncService, IDisposable
{
    public const int UploadBatchSize = 500;

    private readonly IHttpGatewayService _gateway;
    private readonly ILocalVacancyStore _localStore;
    private readonly IMessenger? _messenger;
    private readonly IAuthTokenStore? _tokenStore;
    private readonly IApiEndpointStore? _endpoints;
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private volatile bool _isSyncing;
    private bool? _clientVacanciesAccepted;

    public VacancySyncService(
        IHttpGatewayService gateway,
        ILocalVacancyStore localStore,
        IMessenger? messenger = null,
        IAuthTokenStore? tokenStore = null,
        IApiEndpointStore? endpoints = null)
    {
        _gateway = gateway;
        _localStore = localStore;
        _messenger = messenger;
        _tokenStore = tokenStore;
        _endpoints = endpoints;
    }

    public bool IsSyncing => _isSyncing;

    public bool? ClientVacanciesAccepted => _clientVacanciesAccepted;

    public async Task<VacancySyncResult> SyncWithServerAsync(bool fullSync = false, CancellationToken ct = default)
    {
        await _syncLock.WaitAsync(ct);
        _isSyncing = true;
        try
        {
            if (_endpoints?.IsOfflineMode == true)
            {
                LocalVacancyStats offlineStats = await SafeGetStatsAsync();
                return new VacancySyncResult
                {
                    Succeeded = false,
                    TotalLocalVacancies = offlineStats.TotalCount,
                    SyncedAt = offlineStats.LastSyncedAt,
                    ClientVacanciesAccepted = _clientVacanciesAccepted,
                    ErrorMessage = "Увімкнено офлайн-режим (синхронізація з сервером призупинена)."
                };
            }

            if (_tokenStore is not null && string.IsNullOrWhiteSpace(await _tokenStore.GetTokenAsync(ct)))
            {
                LocalVacancyStats guestStats = await SafeGetStatsAsync();
                return CreateUnauthorizedResult(guestStats, "Потрібно увійти в обліковий запис.");
            }

            IReadOnlyList<ClientVacancyDB> unsynced = await _localStore.GetUnsyncedAsync(ct);
            DateTimeOffset? lastSyncedAt = fullSync ? null : await _localStore.GetLastSyncedAtAsync(ct);

            int totalUploaded = 0;
            int totalCreatedOnServer = 0;
            int totalUpdatedOnServer = 0;
            int totalDownloaded = 0;
            int totalAddedLocally = 0;
            int totalUpdatedLocally = 0;
            int totalServerVacancies = 0;
            DateTimeOffset serverTime = DateTimeOffset.UtcNow;

            List<VacancySyncItemDto> uploadItems = unsynced.Select(EfLocalVacancyStore.MapToSyncItem).ToList();

            // Сервер може не приймати вакансії клієнта (VacancySync:AcceptClientVacancies = false): тоді
            // не витрачаємо трафік на вивантаження й не позначаємо локальні зміни синхронізованими.
            bool uploadsAllowed = _clientVacanciesAccepted ?? true;
            if (!uploadsAllowed)
            {
                uploadItems = [];
            }

            bool? acceptedInResponse = null;

            // Навіть якщо локальних змін немає, виконуємо один запит синхронізації, щоб забрати нові серверні вакансії.
            int batchCount = Math.Max(1, (int)Math.Ceiling(uploadItems.Count / (double)UploadBatchSize));
            for (int batchIndex = 0; batchIndex < batchCount; batchIndex++)
            {
                bool isLastBatch = batchIndex == batchCount - 1;
                List<VacancySyncItemDto> chunk = uploadItems
                    .Skip(batchIndex * UploadBatchSize)
                    .Take(UploadBatchSize)
                    .ToList();

                VacancySyncRequestDto request = new()
                {
                    ClientVacancies = chunk,
                    // Повну/дельта вибірку з сервера забираємо на фінальному батчі, щоб не дублювати трафік
                    LastSyncedAt = isLastBatch ? lastSyncedAt : DateTimeOffset.UtcNow.AddMinutes(1),
                    FullSync = isLastBatch && (fullSync || lastSyncedAt is null)
                };

                VacancySyncResponseDto response = await _gateway.SyncVacanciesAsync(request, ct);
                // null у відповіді — старіший сервер без поля: поводимось як раніше, тобто вважаємо прийнятим
                bool batchAccepted = response.ClientVacanciesAccepted ?? true;
                acceptedInResponse = (acceptedInResponse ?? true) && batchAccepted;
                totalUploaded += response.ReceivedFromClient;
                totalCreatedOnServer += response.CreatedOnServer;
                totalUpdatedOnServer += response.UpdatedOnServer;
                totalServerVacancies = response.TotalServerVacancies;
                serverTime = response.ServerTime;

                // Позначаємо вивантаженими лише ті записи, які сервер справді прийняв
                if (chunk.Count > 0 && batchAccepted)
                {
                    await _localStore.MarkAsSyncedAsync(chunk.Select(c => c.Id), ct);
                }

                if (response.ServerVacancies is { Count: > 0 })
                {
                    totalDownloaded += response.ServerVacancies.Count;
                    (int added, int updated) = await _localStore.UpsertFromServerAsync(response.ServerVacancies, ct);
                    totalAddedLocally += added;
                    totalUpdatedLocally += updated;
                }
            }

            _clientVacanciesAccepted = acceptedInResponse;

            LocalVacancyStats stats = await _localStore.GetStatsAsync(ct);
            string summary = acceptedInResponse == false
                ? $"Отримано: {totalDownloaded} (нових локально: {totalAddedLocally}); локальні вакансії лишилися на пристрої: {stats.UnsyncedCount}"
                : $"Надіслано: {totalUploaded}, отримано: {totalDownloaded} (нових локально: {totalAddedLocally})";
            await _localStore.SetLastSyncedAtAsync(serverTime, summary, ct);

            VacancySyncResult result = new()
            {
                Succeeded = true,
                UploadedToServer = totalUploaded,
                CreatedOnServer = totalCreatedOnServer,
                UpdatedOnServer = totalUpdatedOnServer,
                DownloadedFromServer = totalDownloaded,
                AddedLocally = totalAddedLocally,
                UpdatedLocally = totalUpdatedLocally,
                TotalLocalVacancies = stats.TotalCount,
                TotalServerVacancies = totalServerVacancies,
                SyncedAt = serverTime,
                ClientVacanciesAccepted = acceptedInResponse
            };

            _messenger?.Send(new VacanciesSyncedMessage(result));
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            LocalVacancyStats stats = await SafeGetStatsAsync();
            return CreateUnauthorizedResult(stats, ex.Message);
        }
        catch (Exception ex)
        {
            LocalVacancyStats stats = await SafeGetStatsAsync();
            return new VacancySyncResult
            {
                Succeeded = false,
                TotalLocalVacancies = stats.TotalCount,
                SyncedAt = stats.LastSyncedAt,
                ClientVacanciesAccepted = _clientVacanciesAccepted,
                ErrorMessage = ex is ApiException apiEx ? apiEx.Message : $"Не вдалося синхронізувати базу: {ex.Message}"
            };
        }
        finally
        {
            _isSyncing = false;
            _syncLock.Release();
        }
    }

    private VacancySyncResult CreateUnauthorizedResult(LocalVacancyStats stats, string errorMessage) => new()
    {
        Succeeded = false,
        IsUnauthorized = true,
        TotalLocalVacancies = stats.TotalCount,
        SyncedAt = stats.LastSyncedAt,
        ClientVacanciesAccepted = _clientVacanciesAccepted,
        ErrorMessage = errorMessage
    };

    private async Task<LocalVacancyStats> SafeGetStatsAsync()
    {
        try
        {
            return await _localStore.GetStatsAsync(CancellationToken.None);
        }
        catch
        {
            return new LocalVacancyStats(0, 0, null);
        }
    }

    public void Dispose() => _syncLock.Dispose();
}
