// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Waterfall.Repository.Data;
using Waterfall.Repository.Entities;
using Waterfall.Services;
using Waterfall.Services.Interfaces;

namespace Waterfall.Services.Tests;

public class UserProfileServiceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<WaterfallDbContext> _options;

    public UserProfileServiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        _options = new DbContextOptionsBuilder<WaterfallDbContext>()
            .UseSqlite(_connection)
            .Options;

        using WaterfallDbContext db = new(_options);
        db.Database.EnsureCreated();
    }

    [Fact]
    public async Task GetUserAddressAsync_ReturnsNull_WhenNoRecord()
    {
        using WaterfallDbContext db = new(_options);
        UserProfileService service = new(db, new FakeProtector());

        string? address = await service.GetUserAddressAsync(Guid.NewGuid());

        Assert.Null(address);
    }

    private static async Task<Guid> SeedUserAsync(WaterfallDbContext db)
    {
        Guid userId = Guid.NewGuid();
        db.Users.Add(new UserDB
        {
            Id = userId,
            Email = $"user-{userId:N}@waterfall.test",
            PasswordHash = "hash",
            Role = "JobSeeker"
        });
        await db.SaveChangesAsync();
        return userId;
    }

    [Fact]
    public async Task SaveUserAddressAsync_CreatesNewRecord_WhenNoneExists()
    {
        Guid userId;
        using (WaterfallDbContext db = new(_options))
        {
            userId = await SeedUserAsync(db);
            UserProfileService service = new(db, new FakeProtector());
            await service.SaveUserAddressAsync(userId, "  Київ, вул. Мечникова, 2  ");
        }

        using (WaterfallDbContext db = new(_options))
        {
            UserProfileService service = new(db, new FakeProtector());
            string? address = await service.GetUserAddressAsync(userId);
            Assert.Equal("Київ, вул. Мечникова, 2", address);
        }
    }

    [Fact]
    public async Task SaveUserAddressAsync_UpdatesExistingRecord()
    {
        Guid userId;
        using (WaterfallDbContext db = new(_options))
        {
            userId = await SeedUserAsync(db);
            UserProfileService service = new(db, new FakeProtector());
            await service.SaveUserAddressAsync(userId, "Київ, вул. Мечникова, 2");
        }

        using (WaterfallDbContext db = new(_options))
        {
            UserProfileService service = new(db, new FakeProtector());
            await service.SaveUserAddressAsync(userId, "Київ, вул. Хрещатик, 22");
        }

        using (WaterfallDbContext db = new(_options))
        {
            UserProfileService service = new(db, new FakeProtector());
            string? address = await service.GetUserAddressAsync(userId);
            Assert.Equal("Київ, вул. Хрещатик, 22", address);
        }
    }

    [Fact]
    public async Task SaveUserAddressAsync_StoresEncryptedValueInDatabase()
    {
        Guid userId;
        using (WaterfallDbContext db = new(_options))
        {
            userId = await SeedUserAsync(db);
            UserProfileService service = new(db, new FakeProtector());
            await service.SaveUserAddressAsync(userId, "Київ, вул. Хрещатик, 22");
        }

        using (WaterfallDbContext db = new(_options))
        {
            UserPersonalDataDB stored = await db.UserPersonalData.SingleAsync(p => p.UserId == userId);
            Assert.StartsWith("ENC1:", stored.Address, StringComparison.Ordinal);
            Assert.DoesNotContain("Хрещатик", stored.Address, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task GetUserAddressAsync_LegacyPlaintext_StillReadable()
    {
        Guid userId;
        using (WaterfallDbContext db = new(_options))
        {
            userId = await SeedUserAsync(db);
            db.UserPersonalData.Add(new UserPersonalDataDB
            {
                Id = Guid.NewGuid(), UserId = userId, Address = "Київ, вул. Хрещатик, 22",
                UpdatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        using WaterfallDbContext readDb = new(_options);
        UserProfileService service = new(readDb, new FakeProtector());
        Assert.Equal("Київ, вул. Хрещатик, 22", await service.GetUserAddressAsync(userId));
    }

    private sealed class FakeProtector : IDataProtector
    {
        private const string Prefix = "ENC1:";

        public string Protect(string plaintext) =>
            Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(plaintext));

        public string? Unprotect(string? ciphertext) => ciphertext is null
            ? null
            : IsProtected(ciphertext)
                ? Encoding.UTF8.GetString(Convert.FromBase64String(ciphertext[Prefix.Length..]))
                : ciphertext;

        public bool IsProtected(string? value) => value?.StartsWith(Prefix, StringComparison.Ordinal) == true;
    }

    public void Dispose()
    {
        _connection.Dispose();
    }
}
