// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Waterfall.Api.Options;
using Waterfall.Api.Services;
using Waterfall.Services.Interfaces;

namespace Waterfall.Api.Extensions;

/// <summary>
/// Реєстрація автентифікації JWT та auth-сервісів у DI-контейнері.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Додає схему JwtBearer, auth-сервіси та прив'язку JwtOptions.
    /// Кидає InvalidOperationException на старті, якщо секрети
    /// чи обов'язкові поля некоректні (fail-fast, THR-09).
    /// </summary>
    /// <param name="services">Колекція сервісів DI-контейнера.</param>
    /// <param name="configuration">Конфігурація застосунку (секція Jwt:*).</param>
    /// <param name="validateConfiguration">
    /// false лише для `--generate-openapi-and-exit`: ключ не впливає на форму YAML,
    /// тож регенерація docs не повинна вимагати секретів. Звичайні запуски завжди валідують.
    /// </param>
    public static IServiceCollection AddWaterfallAuth(
        this IServiceCollection services,
        IConfiguration configuration,
        bool validateConfiguration = true)
    {
        services.Configure<JwtOptions>(configuration.GetSection("Jwt"));
        services.Configure<SecurityOptions>(configuration.GetSection(SecurityOptions.SectionName));
        JwtOptions jwtOptions = configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
        if (validateConfiguration)
        {
            if (string.IsNullOrWhiteSpace(jwtOptions.Issuer) || string.IsNullOrWhiteSpace(jwtOptions.Audience))
            {
                throw new InvalidOperationException("Відсутня конфігурація Jwt:Issuer або Jwt:Audience (див. appsettings.json).");
            }
            if (jwtOptions.Key.Length < 32)
            {
                throw new InvalidOperationException("Недійсний Jwt:Key: потрібно мінімум 32 символи (256 біт для HS256). Передайте через змінну середовища Jwt__Key або User Secrets.");
            }
            if (jwtOptions.ExpiresMinutes <= 0)
            {
                throw new InvalidOperationException("Недійсне Jwt:ExpiresMinutes: має бути додатнім числом.");
            }

            byte[] encryptionKey;
            try
            {
                encryptionKey = Convert.FromBase64String(
                    configuration.GetSection(SecurityOptions.SectionName).Get<SecurityOptions>()?.EncryptionKey ?? string.Empty);
            }
            catch (FormatException)
            {
                throw new InvalidOperationException("Недійсний Security:EncryptionKey: очікується base64-ключ на 32 байти (SEC-001).");
            }

            if (encryptionKey.Length != SecurityOptions.KeySizeBytes)
            {
                throw new InvalidOperationException(
                    "Недійсний Security:EncryptionKey: потрібно рівно 32 байти (AES-256). Передайте через Security__EncryptionKey або User Secrets.");
            }
        }

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwtOptions.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwtOptions.Audience,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key))
                };
            });

        // Реалізації auth живуть в api (див. remarks в AuthenticationService): без стану — Singleton,
        // AuthenticationService залежить від scoped IUserRepository — Scoped.
        services.AddSingleton<ISecurityService, SecurityService>();
        services.AddSingleton<IJwtTokenService, JwtTokenService>();
        services.AddSingleton<IDataProtector, AesDataProtector>();
        services.AddScoped<IAuthenticationService, AuthenticationService>();

        return services;
    }
}
