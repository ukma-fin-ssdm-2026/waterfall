using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Waterfall.Api.Extensions;
using Waterfall.Api.Options;
using Waterfall.Api.Services;

namespace Waterfall.Auth.Tests;

/// <summary>AES-256-GCM для персональних даних (SEC-001) і fail-fast перевірка ключа.</summary>
public sealed class AesDataProtectorTests
{
    private static readonly string Key = Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)i).ToArray());

    private static AesDataProtector CreateProtector(string key) =>
        new(Options.Create(new SecurityOptions { EncryptionKey = key }));

    [Fact]
    public void Protect_Unprotect_RoundTrips_AndUsesUniqueNonce()
    {
        AesDataProtector protector = CreateProtector(Key);

        string first = protector.Protect("Київ, вул. Хрещатик, 22");
        string second = protector.Protect("Київ, вул. Хрещатик, 22");

        Assert.NotEqual(first, second);
        Assert.StartsWith("ENC1:", first, StringComparison.Ordinal);
        Assert.DoesNotContain("Хрещатик", first, StringComparison.Ordinal);
        Assert.Equal("Київ, вул. Хрещатик, 22", protector.Unprotect(first));
        Assert.Equal("Київ, вул. Хрещатик, 22", protector.Unprotect(second));
    }

    [Fact]
    public void Unprotect_TamperedCiphertext_Throws()
    {
        AesDataProtector protector = CreateProtector(Key);
        string ciphertext = protector.Protect("секрет");
        string[] parts = ciphertext.Split(':');
        byte[] payload = Convert.FromBase64String(parts[2]);
        payload[^1] ^= 0xFF;
        string tampered = $"{parts[0]}:{parts[1]}:{Convert.ToBase64String(payload)}";

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(tampered));
    }

    [Fact]
    public void Unprotect_LegacyPlaintext_ReturnedAsIs()
    {
        AesDataProtector protector = CreateProtector(Key);

        Assert.False(protector.IsProtected("Київ"));
        Assert.Equal("Київ", protector.Unprotect("Київ"));
        Assert.Null(protector.Unprotect(null));
    }

    [Fact]
    public void Constructor_WrongKeyLength_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            CreateProtector(Convert.ToBase64String(new byte[16])));
        Assert.Throws<FormatException>(() => CreateProtector("not-base64"));
    }

    [Fact]
    public async Task ProtectedAddress_StoredInDatabase_IsCiphertextOnly()
    {
        // Arrange: реальний протектор + реальний SQLite, як у проді (SEC-001, Test-11).
        await using Microsoft.Data.Sqlite.SqliteConnection connection = new("DataSource=:memory:");
        await connection.OpenAsync();
        Microsoft.EntityFrameworkCore.DbContextOptions<Waterfall.Repository.Data.WaterfallDbContext> options =
            new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Waterfall.Repository.Data.WaterfallDbContext>()
                .UseSqlite(connection)
                .Options;
        await using Waterfall.Repository.Data.WaterfallDbContext db = new(options);
        await db.Database.EnsureCreatedAsync();

        const string address = "Київ, вул. Хрещатик, 22";
        Guid userId = Guid.NewGuid();
        db.Users.Add(new Waterfall.Repository.Entities.UserDB
        {
            Id = userId, Email = "audit@example.com", PasswordHash = "hash", Role = "JobSeeker"
        });
        await db.SaveChangesAsync();

        // Act: адреса зберігається через сервіс із реальним шифруванням.
        Waterfall.Services.UserProfileService service = new(db, CreateProtector(Key));
        await service.SaveUserAddressAsync(userId, address);

        // Assert: у БД лише шифротекст, API повертає відкритий текст.
        string? stored = await db.UserPersonalData
            .Where(p => p.UserId == userId)
            .Select(p => p.Address)
            .SingleAsync();
        Assert.StartsWith("ENC1:", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("Хрещатик", stored, StringComparison.Ordinal);
        Assert.Equal(address, await service.GetUserAddressAsync(userId));
    }

    [Fact]
    public void AddWaterfallAuth_WrongEncryptionKey_FailsFast()
    {
        Dictionary<string, string?> settings = new()
        {
            ["Jwt:Issuer"] = "Waterfall",
            ["Jwt:Audience"] = "WaterfallClients",
            ["Jwt:Key"] = new string('k', 32),
            ["Security:EncryptionKey"] = Convert.ToBase64String(new byte[16])
        };
        ConfigurationBuilder builder = new();
        builder.AddInMemoryCollection(settings);

        Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddWaterfallAuth(builder.Build()));
    }
}
