// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: сід-вакансії отримують числовий досвід, решта похідних полів рахується нормалізатором; перевірено: тести WaterfallDbSeederTests
// AI: демо-дані й тестові акаунти лише за includeDemoData (у Program.cs — лише в Development); перевірено: тести WaterfallDbSeederTests, самоперевірка автора (§8)

using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Waterfall.Repository.Entities;
using Waterfall.Repository.Normalization;

namespace Waterfall.Repository.Data;

/// <summary>
/// Ініціалізатор бази даних та сідування мок-даних згідно з вимогами лабораторної роботи.
/// </summary>
public static class WaterfallDbSeeder
{
    private const string SeniorDotNetSkillsJson = "[\".NET 10\",\"C#\",\"Kafka\",\"PostgreSQL\",\"Docker\",\"Kubernetes\"]";
    private const string MiddleMauiSkillsJson = "[\".NET MAUI\",\"C#\",\"MVVM\",\"XAML\",\"REST API\",\"SQLite\"]";
    private const string FullStackSkillsJson = "[\"ASP.NET Core\",\"C#\",\"Angular\",\"TypeScript\",\"EF Core\",\"Azure\"]";
    private const string QaSkillsJson = "[\"C#\",\"Playwright\",\"NUnit\",\"CI/CD\",\"REST API\"]";
    private const string AiMlSkillsJson = "[\"Python\",\"C#\",\"PyTorch\",\"LLM\",\"Docker\",\"ONNX\"]";

    /// <summary>
    /// Готує базу: створює таблиці й дописує колонки старих схем, дозаповнює похідні поля наявних вакансій.
    /// Демо-дані (5 вакансій, закладки, адреса, геокеш) і тестові акаунти з відомими паролями додаються
    /// лише з <paramref name="includeDemoData"/> = true: API передає сюди <c>app.Environment.IsDevelopment()</c>,
    /// тож на будь-якому іншому сервері вони не з'являться.
    /// </summary>
    public static async Task SeedAsync(WaterfallDbContext context, bool includeDemoData = true)
    {
        await context.Database.EnsureCreatedAsync();
        await EnsureTablesCreatedAsync(context);

        if (!await context.Vacancies.AnyAsync())
        {
            if (includeDemoData)
            {
                await SeedDemoVacanciesAsync(context);
            }
        }
        else
        {
            await RepairExistingVacanciesAsync(context);
        }

        // Геокеш: прибираємо записи лише з назвою міста (вони перехоплювали конкретні вулиці) — це виправлення даних, не демо
        await RemoveCityOnlyGeoEntriesAsync(context);

        if (includeDemoData)
        {
            await SeedDemoUsersAndRelatedDataAsync(context);
        }
    }

    private static async Task SeedDemoVacanciesAsync(WaterfallDbContext context)
    {
        var vacancies = new List<VacancyDB>
        {
            new VacancyDB
            {
                Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
                Title = "Senior C# .NET Backend Developer",
                Company = "Genesis Tech",
                Description = "Розробка high-load мікросервісів на .NET 10, Kafka, Redis та PostgreSQL. Підтримка мільйонів активних користувачів.",
                Category = ".NET",
                Location = "Київ (Віддалено)",
                FullAddress = "Київ, вул. Мечникова, 2, БЦ Парус",
                Schedule = "Повна зайнятість · Гнучкий графік",
                Experience = "5+ років",
                ExperienceMonths = 60,
                SalaryMin = 4000,
                SalaryMax = 5500,
                Currency = "USD",
                Source = "Djinni",
                SourceUrl = "https://djinni.co/jobs/example-senior-dotnet/",
                SkillsJson = SeniorDotNetSkillsJson,
                PublishedAt = DateTimeOffset.UtcNow.AddDays(-2),
                FirstSeenAt = DateTimeOffset.UtcNow.AddDays(-2),
                LastSeenAt = DateTimeOffset.UtcNow,
                IsActive = true
            },
            new VacancyDB
            {
                Id = Guid.Parse("22222222-2222-2222-2222-222222222222"),
                Title = "Middle .NET MAUI / Mobile Developer",
                Company = "SoftServe",
                Description = "Створення кросплатформного клієнтського застосунку з архітектурою MVVM на базі .NET MAUI для iOS та Android.",
                Category = "Mobile",
                Location = "Львів / Віддалено",
                FullAddress = "Львів, вул. Садова, 2а",
                Schedule = "Повна зайнятість · Стандартний графік: 5/2",
                Experience = "2+ роки",
                ExperienceMonths = 24,
                SalaryMin = 2200,
                SalaryMax = 3200,
                Currency = "USD",
                Source = "Dou",
                SourceUrl = "https://jobs.dou.ua/vacancies/example-middle-maui/",
                SkillsJson = MiddleMauiSkillsJson,
                PublishedAt = DateTimeOffset.UtcNow.AddDays(-1),
                FirstSeenAt = DateTimeOffset.UtcNow.AddDays(-1),
                LastSeenAt = DateTimeOffset.UtcNow,
                IsActive = true
            },
            new VacancyDB
            {
                Id = Guid.Parse("33333333-3333-3333-3333-333333333333"),
                Title = "Full Stack C# / Angular Developer",
                Company = "EPAM Systems",
                Description = "Розробка корпоративної платформи управління даними. Стек: ASP.NET Core, EF Core, Angular 17, Azure Cloud.",
                Category = "Full Stack",
                Location = "Київ (Гібрид)",
                FullAddress = "Київ, проспект Академіка Глушкова, 1",
                Schedule = "Повна зайнятість · Гібридний формат",
                Experience = "3+ роки",
                ExperienceMonths = 36,
                SalaryMin = 3000,
                SalaryMax = 4500,
                Currency = "USD",
                Source = "WorkUa",
                SourceUrl = "https://www.work.ua/jobs/example-fullstack-csharp/",
                SkillsJson = FullStackSkillsJson,
                PublishedAt = DateTimeOffset.UtcNow.AddHours(-12),
                FirstSeenAt = DateTimeOffset.UtcNow.AddHours(-12),
                LastSeenAt = DateTimeOffset.UtcNow,
                IsActive = true
            },
            new VacancyDB
            {
                Id = Guid.Parse("44444444-4444-4444-4444-444444444444"),
                Title = "QA Automation (.NET / Playwright)",
                Company = "Grammarly",
                Description = "Автоматизація тестування Web та API сервісів. Створення тест-сьютів на C# з використанням Playwright та Allure.",
                Category = "QA",
                Location = "Віддалено",
                FullAddress = "Київ, Спортивна площа, 1а, БЦ Гулівер",
                Schedule = "Повна зайнятість · Віддалена робота",
                Experience = "2+ роки",
                ExperienceMonths = 24,
                SalaryMin = 2800,
                SalaryMax = 3800,
                Currency = "USD",
                Source = "RobotaUa",
                SourceUrl = "https://robota.ua/company123/vacancy-qa-dotnet",
                SkillsJson = QaSkillsJson,
                PublishedAt = DateTimeOffset.UtcNow.AddDays(-3),
                FirstSeenAt = DateTimeOffset.UtcNow.AddDays(-3),
                LastSeenAt = DateTimeOffset.UtcNow,
                IsActive = true
            },
            new VacancyDB
            {
                Id = Guid.Parse("55555555-5555-5555-5555-555555555555"),
                Title = "Lead AI / ML Solutions Engineer",
                Company = "Ajax Systems",
                Description = "Інтеграція сучасних мовних моделей (LLM) та комп'ютерного зору в системи безпеки розумного будинку.",
                Category = "AI / ML",
                Location = "Київ (Офіс)",
                FullAddress = "Київ, вул. Семена Скляренка, 5",
                Schedule = "Повна зайнятість · Офіс: 5/2",
                Experience = "5+ років",
                ExperienceMonths = 60,
                SalaryMin = 5000,
                SalaryMax = 7000,
                Currency = "USD",
                Source = "Dou",
                SourceUrl = "https://jobs.dou.ua/vacancies/example-lead-ai-ml/",
                SkillsJson = AiMlSkillsJson,
                PublishedAt = DateTimeOffset.UtcNow.AddDays(-4),
                FirstSeenAt = DateTimeOffset.UtcNow.AddDays(-4),
                LastSeenAt = DateTimeOffset.UtcNow,
                IsActive = true
            }
        };

        await context.Vacancies.AddRangeAsync(vacancies);
        await context.SaveChangesAsync();
    }

    private static async Task RepairExistingVacanciesAsync(WaterfallDbContext context)
    {
        List<VacancyDB> missingAddresses = await context.Vacancies.Where(v => v.FullAddress == null || v.FullAddress == "" || v.FullAddress.Contains("(Головний офіс)")).ToListAsync();
        if (missingAddresses.Count > 0)
        {
            foreach (VacancyDB v in missingAddresses)
            {
                string loc = (v.Location ?? string.Empty).ToLowerInvariant();
                string city = loc.Contains("lviv") || loc.Contains("львів") ? "Львів"
                    : (loc.Contains("dnipro") || loc.Contains("дніпро") ? "Дніпро"
                    : (loc.Contains("odesa") || loc.Contains("одеса") ? "Одеса"
                    : (loc.Contains("kharkiv") || loc.Contains("харків") ? "Харків"
                    : (loc.Contains("kyiv") || loc.Contains("київ") ? "Київ"
                    : (loc.Contains("remote") || loc.Contains("віддалено") ? "Віддалено" : "Локація")))));
                v.FullAddress = $"{city}, не вказано точну адресу";
            }
            await context.SaveChangesAsync();
        }

        // Якщо БД оновлено зі старішої схеми, дозаповнюємо нормалізовані поля (CategoryGroup, WorkFormat, SearchText, ExperienceMonths)
        List<VacancyDB> unnormalized = await context.Vacancies
            .Where(v => v.CategoryGroup == null || v.CategoryGroup == "" || v.SearchText == "")
            .ToListAsync();
        if (unnormalized.Count > 0)
        {
            foreach (VacancyDB v in unnormalized)
            {
                v.ExperienceMonths ??= VacancyExperienceParser.ParseMonths(v.Experience, v.Description);
                VacancyNormalizer.Apply(v);
            }

            await context.SaveChangesAsync();
        }
    }

    private static async Task SeedDemoUsersAndRelatedDataAsync(WaterfallDbContext context)
    {
        if (!await context.SavedVacancies.AnyAsync())
        {
            var sampleBookmarks = new List<SavedVacancyDB>
            {
                new SavedVacancyDB
                {
                    Id = Guid.Parse("aaaaaaa1-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
                    VacancyId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
                    // Закладки належать seeker1@waterfall.com (див. devUsers нижче).
                    UserId = Guid.Parse("66666666-6666-6666-6666-66666666666a"),
                    Notes = "Пріоритет №1: підготувати сертифікати та стек мікросервісів.",
                    SavedAt = DateTimeOffset.UtcNow.AddHours(-5)
                },
                new SavedVacancyDB
                {
                    Id = Guid.Parse("aaaaaaa2-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
                    VacancyId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
                    UserId = Guid.Parse("66666666-6666-6666-6666-66666666666a"),
                    Notes = "Цікава вакансія по .NET MAUI: повторити життєвий цикл сторінок та XAML bindings.",
                    SavedAt = DateTimeOffset.UtcNow.AddHours(-2)
                }
            };

            await context.SavedVacancies.AddRangeAsync(sampleBookmarks);
            await context.SaveChangesAsync();
        }

        // Тестові облікові записи лише для локальної розробки: метод викликається тільки з includeDemoData
        // (API — лише в Development), а не за типом бази, бо SQLite у нас стоїть і за замовчуванням
        if (!await context.Users.AnyAsync())
        {
            var devUsers = new List<UserDB>
            {
                new UserDB
                {
                    Id = Guid.Parse("66666666-6666-6666-6666-66666666666a"),
                    Email = "seeker1@waterfall.com",
                    PasswordHash = "AQAAAAIAAYagAAAAELS0tART4w8CokOL0gSzcJAqi4a6nUzSZ1EUrjXd9NCvtkgXpXLMayG5mhBYhvqR3w==",
                    Role = "JobSeeker",
                    CreatedAt = DateTimeOffset.UtcNow.AddDays(-32)
                },
                new UserDB
                {
                    Id = Guid.Parse("66666666-6666-6666-6666-66666666666b"),
                    Email = "123@123",
                    PasswordHash = "AQAAAAIAAYagAAAAED+/zVB86tdUugHC7i0xTTVLx9I2SbiMKpfOlYVxiv9d5RKskh8jhFCoE6HnwQHjEw==",
                    Role = "JobSeeker",
                    CreatedAt = DateTimeOffset.UtcNow.AddDays(-31)
                },
                new UserDB
                {
                    Id = Guid.Parse("77777777-7777-7777-7777-777777777777"),
                    Email = "analyst@waterfall.com",
                    PasswordHash = "AQAAAAIAAYagAAAAENr1KdZ+sdpNXwmI+lat+FdNpqQHqwYlOmp2NoEA0Y7SCKmzka7ScgPXoZOWxJJ6bA==",
                    Role = "Analyst",
                    CreatedAt = DateTimeOffset.UtcNow.AddDays(-30)
                }
            };

            await context.Users.AddRangeAsync(devUsers);
            await context.SaveChangesAsync();
        }

        // Демо-адміністратор (лише системні налаштування сервера). Окремо від блоку вище, щоб з'явився й у вже наповненій
        // базі розробника; пароль — у README, як і в інших тестових акаунтів
        const string DevAdminEmail = "admin@waterfall.com";
        const string DevAdminSeedDigest = "AQAAAAIAAYagAAAAECXs85vCTbWwJd+DMypA83afHeSItJvUBoBJRJ9SMjgOAFuyl754ta0AygdE41u2Hg==";
        if (!await context.Users.AnyAsync(u => u.Email == DevAdminEmail))
        {
            string? configuredDigest = Environment.GetEnvironmentVariable("WATERFALL_DEV_ADMIN_HASH");
            string adminDigest = string.IsNullOrWhiteSpace(configuredDigest) ? DevAdminSeedDigest : configuredDigest;
            await context.Users.AddAsync(new UserDB
            {
                Id = Guid.Parse("88888888-8888-8888-8888-888888888888"),
                Email = DevAdminEmail,
                PasswordHash = adminDigest,
                Role = "Admin",
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-30)
            });
            await context.SaveChangesAsync();
        }

        try
        {
            if (!await context.UserPersonalData.AnyAsync())
            {
                await context.UserPersonalData.AddAsync(new UserPersonalDataDB
                {
                    Id = Guid.NewGuid(),
                    UserId = Guid.Parse("66666666-6666-6666-6666-66666666666a"),
                    Address = "вул. Хрещатик, 22, Київ",
                    UpdatedAt = DateTimeOffset.UtcNow
                });
                await context.SaveChangesAsync();
            }
        }
        catch
        {
            await EnsureTablesCreatedAsync(context);
            if (!await context.UserPersonalData.AnyAsync())
            {
                await context.UserPersonalData.AddAsync(new UserPersonalDataDB
                {
                    Id = Guid.NewGuid(),
                    UserId = Guid.Parse("66666666-6666-6666-6666-66666666666a"),
                    Address = "вул. Хрещатик, 22, Київ",
                    UpdatedAt = DateTimeOffset.UtcNow
                });
                await context.SaveChangesAsync();
            }
        }

        try
        {
            if (!await context.GeoLocationCache.AnyAsync())
            {
                await context.GeoLocationCache.AddRangeAsync(GetBaseLocations());
                await context.SaveChangesAsync();
            }
        }
        catch
        {
            await EnsureTablesCreatedAsync(context);
            if (!await context.GeoLocationCache.AnyAsync())
            {
                await context.GeoLocationCache.AddRangeAsync(GetBaseLocations());
                await context.SaveChangesAsync();
            }
        }
    }

    private static async Task RemoveCityOnlyGeoEntriesAsync(WaterfallDbContext context)
    {
        try
        {
            // Видаляємо суто назви міст без вулиць, щоб вони не перехоплювали конкретні вулиці
            List<GeoLocationCacheDB> cityOnlyEntries = await context.GeoLocationCache
                .Where(c => c.NormalizedAddress == "київ" || c.NormalizedAddress == "львів" ||
                            c.NormalizedAddress == "харків" || c.NormalizedAddress == "дніпро" ||
                            c.NormalizedAddress == "одеса")
                .ToListAsync();

            if (cityOnlyEntries.Count > 0)
            {
                context.GeoLocationCache.RemoveRange(cityOnlyEntries);
                await context.SaveChangesAsync();
            }
        }
        catch
        {
            // Таблиці геокешу ще немає в старій базі: її створить EnsureTablesCreatedAsync
            await EnsureTablesCreatedAsync(context);
        }
    }

    private static List<GeoLocationCacheDB> GetBaseLocations() =>
    [
        new() { Id = Guid.NewGuid(), NormalizedAddress = "соборност", Latitude = 50.4421, Longitude = 30.6250 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "спортивна", Latitude = 50.4378, Longitude = 30.5220 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "гулівер", Latitude = 50.4378, Longitude = 30.5220 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "мечников", Latitude = 50.4372, Longitude = 30.5276 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "парус", Latitude = 50.4372, Longitude = 30.5276 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "скляренк", Latitude = 50.4851, Longitude = 30.4721 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "глушков", Latitude = 50.3780, Longitude = 30.4682 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "васильківськ", Latitude = 50.4320, Longitude = 30.5165 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "хрещатик", Latitude = 50.4472, Longitude = 30.5226 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "саксаганськ", Latitude = 50.4360, Longitude = 30.5050 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "володимирськ", Latitude = 50.4460, Longitude = 30.5160 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "польов", Latitude = 50.4430, Longitude = 30.4480 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "позняк", Latitude = 50.4020, Longitude = 30.6350 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "садов", Latitude = 49.8225, Longitude = 23.9855 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "яворницьк", Latitude = 48.4715, Longitude = 35.0310 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "дерибасівськ", Latitude = 46.4850, Longitude = 30.7420 },
        new() { Id = Guid.NewGuid(), NormalizedAddress = "сумськ", Latitude = 50.0010, Longitude = 36.2340 }
    ];

    private static async Task EnsureTablesCreatedAsync(WaterfallDbContext context)
    {
        if (context.Database.IsSqlite())
        {
            await context.Database.ExecuteSqlRawAsync(@"
                CREATE TABLE IF NOT EXISTS ""UserPersonalData"" (
                    ""Id"" TEXT NOT NULL CONSTRAINT ""PK_UserPersonalData"" PRIMARY KEY,
                    ""UserId"" TEXT NOT NULL,
                    ""Address"" TEXT NULL,
                    ""UpdatedAt"" INTEGER NOT NULL
                );
                CREATE UNIQUE INDEX IF NOT EXISTS ""IX_UserPersonalData_UserId"" ON ""UserPersonalData"" (""UserId"");

                CREATE TABLE IF NOT EXISTS ""GeoLocationCache"" (
                    ""Id"" TEXT NOT NULL CONSTRAINT ""PK_GeoLocationCache"" PRIMARY KEY,
                    ""NormalizedAddress"" TEXT NOT NULL,
                    ""Latitude"" REAL NOT NULL,
                    ""Longitude"" REAL NOT NULL,
                    ""CreatedAt"" INTEGER NOT NULL
                );
                CREATE UNIQUE INDEX IF NOT EXISTS ""IX_GeoLocationCache_NormalizedAddress"" ON ""GeoLocationCache"" (""NormalizedAddress"");

                CREATE TABLE IF NOT EXISTS ""SiteSearchCache"" (
                    ""Id"" TEXT NOT NULL CONSTRAINT ""PK_SiteSearchCache"" PRIMARY KEY,
                    ""CacheKey"" TEXT NOT NULL,
                    ""ExternalIdsJson"" TEXT NOT NULL,
                    ""CachedAt"" INTEGER NOT NULL
                );
                CREATE UNIQUE INDEX IF NOT EXISTS ""IX_SiteSearchCache_CacheKey"" ON ""SiteSearchCache"" (""CacheKey"");

                CREATE TABLE IF NOT EXISTS ""SearchQueries"" (
                    ""Id"" TEXT NOT NULL CONSTRAINT ""PK_SearchQueries"" PRIMARY KEY,
                    ""UserId"" TEXT NOT NULL,
                    ""QueryText"" TEXT NOT NULL,
                    ""SearchedAt"" INTEGER NOT NULL,
                    CONSTRAINT ""FK_SearchQueries_Users_UserId"" FOREIGN KEY (""UserId"") REFERENCES ""Users"" (""Id"") ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS ""IX_SearchQueries_UserId_SearchedAt"" ON ""SearchQueries"" (""UserId"", ""SearchedAt"");

                CREATE TABLE IF NOT EXISTS ""VacancyViews"" (
                    ""Id"" TEXT NOT NULL CONSTRAINT ""PK_VacancyViews"" PRIMARY KEY,
                    ""UserId"" TEXT NOT NULL,
                    ""VacancyId"" TEXT NOT NULL,
                    ""ViewedAt"" INTEGER NOT NULL,
                    CONSTRAINT ""FK_VacancyViews_Users_UserId"" FOREIGN KEY (""UserId"") REFERENCES ""Users"" (""Id"") ON DELETE CASCADE,
                    CONSTRAINT ""FK_VacancyViews_Vacancies_VacancyId"" FOREIGN KEY (""VacancyId"") REFERENCES ""Vacancies"" (""Id"") ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS ""IX_VacancyViews_UserId_VacancyId"" ON ""VacancyViews"" (""UserId"", ""VacancyId"");
                CREATE INDEX IF NOT EXISTS ""IX_VacancyViews_UserId_ViewedAt"" ON ""VacancyViews"" (""UserId"", ""ViewedAt"");

                CREATE TABLE IF NOT EXISTS ""ChatSessions"" (
                    ""Id"" TEXT NOT NULL CONSTRAINT ""PK_ChatSessions"" PRIMARY KEY,
                    ""UserId"" TEXT NOT NULL,
                    ""ContextFilterJson"" TEXT NOT NULL,
                    ""StartedAt"" INTEGER NOT NULL,
                    ""LastActivityAt"" INTEGER NOT NULL,
                    CONSTRAINT ""FK_ChatSessions_Users_UserId"" FOREIGN KEY (""UserId"") REFERENCES ""Users"" (""Id"") ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS ""IX_ChatSessions_UserId"" ON ""ChatSessions"" (""UserId"");

                CREATE TABLE IF NOT EXISTS ""ChatMessages"" (
                    ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ChatMessages"" PRIMARY KEY AUTOINCREMENT,
                    ""SessionId"" TEXT NOT NULL,
                    ""Author"" TEXT NOT NULL,
                    ""Content"" TEXT NOT NULL,
                    ""CreatedAt"" INTEGER NOT NULL,
                    CONSTRAINT ""FK_ChatMessages_ChatSessions_SessionId"" FOREIGN KEY (""SessionId"") REFERENCES ""ChatSessions"" (""Id"") ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS ""IX_ChatMessages_SessionId"" ON ""ChatMessages"" (""SessionId"");

                CREATE TABLE IF NOT EXISTS ""ChatMessageVacancy"" (
                    ""MessageId"" INTEGER NOT NULL,
                    ""VacancyId"" TEXT NOT NULL,
                    CONSTRAINT ""PK_ChatMessageVacancy"" PRIMARY KEY (""MessageId"", ""VacancyId""),
                    CONSTRAINT ""FK_ChatMessageVacancy_ChatMessages_MessageId"" FOREIGN KEY (""MessageId"") REFERENCES ""ChatMessages"" (""Id"") ON DELETE CASCADE,
                    CONSTRAINT ""FK_ChatMessageVacancy_Vacancies_VacancyId"" FOREIGN KEY (""VacancyId"") REFERENCES ""Vacancies"" (""Id"") ON DELETE RESTRICT
                );
            ");

            await EnsureSqliteVacancyColumnsAsync(context);
        }
        else if (context.Database.IsSqlServer())
        {
            await context.Database.ExecuteSqlRawAsync(@"
                IF NOT EXISTS (SELECT * FROM sysobjects WHERE name='UserPersonalData' and xtype='U')
                CREATE TABLE [UserPersonalData] (
                    [Id] uniqueidentifier NOT NULL PRIMARY KEY,
                    [UserId] uniqueidentifier NOT NULL,
                    [Address] nvarchar(300) NULL,
                    [UpdatedAt] datetimeoffset NOT NULL
                );

                IF NOT EXISTS (SELECT * FROM sysobjects WHERE name='GeoLocationCache' and xtype='U')
                CREATE TABLE [GeoLocationCache] (
                    [Id] uniqueidentifier NOT NULL PRIMARY KEY,
                    [NormalizedAddress] nvarchar(300) NOT NULL,
                    [Latitude] float NOT NULL,
                    [Longitude] float NOT NULL,
                    [CreatedAt] datetimeoffset NOT NULL
                );
                IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_GeoLocationCache_NormalizedAddress')
                CREATE UNIQUE INDEX [IX_GeoLocationCache_NormalizedAddress] ON [GeoLocationCache] ([NormalizedAddress]);

                IF NOT EXISTS (SELECT * FROM sysobjects WHERE name='SiteSearchCache' and xtype='U')
                CREATE TABLE [SiteSearchCache] (
                    [Id] uniqueidentifier NOT NULL PRIMARY KEY,
                    [CacheKey] nvarchar(500) NOT NULL,
                    [ExternalIdsJson] nvarchar(max) NOT NULL,
                    [CachedAt] datetimeoffset NOT NULL
                );
                IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_SiteSearchCache_CacheKey')
                CREATE UNIQUE INDEX [IX_SiteSearchCache_CacheKey] ON [SiteSearchCache] ([CacheKey]);

                IF OBJECT_ID('Vacancies', 'U') IS NOT NULL
                BEGIN
                    IF COL_LENGTH('Vacancies', 'CategoryGroup') IS NULL ALTER TABLE [Vacancies] ADD [CategoryGroup] nvarchar(100) NULL;
                    IF COL_LENGTH('Vacancies', 'FullAddress') IS NULL ALTER TABLE [Vacancies] ADD [FullAddress] nvarchar(300) NULL;
                    IF COL_LENGTH('Vacancies', 'Schedule') IS NULL ALTER TABLE [Vacancies] ADD [Schedule] nvarchar(100) NULL;
                    IF COL_LENGTH('Vacancies', 'Experience') IS NULL ALTER TABLE [Vacancies] ADD [Experience] nvarchar(100) NULL;
                    IF COL_LENGTH('Vacancies', 'ExperienceMonths') IS NULL ALTER TABLE [Vacancies] ADD [ExperienceMonths] int NULL;
                    IF COL_LENGTH('Vacancies', 'WorkFormat') IS NULL ALTER TABLE [Vacancies] ADD [WorkFormat] int NOT NULL CONSTRAINT [DF_Vacancies_WorkFormat] DEFAULT 0;
                    IF COL_LENGTH('Vacancies', 'SearchText') IS NULL ALTER TABLE [Vacancies] ADD [SearchText] nvarchar(max) NOT NULL CONSTRAINT [DF_Vacancies_SearchText] DEFAULT N'';
                    IF COL_LENGTH('Vacancies', 'ExternalId') IS NULL ALTER TABLE [Vacancies] ADD [ExternalId] nvarchar(100) NULL;
                END
            ");
        }
    }

    /// <summary>
    /// Ідемпотентно додає відсутні колонки в уже існуючу SQLite-таблицю Vacancies (міграція старих waterfall.db без видалення даних).
    /// </summary>
    private static async Task EnsureSqliteVacancyColumnsAsync(WaterfallDbContext context)
    {
        DbConnection connection = context.Database.GetDbConnection();
        bool shouldClose = connection.State != System.Data.ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync();
        }

        try
        {
            HashSet<string> existingColumns = new(StringComparer.OrdinalIgnoreCase);
            await using (DbCommand pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA table_info('Vacancies');";
                await using DbDataReader reader = await pragma.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    existingColumns.Add(reader.GetString(1));
                }
            }

            if (existingColumns.Count == 0)
            {
                return;
            }

            (string Column, string Sql)[] requiredColumns =
            [
                ("CategoryGroup", @"ALTER TABLE ""Vacancies"" ADD COLUMN ""CategoryGroup"" TEXT NULL;"),
                ("FullAddress", @"ALTER TABLE ""Vacancies"" ADD COLUMN ""FullAddress"" TEXT NULL;"),
                ("Schedule", @"ALTER TABLE ""Vacancies"" ADD COLUMN ""Schedule"" TEXT NULL;"),
                ("Experience", @"ALTER TABLE ""Vacancies"" ADD COLUMN ""Experience"" TEXT NULL;"),
                ("ExperienceMonths", @"ALTER TABLE ""Vacancies"" ADD COLUMN ""ExperienceMonths"" INTEGER NULL;"),
                ("WorkFormat", @"ALTER TABLE ""Vacancies"" ADD COLUMN ""WorkFormat"" INTEGER NOT NULL DEFAULT 0;"),
                ("SearchText", @"ALTER TABLE ""Vacancies"" ADD COLUMN ""SearchText"" TEXT NOT NULL DEFAULT '';"),
                ("ExternalId", @"ALTER TABLE ""Vacancies"" ADD COLUMN ""ExternalId"" TEXT NULL;")
            ];

            foreach ((string column, string sql) in requiredColumns)
            {
                if (!existingColumns.Contains(column))
                {
                    await context.Database.ExecuteSqlRawAsync(sql);
                }
            }

            await context.Database.ExecuteSqlRawAsync(
                @"CREATE INDEX IF NOT EXISTS ""IX_Vacancies_CategoryGroup"" ON ""Vacancies"" (""CategoryGroup"");");
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }
}
