// AI: DbSet-и та мапінг діалогів з ШІ (FR-009); перевірено: тести EfChatSessionRepositoryTests на in-memory SQLite
// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Waterfall.Repository.Entities;
using Waterfall.Repository.Normalization;

namespace Waterfall.Repository.Data;

/// <summary>
/// Основний контекст бази даних Entity Framework Core платформи Waterfall.
/// Підтримує подвійний провайдер SQLite (локально) та MSSQL (продакшн)
/// </summary>
public class WaterfallDbContext : DbContext
{
    public WaterfallDbContext(DbContextOptions<WaterfallDbContext> options) : base(options)
    {
    }

    public DbSet<VacancyDB> Vacancies => Set<VacancyDB>();
    public DbSet<SavedVacancyDB> SavedVacancies => Set<SavedVacancyDB>();
    public DbSet<UserDB> Users => Set<UserDB>();
    public DbSet<UserPersonalDataDB> UserPersonalData => Set<UserPersonalDataDB>();
    public DbSet<UserSessionDB> UserSessions => Set<UserSessionDB>();
    public DbSet<GeoLocationCacheDB> GeoLocationCache => Set<GeoLocationCacheDB>();
    public DbSet<SiteSearchCacheDB> SiteSearchCache => Set<SiteSearchCacheDB>();
    public DbSet<SearchQueryDB> SearchQueries => Set<SearchQueryDB>();
    public DbSet<VacancyViewDB> VacancyViews => Set<VacancyViewDB>();
    public DbSet<ChatSessionDB> ChatSessions => Set<ChatSessionDB>();
    public DbSet<ChatMessageDB> ChatMessages => Set<ChatMessageDB>();
    public DbSet<ChatMessageVacancyDB> ChatMessageVacancies => Set<ChatMessageVacancyDB>();
    public DbSet<SystemSettingDB> SystemSettings => Set<SystemSettingDB>();

    // AI: похідні поля вакансії (WorkFormat, CategoryGroup) обчислюються на кожному записі; перевірено: тести репозиторію та нормалізатора
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        NormalizeVacancies();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        NormalizeVacancies();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        // У SQLite lower() без цього не працює з кирилицею, і пошук каталогу був би чутливим до регістру
        optionsBuilder.AddInterceptors(SqliteUnicodeLowerInterceptor.Instance);
        optionsBuilder.ReplaceService<IMigrationsAssembly, WaterfallMigrationsAssembly>();
        if (optionsBuilder.Options.Extensions.Any(e => e.GetType().Name.Contains("Sqlite", StringComparison.Ordinal)))
        {
            optionsBuilder.ReplaceService<IMigrationsSqlGenerator, WaterfallSqliteMigrationsSqlGenerator>();
        }
    }

    /// <summary>
    /// Перераховує похідні атрибути вакансій перед записом: формат роботи й широку категорію.
    /// Так парсери, POST/PUT каталогу та сідування дають однакові дані без окремих викликів у кожному місці.
    /// </summary>
    private void NormalizeVacancies()
    {
        foreach (EntityEntry<VacancyDB> entry in ChangeTracker.Entries<VacancyDB>())
        {
            if (entry.State is EntityState.Added or EntityState.Modified)
            {
                VacancyNormalizer.Apply(entry.Entity);
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Складений ключ (UserId, VacancyId) не дає зберегти ту саму вакансію двічі для одного користувача
        modelBuilder.Entity<SavedVacancyDB>()
            .HasKey(s => new { s.UserId, s.VacancyId });

        modelBuilder.Entity<SavedVacancyDB>()
            .HasOne(s => s.User)
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<SavedVacancyDB>()
            .HasOne(s => s.Vacancy)
            .WithMany()
            .HasForeignKey(s => s.VacancyId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<UserPersonalDataDB>()
            .HasOne(p => p.User)
            .WithMany()
            .HasForeignKey(p => p.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<UserSessionDB>()
            .HasOne(s => s.User)
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // Складений ключ (message_id, vacancy_id) не дає зберегти ту саму вакансію в одній відповіді двічі
        modelBuilder.Entity<ChatMessageVacancyDB>()
            .HasKey(link => new { link.MessageId, link.VacancyId });

        // Два каскадні шляхи до ChatMessageVacancy (Vacancy → link і ChatSession → ChatMessage → link)
        // SQL Server відхиляє, тож з боку вакансії видалення заборонене, а не каскадне
        modelBuilder.Entity<ChatMessageVacancyDB>()
            .HasOne(link => link.Vacancy)
            .WithMany()
            .HasForeignKey(link => link.VacancyId)
            .OnDelete(DeleteBehavior.Restrict);

        // Автор репліки зберігається рядком ("User"/"Assistant"), щоб вміст таблиці читався без декодування
        modelBuilder.Entity<ChatMessageDB>()
            .Property(message => message.Author)
            .HasConversion<string>()
            .HasMaxLength(20);

        IndexBuilder<VacancyDB> externalIdIndex = modelBuilder.Entity<VacancyDB>()
            .HasIndex(v => new { v.Source, v.ExternalId })
            .IsUnique();

        if (Database.IsSqlite())
        {
            externalIdIndex.HasFilter("\"ExternalId\" IS NOT NULL");
        }
        else if (Database.IsSqlServer())
        {
            externalIdIndex.HasFilter("[ExternalId] IS NOT NULL");
        }

        modelBuilder.Entity<VacancyDB>()
            .HasIndex(v => v.SourceUrl);

        // TimeSpan у SQL Server має тип time (< 24 год), тоді як Interval допускає рівно 1 добу;
        // зберігаємо тики в long (bigint / INTEGER) однаково для обох провайдерів.
        Microsoft.EntityFrameworkCore.Storage.ValueConversion.TimeSpanToTicksConverter timeSpanConverter = new();
        modelBuilder.Entity<SystemSettingDB>()
            .Property(s => s.Interval)
            .HasConversion(timeSpanConverter);
        modelBuilder.Entity<SystemSettingDB>()
            .Property(s => s.RequestDelay)
            .HasConversion(timeSpanConverter);

        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            foreach (IMutableEntityType entityType in modelBuilder.Model.GetEntityTypes())
            {
                foreach (IMutableProperty property in entityType.GetProperties())
                {
                    if (property.ClrType == typeof(DateTimeOffset) || property.ClrType == typeof(DateTimeOffset?))
                    {
                        property.SetValueConverter(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter());
                    }
                }
            }
        }
    }
}
