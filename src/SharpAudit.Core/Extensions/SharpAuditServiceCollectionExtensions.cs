using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Options;
using SharpAudit.Core;
using SharpAudit.Core.Providers;
using SharpAudit.Core.Stores;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Provides extension methods for registering core audit logging services in an <see cref="IServiceCollection"/>.
/// </summary>
public static class SharpAuditServiceCollectionExtensions
{
    /// <summary>
    /// Registers core audit logging services and default implementations in the dependency injection container.
    /// </summary>
    /// <param name="services">The service collection to configure.</param>
    /// <param name="configure">An optional delegate to configure <see cref="AuditingOptions"/>.</param>
    /// <returns>The configured <see cref="IServiceCollection"/> for chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddAuditLogging(
        this IServiceCollection services,
        Action<AuditingOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<AuditingOptions>();

        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddSingleton<IAuditUserProvider, NullAuditUserProvider>();
        services.TryAddSingleton<ISharpAuditStore, LoggerSharpAuditStore>();
        services.TryAddSingleton<IAuditingPolicy, AuditingPolicy>();
        services.TryAddSingleton<IAuditSerializer, AuditSerializer>();
        services.TryAddSingleton<IAuditingManager, AuditingManager>();

        return services;
    }
}
