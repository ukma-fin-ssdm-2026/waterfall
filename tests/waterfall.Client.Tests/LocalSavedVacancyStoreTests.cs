using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Waterfall.Client.Data;
using Waterfall.Client.Entities;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.SavedVacancies;
using Waterfall.Client.Services;

namespace Waterfall.Client.Tests;

/// <summary>
/// Тести <see cref="EfLocalSavedVacancyStore"/> та оновлення схеми <see cref="ClientDatabaseBootstrapper"/> до версії 6:
/// життєвий цикл tombstone, ліміт 500 без урахування tombstones, злиття гостьових записів та міграція зі старої заглушки.
/// </summary>
public sealed class LocalSavedVacancyStoreTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"wf-saved-store-{Guid.NewGuid():N}.db");
    private readonly EfLocalSavedVacancyStore _store;

    public LocalSavedVacancyStoreTests()
    {
        _store = new EfLocalSavedVacancyStore(_dbPath);
    }

    [Fact]
    public async Task Save_Unsave_Resave_CollapsesStateAndTombstoneLifecycle()
    {
        const string owner = "user-1";
        Guid vacancyId = Guid.NewGuid();

        LocalSaveResult saved = await _store.UpsertLocalSaveAsync(owner, vacancyId, "Перша нотатка");
        Assert.Equal(LocalSaveStatus.Saved, saved.Status);
        Assert.Equal(1, await _store.CountActiveAsync(owner));

        // Позначаємо видаленою (tombstone): зникає зі списку і лічильника, але лишається в pending
        bool marked = await _store.MarkDeletedAsync(owner, vacancyId);
        Assert.True(marked);
        Assert.Equal(0, await _store.CountActiveAsync(owner));
        Assert.Empty(await _store.GetByOwnerAsync(owner));

        IReadOnlyList<ClientSavedVacancyDB> pending = await _store.GetPendingAsync(owner);
        ClientSavedVacancyDB tombstone = Assert.Single(pending);
        Assert.True(tombstone.IsDeleted);
        Assert.False(tombstone.IsSynced);

        // Повторне збереження знімає tombstone без дубліката
        LocalSaveResult resaved = await _store.UpsertLocalSaveAsync(owner, vacancyId, "Оновлена");
        Assert.Equal(LocalSaveStatus.Saved, resaved.Status);
        Assert.Equal(1, await _store.CountActiveAsync(owner));
        Assert.Equal("Оновлена", Assert.Single(await _store.GetByOwnerAsync(owner)).Favorite.Notes);

        // Повне видалення tombstone після підтвердження сервером
        Assert.True(await _store.MarkDeletedAsync(owner, vacancyId));
        await _store.PruneTombstonesAsync(owner, [vacancyId]);
        Assert.Empty(await _store.GetPendingAsync(owner));
    }

    [Fact]
    public async Task Cap500_ExcludesTombstones_AndRejects501stSave()
    {
        const string owner = "user-cap";
        List<Guid> ids = Enumerable.Range(0, ILocalSavedVacancyStore.MaxFavoritesCount)
            .Select(_ => Guid.NewGuid())
            .ToList();

        foreach (Guid id in ids)
        {
            LocalSaveResult r = await _store.UpsertLocalSaveAsync(owner, id);
            Assert.Equal(LocalSaveStatus.Saved, r.Status);
        }

        Assert.Equal(ILocalSavedVacancyStore.MaxFavoritesCount, await _store.CountActiveAsync(owner));

        // 501-й запис блокується
        Guid extraId = Guid.NewGuid();
        LocalSaveResult blocked = await _store.UpsertLocalSaveAsync(owner, extraId);
        Assert.Equal(LocalSaveStatus.CapReached, blocked.Status);
        Assert.Equal(ILocalSavedVacancyStore.MaxFavoritesCount, await _store.CountActiveAsync(owner));

        // Після видалення одного запису (tombstone не рахується в ліміт) 501-й дозволяється
        Assert.True(await _store.MarkDeletedAsync(owner, ids[0]));
        Assert.Equal(ILocalSavedVacancyStore.MaxFavoritesCount - 1, await _store.CountActiveAsync(owner));

        LocalSaveResult allowed = await _store.UpsertLocalSaveAsync(owner, extraId);
        Assert.Equal(LocalSaveStatus.Saved, allowed.Status);
        Assert.Equal(ILocalSavedVacancyStore.MaxFavoritesCount, await _store.CountActiveAsync(owner));
    }

    [Fact]
    public async Task UpsertFromServer_PreservesPendingLocalActions_AndDeletesOnlyCleanRows()
    {
        const string owner = "user-merge";
        Guid cleanDeletedOnServer = Guid.NewGuid();
        Guid pendingLocalNote = Guid.NewGuid();
        Guid pendingLocalTombstone = Guid.NewGuid();
        Guid newFromServer = Guid.NewGuid();

        await _store.UpsertLocalSaveAsync(owner, cleanDeletedOnServer, "old");
        await _store.UpsertLocalSaveAsync(owner, pendingLocalNote, "server-note");
        await _store.UpsertLocalSaveAsync(owner, pendingLocalTombstone);
        await _store.MarkSyncedAsync(owner, [cleanDeletedOnServer, pendingLocalNote, pendingLocalTombstone]);

        await _store.UpdateNotesAsync(owner, pendingLocalNote, "local-edit");
        await _store.MarkDeletedAsync(owner, pendingLocalTombstone);

        (int added, int updated, int removed) = await _store.UpsertFromServerAsync(owner,
        [
            new SavedVacancyDto { VacancyId = pendingLocalNote, Notes = "server-override", SavedAt = DateTimeOffset.UtcNow },
            new SavedVacancyDto { VacancyId = pendingLocalTombstone, Notes = null, SavedAt = DateTimeOffset.UtcNow },
            new SavedVacancyDto { VacancyId = newFromServer, Notes = "fresh", SavedAt = DateTimeOffset.UtcNow }
        ]);

        Assert.Equal(1, added);
        Assert.Equal(0, updated);
        Assert.Equal(1, removed);

        IReadOnlyList<LocalSavedVacancyEntry> active = await _store.GetByOwnerAsync(owner);
        Assert.Equal(2, active.Count);
        Assert.Equal("local-edit", active.Single(x => x.Favorite.VacancyId == pendingLocalNote).Favorite.Notes);
        Assert.Contains(active, x => x.Favorite.VacancyId == newFromServer);
        Assert.DoesNotContain(active, x => x.Favorite.VacancyId == cleanDeletedOnServer);
        Assert.DoesNotContain(active, x => x.Favorite.VacancyId == pendingLocalTombstone);
    }

    [Fact]
    public async Task RekeyGuestToUser_CollapsesDuplicatesByNewestSavedAt()
    {
        const string userKey = "user-rekey";
        Guid sharedId = Guid.NewGuid();
        Guid guestOnlyId = Guid.NewGuid();

        DateTimeOffset older = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset newer = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

        await _store.UpsertLocalSaveAsync(userKey, sharedId, "user-old", older);
        await _store.MarkSyncedAsync(userKey, [sharedId]);

        await _store.UpsertLocalSaveAsync(ClientSavedVacancyDB.GuestOwnerKey, sharedId, "guest-new", newer);
        await _store.UpsertLocalSaveAsync(ClientSavedVacancyDB.GuestOwnerKey, guestOnlyId, "guest-only", newer);

        int merged = await _store.RekeyGuestToUserAsync(userKey);

        Assert.Equal(2, merged);
        Assert.Empty(await _store.GetByOwnerAsync(ClientSavedVacancyDB.GuestOwnerKey));
        IReadOnlyList<LocalSavedVacancyEntry> userItems = await _store.GetByOwnerAsync(userKey);
        Assert.Equal(2, userItems.Count);
        Assert.Equal("guest-new", userItems.Single(x => x.Favorite.VacancyId == sharedId).Favorite.Notes);
        Assert.All(userItems, x => Assert.False(x.Favorite.IsSynced));
    }

    [Fact]
    public async Task Bootstrapper_UpgradesLegacySavedVacanciesStubToV6()
    {
        string legacyPath = Path.Combine(Path.GetTempPath(), $"wf-legacy-{Guid.NewGuid():N}.db");
        try
        {
            await using (SqliteConnection conn = new($"Data Source={legacyPath}"))
            {
                await conn.OpenAsync();
                await using SqliteCommand cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE "Vacancies" ("Id" TEXT NOT NULL PRIMARY KEY, "Title" TEXT NOT NULL, "Company" TEXT NOT NULL, "Description" TEXT NOT NULL, "Category" TEXT NOT NULL, "Source" INTEGER NOT NULL, "SourceUrl" TEXT NOT NULL, "PublishedAt" INTEGER NOT NULL, "IsActive" INTEGER NOT NULL, "LastSeenAt" INTEGER NOT NULL, "WorkFormat" INTEGER NOT NULL, "IsSynced" INTEGER NOT NULL, "LocalUpdatedAt" INTEGER NOT NULL);
                    CREATE TABLE "SavedVacancies" ("Id" TEXT NOT NULL PRIMARY KEY, "VacancyId" TEXT NOT NULL, "UserId" TEXT NULL, "Notes" TEXT NULL, "SavedAt" INTEGER NOT NULL);
                    PRAGMA user_version = 5;
                    """;
                await cmd.ExecuteNonQueryAsync();
            }

            DbContextOptions<ClientWaterfallDbContext> options = new DbContextOptionsBuilder<ClientWaterfallDbContext>()
                .UseSqlite($"Data Source={legacyPath}")
                .Options;

            await using (ClientWaterfallDbContext ctx = new(options))
            {
                await ClientDatabaseBootstrapper.EnsureInitializedAsync(ctx);
            }

            await using (SqliteConnection conn = new($"Data Source={legacyPath}"))
            {
                await conn.OpenAsync();
                await using SqliteCommand verCmd = conn.CreateCommand();
                verCmd.CommandText = "PRAGMA user_version;";
                Assert.Equal(6L, Convert.ToInt64(await verCmd.ExecuteScalarAsync()));

                await using SqliteCommand colCmd = conn.CreateCommand();
                colCmd.CommandText = "PRAGMA table_info('SavedVacancies');";
                List<string> cols = [];
                await using SqliteDataReader reader = await colCmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    cols.Add(reader.GetString(1));
                }

                Assert.Contains("OwnerKey", cols);
                Assert.Contains("IsDeleted", cols);
                Assert.Contains("IsSynced", cols);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(legacyPath))
            {
                File.Delete(legacyPath);
            }
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    [Fact]
    public async Task MarkSynced_ClearsPending_AndIdsListReflectsActiveOnly()
    {
        const string owner = "user-1";
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        await _store.UpsertLocalSaveAsync(owner, first, "a");
        await _store.UpsertLocalSaveAsync(owner, second);

        Assert.Equal(2, await _store.CountActiveAsync(owner));
        Assert.Equal(2, (await _store.GetSavedVacancyIdsAsync(owner)).Count);

        await _store.MarkSyncedAsync(owner, [first]);

        IReadOnlyList<ClientSavedVacancyDB> pending = await _store.GetPendingAsync(owner);
        Assert.Equal(second, Assert.Single(pending).VacancyId);
        Assert.Contains(first, await _store.GetSavedVacancyIdsAsync(owner));
    }

    [Fact]
    public async Task UpdateNotes_MissingRow_ReturnsNull_AndKeepsPendingEmpty()
    {
        Assert.Null(await _store.UpdateNotesAsync("user-1", Guid.NewGuid(), "x"));
        Assert.Empty(await _store.GetPendingAsync("user-1"));
    }

    [Fact]
    public async Task RekeyGuestToUser_WithoutGuestRows_ReturnsZero()
    {
        await _store.UpsertLocalSaveAsync("user-1", Guid.NewGuid());

        Assert.Equal(0, await _store.RekeyGuestToUserAsync("user-1"));
    }

    [Fact]
    public async Task FactoryConstructedStore_RoundTrips_AndDisposes()
    {
        string factoryPath = Path.Combine(Path.GetTempPath(), $"wf-factory-{Guid.NewGuid():N}.db");
        try
        {
            FakeDbContextFactory factory = new(factoryPath);
            using EfLocalSavedVacancyStore store = new(factory);

            Guid id = Guid.NewGuid();
            await store.UpsertLocalSaveAsync("user-1", id);

            Assert.Equal(id, Assert.Single(await store.GetByOwnerAsync("user-1")).Favorite.VacancyId);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(factoryPath))
            {
                File.Delete(factoryPath);
            }
        }
    }

    private sealed class FakeDbContextFactory(string dbPath) : IDbContextFactory<ClientWaterfallDbContext>
    {
        public ClientWaterfallDbContext CreateDbContext()
        {
            DbContextOptions<ClientWaterfallDbContext> options = new DbContextOptionsBuilder<ClientWaterfallDbContext>()
                .UseSqlite($"Data Source={dbPath};Default Timeout=5")
                .Options;
            return new ClientWaterfallDbContext(options);
        }
    }
}
