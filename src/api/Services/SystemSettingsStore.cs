using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Waterfall.Api.Controllers;
using Waterfall.Api.Models.Admin;
using Waterfall.Api.Workers;
using Waterfall.Repository.Data;
using Waterfall.Repository.Entities;

namespace Waterfall.Api.Services;

/// <summary>Читає й змінює системні налаштування сервера (фоновий збір вакансій).</summary>
public interface ISystemSettingsStore
{
    /// <summary>Поточні значення системних налаштувань (з урахуванням змін адміністратора у БД).</summary>
    SystemSettingsDto Get();

    /// <summary>Ініціалізує рядок у БД під час старту API та синхронізує його з in-memory конфігурацією.</summary>
    Task InitializeAsync(string? legacyAdminJsonPath = null, CancellationToken ct = default);

    /// <summary>Зберігає зміни адміністратора у БД й одразу оновлює конфігурацію в пам'яті.</summary>
    Task<SystemSettingsDto> UpdateAsync(UpdateSystemSettingsRequest request, string? modifiedBy = null, CancellationToken ct = default);
}

/// <summary>
/// Зберігає системні налаштування адміністратора в таблиці <c>SystemSettings</c> (єдиний рядок у БД)
/// і синхронізує їх з останнім in-memory провайдером <see cref="IConfiguration"/>, щоб фоновий збір
/// (<see cref="JobParserService"/>) бачив зміни без перезапуску та без локального файлу на диску.
/// </summary>
public sealed class EfSystemSettingsStore : ISystemSettingsStore
{
    /// <summary>Назва застарілого файлу змін адміністратора для одноразового імпорту при старті.</summary>
    public const string LegacyFileName = "appsettings.Admin.json";

    private const string IngestionSection = "Ingestion";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public EfSystemSettingsStore(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        TimeProvider? timeProvider = null)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public SystemSettingsDto Get()
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        WaterfallDbContext db = scope.ServiceProvider.GetRequiredService<WaterfallDbContext>();
        SystemSettingDB? row = db.SystemSettings
            .AsNoTracking()
            .FirstOrDefault(s => s.Id == SystemSettingDB.SingletonId);

        if (row is not null)
        {
            return ToDto(row);
        }

        return FromOptions(ReadConfigOptions());
    }

    public async Task InitializeAsync(string? legacyAdminJsonPath = null, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using IServiceScope scope = _scopeFactory.CreateScope();
            WaterfallDbContext db = scope.ServiceProvider.GetRequiredService<WaterfallDbContext>();

            SystemSettingDB? existing = await db.SystemSettings
                .FirstOrDefaultAsync(s => s.Id == SystemSettingDB.SingletonId, ct);

            if (existing is not null)
            {
                PushToConfiguration(existing);
                return;
            }

            IngestionOptions options = ReadConfigOptions();
            string modifiedBy = "startup-seed";

            if (!string.IsNullOrWhiteSpace(legacyAdminJsonPath) && File.Exists(legacyAdminJsonPath))
            {
                if (TryApplyLegacyAdminJson(legacyAdminJsonPath, options))
                {
                    modifiedBy = "legacy-import";
                }
            }

            SystemSettingDB row = new()
            {
                Id = SystemSettingDB.SingletonId,
                BackgroundParsingEnabled = options.Enabled,
                Interval = options.Interval,
                DjinniPages = options.DjinniPages,
                WorkUaPages = options.WorkUaPages,
                RobotaUaPages = options.RobotaUaPages,
                DouPages = options.DouPages,
                RequestDelay = options.RequestDelay,
                ModifiedAt = _timeProvider.GetUtcNow(),
                ModifiedBy = modifiedBy
            };

            db.SystemSettings.Add(row);
            await db.SaveChangesAsync(ct);
            PushToConfiguration(row);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<SystemSettingsDto> UpdateAsync(
        UpdateSystemSettingsRequest request,
        string? modifiedBy = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Interval < IngestionOptionsValidator.MinInterval || request.Interval > AdminSettingsController.MaxInterval)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Interval,
                $"Інтервал фонового збору має бути від {IngestionOptionsValidator.MinInterval.TotalMinutes:0} хвилин до доби.");
        }

        foreach ((string Setting, int Pages) in new[]
                 {
                     (nameof(request.DjinniPages), request.DjinniPages),
                     (nameof(request.WorkUaPages), request.WorkUaPages),
                     (nameof(request.RobotaUaPages), request.RobotaUaPages),
                     (nameof(request.DouPages), request.DouPages)
                 })
        {
            if (Pages is < 0 or > IngestionOptionsValidator.MaxPages)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(request),
                    Pages,
                    $"{Setting} має бути від 0 до {IngestionOptionsValidator.MaxPages}.");
            }
        }

        if (request.RequestDelay < IngestionOptionsValidator.MinRequestDelay)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.RequestDelay,
                $"Пауза між запитами має бути не менше {IngestionOptionsValidator.MinRequestDelay.TotalSeconds} с.");
        }

        await _writeLock.WaitAsync(ct);
        try
        {
            using IServiceScope scope = _scopeFactory.CreateScope();
            WaterfallDbContext db = scope.ServiceProvider.GetRequiredService<WaterfallDbContext>();

            SystemSettingDB? row = await db.SystemSettings
                .FirstOrDefaultAsync(s => s.Id == SystemSettingDB.SingletonId, ct);

            if (row is null)
            {
                IngestionOptions defaults = ReadConfigOptions();
                row = new SystemSettingDB
                {
                    Id = SystemSettingDB.SingletonId,
                    DjinniPages = defaults.DjinniPages,
                    WorkUaPages = defaults.WorkUaPages,
                    RobotaUaPages = defaults.RobotaUaPages,
                    DouPages = defaults.DouPages,
                    RequestDelay = defaults.RequestDelay
                };
                db.SystemSettings.Add(row);
            }

            row.BackgroundParsingEnabled = request.BackgroundParsingEnabled;
            row.Interval = request.Interval;
            row.DjinniPages = request.DjinniPages;
            row.WorkUaPages = request.WorkUaPages;
            row.RobotaUaPages = request.RobotaUaPages;
            row.DouPages = request.DouPages;
            row.RequestDelay = request.RequestDelay;
            row.ModifiedAt = _timeProvider.GetUtcNow();
            row.ModifiedBy = modifiedBy;

            await db.SaveChangesAsync(ct);
            PushToConfiguration(row);
            return ToDto(row);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private IngestionOptions ReadConfigOptions() =>
        _configuration.GetSection(IngestionSection).Get<IngestionOptions>() ?? new IngestionOptions();

    private void PushToConfiguration(SystemSettingDB row)
    {
        _configuration["Ingestion:Enabled"] = row.BackgroundParsingEnabled ? "true" : "false";
        _configuration["Ingestion:Interval"] = row.Interval.ToString("c", CultureInfo.InvariantCulture);
        _configuration["Ingestion:DjinniPages"] = row.DjinniPages.ToString(CultureInfo.InvariantCulture);
        _configuration["Ingestion:WorkUaPages"] = row.WorkUaPages.ToString(CultureInfo.InvariantCulture);
        _configuration["Ingestion:RobotaUaPages"] = row.RobotaUaPages.ToString(CultureInfo.InvariantCulture);
        _configuration["Ingestion:DouPages"] = row.DouPages.ToString(CultureInfo.InvariantCulture);
        _configuration["Ingestion:RequestDelay"] = row.RequestDelay.ToString("c", CultureInfo.InvariantCulture);
        (_configuration as IConfigurationRoot)?.Reload();
    }

    private static bool TryApplyLegacyAdminJson(string path, IngestionOptions target)
    {
        try
        {
            string raw = File.ReadAllText(path);
            if (JsonNode.Parse(raw) is not JsonObject root || root[IngestionSection] is not JsonObject ingestion)
            {
                return false;
            }

            if (ingestion["Enabled"]?.GetValue<bool>() is bool enabled)
            {
                target.Enabled = enabled;
            }

            if (ingestion["Interval"]?.GetValue<string>() is string intervalRaw &&
                TimeSpan.TryParse(intervalRaw, CultureInfo.InvariantCulture, out TimeSpan interval))
            {
                target.Interval = interval;
            }

            if (ingestion["DjinniPages"]?.GetValue<int>() is int djinni) target.DjinniPages = djinni;
            if (ingestion["WorkUaPages"]?.GetValue<int>() is int workUa) target.WorkUaPages = workUa;
            if (ingestion["RobotaUaPages"]?.GetValue<int>() is int robotaUa) target.RobotaUaPages = robotaUa;
            if (ingestion["DouPages"]?.GetValue<int>() is int dou) target.DouPages = dou;

            if (ingestion["RequestDelay"]?.GetValue<string>() is string delayRaw &&
                TimeSpan.TryParse(delayRaw, CultureInfo.InvariantCulture, out TimeSpan delay))
            {
                target.RequestDelay = delay;
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }

    private static SystemSettingsDto ToDto(SystemSettingDB row) => new()
    {
        BackgroundParsingEnabled = row.BackgroundParsingEnabled,
        Interval = row.Interval,
        DjinniPages = row.DjinniPages,
        WorkUaPages = row.WorkUaPages,
        RobotaUaPages = row.RobotaUaPages,
        DouPages = row.DouPages,
        RequestDelay = row.RequestDelay
    };

    private static SystemSettingsDto FromOptions(IngestionOptions options) => new()
    {
        BackgroundParsingEnabled = options.Enabled,
        Interval = options.Interval,
        DjinniPages = options.DjinniPages,
        WorkUaPages = options.WorkUaPages,
        RobotaUaPages = options.RobotaUaPages,
        DouPages = options.DouPages,
        RequestDelay = options.RequestDelay
    };
}
