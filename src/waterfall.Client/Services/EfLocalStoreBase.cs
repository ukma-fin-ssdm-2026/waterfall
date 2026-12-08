// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Microsoft.EntityFrameworkCore;
using Waterfall.Client.Data;

namespace Waterfall.Client.Services;

/// <summary>
/// Спільна основа локальних SQLite-сховищ клієнта (`EfLocalVacancyStore`,
/// `EfLocalGeoCacheService`, `EfLocalSavedVacancyStore`): створення
/// <see cref="ClientWaterfallDbContext"/> з фабрики або файлу БД та одноразова ініціалізація схеми.
/// Прибирає дубльований блок конструкторів і `CreateContext` (див. звіт SonarQube Cloud, issue #217).
/// </summary>
public abstract class EfLocalStoreBase : IDisposable
{
    private readonly IDbContextFactory<ClientWaterfallDbContext>? _contextFactory;
    private readonly DbContextOptions<ClientWaterfallDbContext>? _options;

    protected EfLocalStoreBase(IDbContextFactory<ClientWaterfallDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    protected EfLocalStoreBase(string? databasePath = null)
    {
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

    protected ClientWaterfallDbContext CreateContext()
    {
        if (_contextFactory is not null)
        {
            return _contextFactory.CreateDbContext();
        }

        if (_options is not null)
        {
            return new ClientWaterfallDbContext(_options);
        }

        throw new InvalidOperationException("Неможливо створити контекст ClientWaterfallDbContext.");
    }

    protected async Task EnsureInitializedAsync(CancellationToken ct = default)
    {
        await using ClientWaterfallDbContext context = CreateContext();
        await ClientDatabaseBootstrapper.EnsureInitializedAsync(context, ct).ConfigureAwait(false);
    }

    protected async Task<ClientWaterfallDbContext> CreateInitializedContextAsync(CancellationToken ct = default)
    {
        ClientWaterfallDbContext context = CreateContext();
        await ClientDatabaseBootstrapper.EnsureInitializedAsync(context, ct).ConfigureAwait(false);
        return context;
    }

    public void Dispose()
    {
    }
}
