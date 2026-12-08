// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Waterfall.Repository.Data;
using Waterfall.Repository.Entities;
using Waterfall.Services.Interfaces;

namespace Waterfall.Api.Services;

/// <summary>
/// Одноразовий backfill: шифрує адреси, збережені відкритим текстом до введення AES-256 (SEC-001).
/// Повторний запуск нічого не змінює — значення з префіксом <c>ENC1:</c> пропускаються.
/// </summary>
public sealed class PersonalDataEncryptionMigrationService(
    IServiceScopeFactory scopes,
    IDataProtector protector,
    ILogger<PersonalDataEncryptionMigrationService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using IServiceScope scope = scopes.CreateScope();
        WaterfallDbContext db = scope.ServiceProvider.GetRequiredService<WaterfallDbContext>();

        try
        {
            if (!await db.Database.CanConnectAsync(cancellationToken))
            {
                logger.LogWarning("База даних недоступна: backfill адрес пропущено.");
                return;
            }

            List<UserPersonalDataDB> rows = await db.UserPersonalData
                .Where(p => p.Address != null && p.Address != "")
                .ToListAsync(cancellationToken);

            int encrypted = 0;
            foreach (UserPersonalDataDB row in rows)
            {
                if (protector.IsProtected(row.Address))
                {
                    continue;
                }

                row.Address = protector.Protect(row.Address!);
                encrypted++;
            }

            if (encrypted > 0)
            {
                await db.SaveChangesAsync(cancellationToken);
            }

            logger.LogInformation("Зашифровано збережених адрес: {Count}", encrypted);
        }
        catch (DbException ex)
        {
            // Базу ще може бути не створено/змігровано — не блокуємо старт API.
            logger.LogWarning(ex, "Не вдалося виконати backfill адрес; повторіть після міграції БД.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
