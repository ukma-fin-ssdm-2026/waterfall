// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Services;

namespace Waterfall.Client.Extensions;

/// <summary>
/// Реєстрація HTTP-шлюзу клієнта у DI-контейнері.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Реєструє <see cref="IHttpGatewayService"/> (типізований HttpClient з Bearer-обробником),
    /// сховище адреси API та сховище токена <typeparamref name="TTokenStore"/>.
    /// </summary>
    /// <param name="services">Колекція сервісів.</param>
    /// <param name="baseAddress">Корінь API, напр. http://localhost:3000.</param>
    public static IServiceCollection AddWaterfallClient<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TTokenStore>(
        this IServiceCollection services, Uri baseAddress)
        where TTokenStore : class, IAuthTokenStore
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        return services.AddWaterfallClient<TTokenStore>(new InMemoryApiEndpointStore(baseAddress));
    }

    /// <summary>
    /// Реєструє <see cref="IHttpGatewayService"/> із динамічним сховищем базової адреси API
    /// (дозволяє змінювати адресу сервера під час роботи застосунку без перезапуску).
    /// </summary>
    public static IServiceCollection AddWaterfallClient<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TTokenStore>(
        this IServiceCollection services, IApiEndpointStore endpointStore)
        where TTokenStore : class, IAuthTokenStore
    {
        ArgumentNullException.ThrowIfNull(endpointStore);

        services.AddSingleton(endpointStore);
        services.AddSingleton<IAuthTokenStore, TTokenStore>();
        services.AddTransient<AuthHeaderHandler>();
        services.AddHttpClient<IHttpGatewayService, HttpGatewayService>()
            .AddHttpMessageHandler<AuthHeaderHandler>();

        return services;
    }
}
