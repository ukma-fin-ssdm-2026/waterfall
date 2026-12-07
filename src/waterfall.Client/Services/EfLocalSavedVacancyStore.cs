using Microsoft.EntityFrameworkCore;
using Waterfall.Client.Data;
using Waterfall.Client.Entities;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.SavedVacancies;
using Waterfall.Client.Models.Vacancies;

namespace Waterfall.Client.Services;

/// <summary>
/// Реалізація <see cref="ILocalSavedVacancyStore"/> поверх EF Core SQLite (<see cref="ClientWaterfallDbContext"/>).
/// </summary>
public sealed class EfLocalSavedVacancyStore : ILocalSavedVacancyStore
{
    private readonly IDbContextFactory<ClientWaterfallDbContext>? _contextFactory;
    private readonly DbContextOptions<ClientWaterfallDbContext>? _options;
    private readonly TimeProvider _timeProvider;

    public EfLocalSavedVacancyStore(
        IDbContextFactory<ClientWaterfallDbContext> contextFactory,
        TimeProvider? timeProvider = null)
    {
        _contextFactory = contextFactory;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public EfLocalSavedVacancyStore(string? databasePath = null, TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;

        if (string.IsNullOrWhiteSpace(databasePath))
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string folder = Path.Combine(appData, "Waterfall");
            Directory.CreateDirectory(folder);
            databasePath = Path.Combine(folder, "waterfall_local.db");
        }
        else
        {
            string? dir = Path.GetDirectoryName(databasePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }

        _options = new DbContextOptionsBuilder<ClientWaterfallDbContext>()
            .UseSqlite($"Data Source={databasePath};Default Timeout=5")
            .Options;
    }

    private ClientWaterfallDbContext CreateContext()
    {
        if (_contextFactory is not null)
        {
            return _contextFactory.CreateDbContext();
        }

        if (_options is not null)
        {
            return new ClientWaterfallDbContext(_options);
        }

        throw new InvalidOperationException("EfLocalSavedVacancyStore не ініціалізовано: відсутній DbContext.");
    }

    private async Task<ClientWaterfallDbContext> CreateInitializedContextAsync(CancellationToken ct)
    {
        ClientWaterfallDbContext context = CreateContext();
        await ClientDatabaseBootstrapper.EnsureInitializedAsync(context, ct).ConfigureAwait(false);
        return context;
    }

    public async Task<IReadOnlyList<LocalSavedVacancyEntry>> GetByOwnerAsync(string ownerKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        await using ClientWaterfallDbContext db = await CreateInitializedContextAsync(ct).ConfigureAwait(false);

        List<ClientSavedVacancyDB> rows = (await db.SavedVacancies
            .AsNoTracking()
            .Where(s => s.OwnerKey == ownerKey && !s.IsDeleted)
            .ToListAsync(ct)
            .ConfigureAwait(false))
            .OrderByDescending(s => s.SavedAt)
            .ToList();

        if (rows.Count == 0)
        {
            return [];
        }

        List<Guid> vacancyIds = rows.Select(r => r.VacancyId).Distinct().ToList();
        Dictionary<Guid, VacancyDto> vacancies = (await db.Vacancies
            .AsNoTracking()
            .Where(v => vacancyIds.Contains(v.Id))
            .ToListAsync(ct)
            .ConfigureAwait(false))
            .ToDictionary(v => v.Id, EfLocalVacancyStore.MapToDto);

        return rows
            .Select(r => new LocalSavedVacancyEntry(r, vacancies.GetValueOrDefault(r.VacancyId)))
            .ToList();
    }

    public async Task<IReadOnlySet<Guid>> GetSavedVacancyIdsAsync(string ownerKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        await using ClientWaterfallDbContext db = await CreateInitializedContextAsync(ct).ConfigureAwait(false);

        List<Guid> ids = await db.SavedVacancies
            .AsNoTracking()
            .Where(s => s.OwnerKey == ownerKey && !s.IsDeleted)
            .Select(s => s.VacancyId)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return ids.ToHashSet();
    }

    public async Task<IReadOnlyList<ClientSavedVacancyDB>> GetPendingAsync(string ownerKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        await using ClientWaterfallDbContext db = await CreateInitializedContextAsync(ct).ConfigureAwait(false);

        return await db.SavedVacancies
            .AsNoTracking()
            .Where(s => s.OwnerKey == ownerKey && !s.IsSynced)
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    public async Task<int> CountActiveAsync(string ownerKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        await using ClientWaterfallDbContext db = await CreateInitializedContextAsync(ct).ConfigureAwait(false);

        return await db.SavedVacancies
            .AsNoTracking()
            .CountAsync(s => s.OwnerKey == ownerKey && !s.IsDeleted, ct)
            .ConfigureAwait(false);
    }

    public async Task<LocalSaveResult> UpsertLocalSaveAsync(
        string ownerKey,
        Guid vacancyId,
        string? notes = null,
        DateTimeOffset? savedAt = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        await using ClientWaterfallDbContext db = await CreateInitializedContextAsync(ct).ConfigureAwait(false);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        ClientSavedVacancyDB? existing = await db.SavedVacancies
            .FirstOrDefaultAsync(s => s.OwnerKey == ownerKey && s.VacancyId == vacancyId, ct)
            .ConfigureAwait(false);

        if (existing is null || existing.IsDeleted)
        {
            int activeCount = await db.SavedVacancies
                .CountAsync(s => s.OwnerKey == ownerKey && !s.IsDeleted, ct)
                .ConfigureAwait(false);

            if (activeCount >= ILocalSavedVacancyStore.MaxFavoritesCount)
            {
                return new LocalSaveResult(LocalSaveStatus.CapReached, null);
            }
        }

        string? normalizedNotes = NormalizeNotes(notes);
        if (existing is null)
        {
            existing = new ClientSavedVacancyDB
            {
                OwnerKey = ownerKey,
                VacancyId = vacancyId,
                Notes = normalizedNotes,
                SavedAt = savedAt ?? now,
                LocalUpdatedAt = now,
                IsSynced = false,
                IsDeleted = false
            };
            db.SavedVacancies.Add(existing);
        }
        else
        {
            if (existing.IsDeleted)
            {
                existing.SavedAt = savedAt ?? now;
            }
            else if (savedAt.HasValue)
            {
                existing.SavedAt = savedAt.Value;
            }

            if (notes is not null)
            {
                existing.Notes = normalizedNotes;
            }

            existing.IsDeleted = false;
            existing.IsSynced = false;
            existing.LocalUpdatedAt = now;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return new LocalSaveResult(LocalSaveStatus.Saved, existing);
    }

    public async Task<ClientSavedVacancyDB?> UpdateNotesAsync(
        string ownerKey,
        Guid vacancyId,
        string? notes,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        await using ClientWaterfallDbContext db = await CreateInitializedContextAsync(ct).ConfigureAwait(false);

        ClientSavedVacancyDB? existing = await db.SavedVacancies
            .FirstOrDefaultAsync(s => s.OwnerKey == ownerKey && s.VacancyId == vacancyId && !s.IsDeleted, ct)
            .ConfigureAwait(false);

        if (existing is null)
        {
            return null;
        }

        existing.Notes = NormalizeNotes(notes);
        existing.LocalUpdatedAt = _timeProvider.GetUtcNow();
        existing.IsSynced = false;

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return existing;
    }

    public async Task<bool> MarkDeletedAsync(string ownerKey, Guid vacancyId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        await using ClientWaterfallDbContext db = await CreateInitializedContextAsync(ct).ConfigureAwait(false);

        ClientSavedVacancyDB? existing = await db.SavedVacancies
            .FirstOrDefaultAsync(s => s.OwnerKey == ownerKey && s.VacancyId == vacancyId, ct)
            .ConfigureAwait(false);

        if (existing is null || existing.IsDeleted)
        {
            return false;
        }

        existing.IsDeleted = true;
        existing.IsSynced = false;
        existing.LocalUpdatedAt = _timeProvider.GetUtcNow();

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return true;
    }

    public async Task MarkSyncedAsync(string ownerKey, IEnumerable<Guid> vacancyIds, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        List<Guid> ids = vacancyIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        await using ClientWaterfallDbContext db = await CreateInitializedContextAsync(ct).ConfigureAwait(false);

        List<ClientSavedVacancyDB> rows = await db.SavedVacancies
            .Where(s => s.OwnerKey == ownerKey && !s.IsDeleted && ids.Contains(s.VacancyId))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        foreach (ClientSavedVacancyDB row in rows)
        {
            row.IsSynced = true;
        }

        if (rows.Count > 0)
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
    }

    public async Task PruneTombstonesAsync(string ownerKey, IEnumerable<Guid> vacancyIds, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        List<Guid> ids = vacancyIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        await using ClientWaterfallDbContext db = await CreateInitializedContextAsync(ct).ConfigureAwait(false);

        List<ClientSavedVacancyDB> tombstones = await db.SavedVacancies
            .Where(s => s.OwnerKey == ownerKey && s.IsDeleted && ids.Contains(s.VacancyId))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (tombstones.Count > 0)
        {
            db.SavedVacancies.RemoveRange(tombstones);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
    }

    public async Task<(int Added, int Updated, int Removed)> UpsertFromServerAsync(
        string ownerKey,
        IEnumerable<SavedVacancyDto> serverItems,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        ArgumentNullException.ThrowIfNull(serverItems);

        List<SavedVacancyDto> incoming = serverItems.ToList();
        await using ClientWaterfallDbContext db = await CreateInitializedContextAsync(ct).ConfigureAwait(false);

        Dictionary<Guid, ClientSavedVacancyDB> existingByVacancy = await db.SavedVacancies
            .Where(s => s.OwnerKey == ownerKey)
            .ToDictionaryAsync(s => s.VacancyId, ct)
            .ConfigureAwait(false);

        HashSet<Guid> serverIds = new(incoming.Count);
        int added = 0;
        int updated = 0;
        int removed = 0;

        foreach (SavedVacancyDto item in incoming)
        {
            serverIds.Add(item.VacancyId);
            string? normalizedNotes = NormalizeNotes(item.Notes);

            if (!existingByVacancy.TryGetValue(item.VacancyId, out ClientSavedVacancyDB? local))
            {
                db.SavedVacancies.Add(new ClientSavedVacancyDB
                {
                    OwnerKey = ownerKey,
                    VacancyId = item.VacancyId,
                    Notes = normalizedNotes,
                    SavedAt = item.SavedAt,
                    LocalUpdatedAt = item.SavedAt,
                    IsSynced = true,
                    IsDeleted = false
                });
                added++;
                continue;
            }

            // Очікуючі локальні дії (збереження, редагування нотатки або tombstone) завжди переважають
            if (!local.IsSynced)
            {
                continue;
            }

            if (local.Notes != normalizedNotes || local.SavedAt != item.SavedAt || local.IsDeleted)
            {
                local.Notes = normalizedNotes;
                local.SavedAt = item.SavedAt;
                local.LocalUpdatedAt = item.SavedAt;
                local.IsDeleted = false;
                updated++;
            }
        }

        // Видалення з боку сервера застосовуємо лише до "чистих" рядків без локальних змін
        foreach (ClientSavedVacancyDB local in existingByVacancy.Values)
        {
            if (local.IsSynced && !local.IsDeleted && !serverIds.Contains(local.VacancyId))
            {
                db.SavedVacancies.Remove(local);
                removed++;
            }
        }

        if (added > 0 || updated > 0 || removed > 0)
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        return (added, updated, removed);
    }

    public async Task<int> RekeyGuestToUserAsync(string userOwnerKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userOwnerKey);
        if (string.Equals(userOwnerKey, ClientSavedVacancyDB.GuestOwnerKey, StringComparison.Ordinal))
        {
            return 0;
        }

        await using ClientWaterfallDbContext db = await CreateInitializedContextAsync(ct).ConfigureAwait(false);

        List<ClientSavedVacancyDB> guestRows = await db.SavedVacancies
            .Where(s => s.OwnerKey == ClientSavedVacancyDB.GuestOwnerKey)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (guestRows.Count == 0)
        {
            return 0;
        }

        Dictionary<Guid, ClientSavedVacancyDB> userRows = await db.SavedVacancies
            .Where(s => s.OwnerKey == userOwnerKey)
            .ToDictionaryAsync(s => s.VacancyId, ct)
            .ConfigureAwait(false);

        int activeUserCount = userRows.Values.Count(r => !r.IsDeleted);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        int merged = 0;

        foreach (ClientSavedVacancyDB guest in guestRows.OrderByDescending(g => g.SavedAt))
        {
            if (userRows.TryGetValue(guest.VacancyId, out ClientSavedVacancyDB? existing))
            {
                // Дублікат: залишаємо найновіший SavedAt
                if (!guest.IsDeleted && (existing.IsDeleted || guest.SavedAt > existing.SavedAt))
                {
                    if (existing.IsDeleted && activeUserCount >= ILocalSavedVacancyStore.MaxFavoritesCount)
                    {
                        db.SavedVacancies.Remove(guest);
                        continue;
                    }

                    if (existing.IsDeleted)
                    {
                        activeUserCount++;
                    }

                    existing.Notes = guest.Notes ?? existing.Notes;
                    existing.SavedAt = guest.SavedAt;
                    existing.IsDeleted = false;
                    existing.IsSynced = false;
                    existing.LocalUpdatedAt = now;
                    merged++;
                }
            }
            else if (!guest.IsDeleted)
            {
                if (activeUserCount < ILocalSavedVacancyStore.MaxFavoritesCount)
                {
                    ClientSavedVacancyDB migrated = new()
                    {
                        OwnerKey = userOwnerKey,
                        VacancyId = guest.VacancyId,
                        Notes = guest.Notes,
                        SavedAt = guest.SavedAt,
                        LocalUpdatedAt = now,
                        IsSynced = false,
                        IsDeleted = false
                    };
                    db.SavedVacancies.Add(migrated);
                    userRows[guest.VacancyId] = migrated;
                    activeUserCount++;
                    merged++;
                }
            }

            db.SavedVacancies.Remove(guest);
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return merged;
    }

    private static string? NormalizeNotes(string? notes) =>
        string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
}
