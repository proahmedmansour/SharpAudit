using System.Reflection;
using SharpAudit.Interception;
using Castle.DynamicProxy;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Provides extension methods for registering Castle DynamicProxy-based audit interception services.
/// </summary>
public static class SharpAuditInterceptionServiceCollectionExtensions
{
    /// <summary>
    /// Registers the <see cref="ProxyGenerator"/> and <see cref="AuditingInterceptor"/> singletons.
    /// </summary>
    /// <param name="services">The service collection to configure.</param>
    /// <returns>The configured <see cref="IServiceCollection"/> for chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddAuditLoggingInterception(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<ProxyGenerator>();
        services.TryAddSingleton<AuditingInterceptor>();

        return services;
    }

    /// <summary>
    /// Registers a scoped interface service wrapped with <see cref="AuditingInterceptor"/>.
    /// </summary>
    /// <typeparam name="TService">The service interface type.</typeparam>
    /// <typeparam name="TImplementation">The concrete implementation type.</typeparam>
    /// <param name="services">The service collection to configure.</param>
    /// <returns>The configured <see cref="IServiceCollection"/> for chaining.</returns>
    /// <exception cref="ArgumentException">Thrown when <typeparamref name="TService"/> is not an interface.</exception>
    public static IServiceCollection AddAuditedScoped<TService, TImplementation>(this IServiceCollection services)
        where TService : class
        where TImplementation : class, TService
        => AddAuditedInterface<TService, TImplementation>(services, ServiceLifetime.Scoped);

    /// <summary>
    /// Registers a transient interface service wrapped with <see cref="AuditingInterceptor"/>.
    /// </summary>
    /// <typeparam name="TService">The service interface type.</typeparam>
    /// <typeparam name="TImplementation">The concrete implementation type.</typeparam>
    /// <param name="services">The service collection to configure.</param>
    /// <returns>The configured <see cref="IServiceCollection"/> for chaining.</returns>
    /// <exception cref="ArgumentException">Thrown when <typeparamref name="TService"/> is not an interface.</exception>
    public static IServiceCollection AddAuditedTransient<TService, TImplementation>(this IServiceCollection services)
        where TService : class
        where TImplementation : class, TService
        => AddAuditedInterface<TService, TImplementation>(services, ServiceLifetime.Transient);

    /// <summary>
    /// Registers a singleton interface service wrapped with <see cref="AuditingInterceptor"/>.
    /// </summary>
    /// <typeparam name="TService">The service interface type.</typeparam>
    /// <typeparam name="TImplementation">The concrete implementation type.</typeparam>
    /// <param name="services">The service collection to configure.</param>
    /// <returns>The configured <see cref="IServiceCollection"/> for chaining.</returns>
    /// <exception cref="ArgumentException">Thrown when <typeparamref name="TService"/> is not an interface.</exception>
    public static IServiceCollection AddAuditedSingleton<TService, TImplementation>(this IServiceCollection services)
        where TService : class
        where TImplementation : class, TService
        => AddAuditedInterface<TService, TImplementation>(services, ServiceLifetime.Singleton);

    /// <summary>
    /// Registers a scoped concrete class proxy wrapped with <see cref="AuditingInterceptor"/>.
    /// </summary>
    /// <typeparam name="TService">The non-sealed, non-abstract concrete class type.</typeparam>
    /// <param name="services">The service collection to configure.</param>
    /// <returns>The configured <see cref="IServiceCollection"/> for chaining.</returns>
    /// <exception cref="ArgumentException">Thrown when <typeparamref name="TService"/> is an interface, abstract, or sealed.</exception>
    public static IServiceCollection AddAuditedScoped<TService>(this IServiceCollection services)
        where TService : class
        => AddAuditedClass<TService>(services, ServiceLifetime.Scoped);

    /// <summary>
    /// Registers a transient concrete class proxy wrapped with <see cref="AuditingInterceptor"/>.
    /// </summary>
    /// <typeparam name="TService">The non-sealed, non-abstract concrete class type.</typeparam>
    /// <param name="services">The service collection to configure.</param>
    /// <returns>The configured <see cref="IServiceCollection"/> for chaining.</returns>
    /// <exception cref="ArgumentException">Thrown when <typeparamref name="TService"/> is an interface, abstract, or sealed.</exception>
    public static IServiceCollection AddAuditedTransient<TService>(this IServiceCollection services)
        where TService : class
        => AddAuditedClass<TService>(services, ServiceLifetime.Transient);

    /// <summary>
    /// Registers a singleton concrete class proxy wrapped with <see cref="AuditingInterceptor"/>.
    /// </summary>
    /// <typeparam name="TService">The non-sealed, non-abstract concrete class type.</typeparam>
    /// <param name="services">The service collection to configure.</param>
    /// <returns>The configured <see cref="IServiceCollection"/> for chaining.</returns>
    /// <exception cref="ArgumentException">Thrown when <typeparamref name="TService"/> is an interface, abstract, or sealed.</exception>
    public static IServiceCollection AddAuditedSingleton<TService>(this IServiceCollection services)
        where TService : class
        => AddAuditedClass<TService>(services, ServiceLifetime.Singleton);

    private static IServiceCollection AddAuditedInterface<TService, TImplementation>(
        IServiceCollection services,
        ServiceLifetime lifetime)
        where TService : class
        where TImplementation : class, TService
    {
        ArgumentNullException.ThrowIfNull(services);

        if (!typeof(TService).IsInterface)
        {
            throw new ArgumentException(
                $"Type '{typeof(TService).FullName}' must be an interface. Use the single type-parameter overload for concrete classes.",
                nameof(TService));
        }

        services.AddAuditLoggingInterception();
        services.TryAdd(new ServiceDescriptor(typeof(TImplementation), typeof(TImplementation), lifetime));
        services.Add(new ServiceDescriptor(
            typeof(TService),
            static sp =>
            {
                var proxyGenerator = sp.GetRequiredService<ProxyGenerator>();
                var interceptor = sp.GetRequiredService<AuditingInterceptor>();
                var target = sp.GetRequiredService<TImplementation>();
                return proxyGenerator.CreateInterfaceProxyWithTarget<TService>(target, interceptor);
            },
            lifetime));

        return services;
    }

    private static IServiceCollection AddAuditedClass<TService>(
        IServiceCollection services,
        ServiceLifetime lifetime)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(services);

        var serviceType = typeof(TService);
        if (serviceType.IsInterface || serviceType.IsAbstract || serviceType.IsSealed)
        {
            throw new ArgumentException(
                $"Type '{serviceType.FullName}' must be a non-sealed, non-abstract concrete class to create a class proxy.",
                nameof(TService));
        }

        services.AddAuditLoggingInterception();
        services.Add(new ServiceDescriptor(
            serviceType,
            static sp => CreateClassProxy<TService>(sp),
            lifetime));

        return services;
    }

    private static TService CreateClassProxy<TService>(IServiceProvider serviceProvider)
        where TService : class
    {
        var proxyGenerator = serviceProvider.GetRequiredService<ProxyGenerator>();
        var interceptor = serviceProvider.GetRequiredService<AuditingInterceptor>();
        var constructorArguments = ResolveConstructorArguments(typeof(TService), serviceProvider);

        return (TService)proxyGenerator.CreateClassProxy(typeof(TService), constructorArguments, interceptor);
    }

    private static object?[] ResolveConstructorArguments(Type serviceType, IServiceProvider serviceProvider)
    {
        var publicConstructors = serviceType.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        if (publicConstructors.Length == 0)
        {
            throw new InvalidOperationException(
                $"Type '{serviceType.FullName}' does not have a public constructor.");
        }

        var preferredConstructors = publicConstructors
            .Where(c => c.IsDefined(typeof(ActivatorUtilitiesConstructorAttribute), inherit: false))
            .OrderByDescending(c => c.GetParameters().Length)
            .ToArray();

        var orderedCandidates = preferredConstructors.Length > 0
            ? preferredConstructors
            : publicConstructors.OrderByDescending(c => c.GetParameters().Length).ToArray();

        foreach (var ctor in orderedCandidates)
        {
            if (TryResolveParameters(ctor.GetParameters(), serviceProvider, out var resolvedArgs))
            {
                return resolvedArgs;
            }
        }

        throw new InvalidOperationException(
            $"Unable to resolve a matching constructor for audited class '{serviceType.FullName}' from the configured IServiceProvider.");
    }

    private static bool TryResolveParameters(
        ParameterInfo[] parameters,
        IServiceProvider serviceProvider,
        out object?[] arguments)
    {
        if (parameters.Length == 0)
        {
            arguments = Array.Empty<object?>();
            return true;
        }

        var resolved = new object?[parameters.Length];

        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            var value = serviceProvider.GetService(parameter.ParameterType);

            if (value is not null)
            {
                resolved[i] = value;
                continue;
            }

            if (parameter.HasDefaultValue)
            {
                resolved[i] = parameter.DefaultValue;
                continue;
            }

            arguments = Array.Empty<object?>();
            return false;
        }

        arguments = resolved;
        return true;
    }
}
