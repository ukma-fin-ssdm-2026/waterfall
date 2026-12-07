using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Waterfall.Api.Models.Admin;
using Waterfall.Api.Services;
using Waterfall.Repository.Data;
using Waterfall.Repository.Entities;

namespace Waterfall.Api.Tests;

/// <summary>
/// Тести <see cref="EfSystemSettingsStore"/> на SQLite у пам'яті:
/// початкове сідування, одноразовий імпорт застарілого appsettings.Admin.json,
/// round-trip збереження, сповіщення reload-токена конфігурації та межі валідації.
/// </summary>
public sealed class EfSystemSettingsStoreTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _services;
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "wf-ef-settings-" + Guid.NewGuid().ToString("N"));

    public EfSystemSettingsStoreTests()
    {
        Directory.CreateDirectory(_tempDir);
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        ServiceCollection services = new();
        services.AddDbContext<WaterfallDbContext>(o => o.UseSqlite(_connection));
        _services = services.BuildServiceProvider();

        using IServiceScope scope = _services.CreateScope();
        scope.ServiceProvider.GetRequiredService<WaterfallDbContext>().Database.EnsureCreated();
    }

    [Fact]
    public async Task InitializeAsync_EmptyDb_SeedsFromAppSettingsDefaults()
    {
        IConfigurationRoot config = BuildConfig();
        EfSystemSettingsStore store = CreateStore(config);

        await store.InitializeAsync(Path.Combine(_tempDir, "missing.json"));

        SystemSettingsDto dto = store.Get();
        Assert.False(dto.BackgroundParsingEnabled);
        Assert.Equal(TimeSpan.FromMinutes(30), dto.Interval);
        Assert.Equal(2, dto.DjinniPages);
        Assert.Equal(3, dto.WorkUaPages);
        Assert.Equal(1, dto.RobotaUaPages);
        Assert.Equal(1, dto.DouPages);
        Assert.Equal(TimeSpan.FromSeconds(2), dto.RequestDelay);
    }

    [Fact]
    public async Task InitializeAsync_EmptyDbWithLegacyAdminJson_ImportsOnce_AndDbWinsOnRestart()
    {
        string legacyPath = Path.Combine(_tempDir, EfSystemSettingsStore.LegacyFileName);
        await File.WriteAllTextAsync(legacyPath, """
            {
              "Ingestion": {
                "Enabled": true,
                "Interval": "02:00:00",
                "DjinniPages": 4
              }
            }
            """);

        IConfigurationRoot config1 = BuildConfig();
        EfSystemSettingsStore store1 = CreateStore(config1);
        await store1.InitializeAsync(legacyPath);

        SystemSettingsDto imported = store1.Get();
        Assert.True(imported.BackgroundParsingEnabled);
        Assert.Equal(TimeSpan.FromHours(2), imported.Interval);
        Assert.Equal(4, imported.DjinniPages);
        Assert.True(config1.GetValue<bool>("Ingestion:Enabled"));

        // Оновлюємо в БД і перезапускаємо сховище: рядок БД має переважити старий JSON
        await store1.UpdateAsync(new UpdateSystemSettingsRequest
        {
            BackgroundParsingEnabled = false,
            Interval = TimeSpan.FromHours(6),
            DjinniPages = 4,
            WorkUaPages = 1,
            RobotaUaPages = 1,
            DouPages = 1,
            RequestDelay = TimeSpan.FromSeconds(2)
        }, modifiedBy: "admin@waterfall.test");

        IConfigurationRoot config2 = BuildConfig();
        EfSystemSettingsStore store2 = CreateStore(config2);
        await store2.InitializeAsync(legacyPath);

        SystemSettingsDto afterRestart = store2.Get();
        Assert.False(afterRestart.BackgroundParsingEnabled);
        Assert.Equal(TimeSpan.FromHours(6), afterRestart.Interval);
        Assert.False(config2.GetValue<bool>("Ingestion:Enabled"));
        Assert.Equal(TimeSpan.FromHours(6), config2.GetValue<TimeSpan>("Ingestion:Interval"));
    }

    [Fact]
    public async Task Get_EmptyDbWithoutInitialize_ReturnsAppSettingsDefaults()
    {
        EfSystemSettingsStore store = CreateStore(BuildConfig());

        SystemSettingsDto dto = store.Get();

        Assert.False(dto.BackgroundParsingEnabled);
        Assert.Equal(TimeSpan.FromMinutes(30), dto.Interval);
        Assert.Equal(2, dto.DjinniPages);
    }

    [Fact]
    public async Task UpdateAsync_EmptyDbWithoutInitialize_CreatesRowFromConfigDefaults()
    {
        EfSystemSettingsStore store = CreateStore(BuildConfig());

        SystemSettingsDto updated = await store.UpdateAsync(new UpdateSystemSettingsRequest
        {
            BackgroundParsingEnabled = true,
            Interval = TimeSpan.FromHours(1),
            DjinniPages = 2,
            WorkUaPages = 3,
            RobotaUaPages = 1,
            DouPages = 1,
            RequestDelay = TimeSpan.FromSeconds(2)
        });

        Assert.True(updated.BackgroundParsingEnabled);
        Assert.Equal(TimeSpan.FromHours(1), updated.Interval);
        Assert.Equal(2, updated.DjinniPages);

        using IServiceScope scope = _services.CreateScope();
        WaterfallDbContext db = scope.ServiceProvider.GetRequiredService<WaterfallDbContext>();
        Assert.Single(db.SystemSettings);
    }

    [Fact]
    public async Task InitializeAsync_LegacyJsonWithAllFields_ImportsEverything()
    {
        string legacyPath = Path.Combine(_tempDir, EfSystemSettingsStore.LegacyFileName);
        await File.WriteAllTextAsync(legacyPath, """
            {
              "Ingestion": {
                "Enabled": true,
                "Interval": "01:00:00",
                "DjinniPages": 4,
                "WorkUaPages": 5,
                "RobotaUaPages": 2,
                "DouPages": 3,
                "RequestDelay": "00:00:05"
              }
            }
            """);

        EfSystemSettingsStore store = CreateStore(BuildConfig());
        await store.InitializeAsync(legacyPath);

        SystemSettingsDto dto = store.Get();
        Assert.True(dto.BackgroundParsingEnabled);
        Assert.Equal(TimeSpan.FromHours(1), dto.Interval);
        Assert.Equal(4, dto.DjinniPages);
        Assert.Equal(5, dto.WorkUaPages);
        Assert.Equal(2, dto.RobotaUaPages);
        Assert.Equal(3, dto.DouPages);
        Assert.Equal(TimeSpan.FromSeconds(5), dto.RequestDelay);
    }

    [Fact]
    public async Task UpdateAsync_FiresConfigurationReloadToken_AndPersistsAudit()
    {
        IConfigurationRoot config = BuildConfig();
        EfSystemSettingsStore store = CreateStore(config);
        await store.InitializeAsync();

        bool reloaded = false;
        using IDisposable reg = ChangeToken.OnChange(config.GetReloadToken, () => reloaded = true);

        SystemSettingsDto updated = await store.UpdateAsync(new UpdateSystemSettingsRequest
        {
            BackgroundParsingEnabled = true,
            Interval = TimeSpan.FromDays(1),
            DjinniPages = 4,
            WorkUaPages = 5,
            RobotaUaPages = 2,
            DouPages = 3,
            RequestDelay = TimeSpan.FromSeconds(3)
        }, modifiedBy: "admin@waterfall.test");

        Assert.True(reloaded);
        Assert.True(updated.BackgroundParsingEnabled);
        Assert.Equal(TimeSpan.FromDays(1), updated.Interval);
        Assert.Equal(4, updated.DjinniPages);
        Assert.Equal(TimeSpan.FromSeconds(3), updated.RequestDelay);
        Assert.True(config.GetValue<bool>("Ingestion:Enabled"));

        using IServiceScope scope = _services.CreateScope();
        WaterfallDbContext db = scope.ServiceProvider.GetRequiredService<WaterfallDbContext>();
        SystemSettingDB row = Assert.Single(db.SystemSettings);
        Assert.Equal("admin@waterfall.test", row.ModifiedBy);
    }

    [Theory]
    [InlineData("""{ "Ingestion": "не об'єкт" }""")]
    [InlineData("""{ "Other": {} }""")]
    [InlineData("це не JSON взагалі {{{")]
    public async Task InitializeAsync_LegacyJsonUnusable_FallsBackToDefaults(string content)
    {
        string legacyPath = Path.Combine(_tempDir, EfSystemSettingsStore.LegacyFileName);
        await File.WriteAllTextAsync(legacyPath, content);

        EfSystemSettingsStore store = CreateStore(BuildConfig());
        await store.InitializeAsync(legacyPath);

        SystemSettingsDto dto = store.Get();
        Assert.False(dto.BackgroundParsingEnabled);
        Assert.Equal(TimeSpan.FromMinutes(30), dto.Interval);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(60 * 24 + 1)]
    public async Task UpdateAsync_IntervalOutOfRange_ThrowsArgumentOutOfRangeException(int minutes)
    {
        EfSystemSettingsStore store = CreateStore(BuildConfig());
        await store.InitializeAsync();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.UpdateAsync(new UpdateSystemSettingsRequest
        {
            BackgroundParsingEnabled = true,
            Interval = TimeSpan.FromMinutes(minutes)
        }));
    }

    private EfSystemSettingsStore CreateStore(IConfiguration configuration) =>
        new(_services.GetRequiredService<IServiceScopeFactory>(), configuration);

    private static IConfigurationRoot BuildConfig() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ingestion:Enabled"] = "false",
                ["Ingestion:Interval"] = "00:30:00",
                ["Ingestion:DjinniPages"] = "2",
                ["Ingestion:WorkUaPages"] = "3",
                ["Ingestion:RobotaUaPages"] = "1",
                ["Ingestion:DouPages"] = "1",
                ["Ingestion:RequestDelay"] = "00:00:02"
            })
            .AddInMemoryCollection(new Dictionary<string, string?>())
            .Build();

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
