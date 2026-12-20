using SharpAudit.Abstractions.Contracts;
using SharpAudit.EntityFrameworkCore.EntityFrameworkCore;
using SharpAudit.EntityFrameworkCore.Interceptors;
using SharpAudit.EntityFrameworkCore.Stores;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection
{
    /// <summary>
    /// Provides extension methods for registering Entity Framework Core audit logging services.
    /// </summary>
    public static class SharpAuditEfCoreServiceCollectionExtensions
    {
        /// <summary>
        /// Registers Entity Framework Core audit logging storage and change-tracking interceptors using the default schema.
        /// </summary>
        /// <param name="services">The service collection to configure.</param>
        /// <param name="optionsAction">An action to configure the <see cref="DbContextOptionsBuilder"/> for <see cref="SharpAuditDbContext"/>.</param>
        /// <returns>The configured <see cref="IServiceCollection"/> for chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> or <paramref name="optionsAction"/> is <see langword="null"/>.</exception>
        public static IServiceCollection AddAuditLoggingEntityFrameworkCore(
            this IServiceCollection services,
            Action<DbContextOptionsBuilder> optionsAction)
            => services.AddAuditLoggingEntityFrameworkCore(optionsAction, schema: null);

        /// <summary>
        /// Registers Entity Framework Core audit logging storage and change-tracking interceptors with an optional database schema.
        /// </summary>
        /// <param name="services">The service collection to configure.</param>
        /// <param name="optionsAction">An action to configure the <see cref="DbContextOptionsBuilder"/> for <see cref="SharpAuditDbContext"/>.</param>
        /// <param name="schema">The optional database schema name for audit log tables.</param>
        /// <returns>The configured <see cref="IServiceCollection"/> for chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> or <paramref name="optionsAction"/> is <see langword="null"/>.</exception>
        public static IServiceCollection AddAuditLoggingEntityFrameworkCore(
            this IServiceCollection services,
            Action<DbContextOptionsBuilder> optionsAction,
            string? schema)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(optionsAction);

            if (!string.IsNullOrWhiteSpace(schema))
            {
                var efOptions = new SharpAuditEntityFrameworkCoreOptions { Schema = schema.Trim() };
                services.AddSingleton(efOptions);
                services.AddSingleton<IDbContextFactory<SharpAuditDbContext>>(sp =>
                {
                    var builder = new DbContextOptionsBuilder<SharpAuditDbContext>();
                    builder.UseApplicationServiceProvider(sp);
                    builder.ReplaceService<IModelCacheKeyFactory, SharpAuditModelCacheKeyFactory>();
                    optionsAction(builder);
                    return new SharpAuditDbContextFactory(builder.Options, efOptions);
                });
            }
            else
            {
                services.AddDbContextFactory<SharpAuditDbContext>(optionsAction);
            }

            services.TryAddSingleton<AuditingSaveChangesInterceptor>();
            services.Replace(ServiceDescriptor.Singleton<ISharpAuditStore, EfCoreSharpAuditStore>());

            return services;
        }

        private sealed class SharpAuditDbContextFactory(
            DbContextOptions<SharpAuditDbContext> options,
            SharpAuditEntityFrameworkCoreOptions efOptions) : IDbContextFactory<SharpAuditDbContext>
        {
            public SharpAuditDbContext CreateDbContext() => new(options, efOptions);
        }
    }
}

namespace Microsoft.EntityFrameworkCore
{
    /// <summary>
    /// Provides extension methods for attaching audit logging interceptors to a <see cref="DbContextOptionsBuilder"/>.
    /// </summary>
    public static class SharpAuditDbContextOptionsBuilderExtensions
    {
        /// <summary>
        /// Attaches <see cref="AuditingSaveChangesInterceptor"/> to the <see cref="DbContextOptionsBuilder"/>.
        /// </summary>
        /// <param name="optionsBuilder">The options builder for the application <see cref="DbContext"/>.</param>
        /// <param name="serviceProvider">The service provider used to resolve <see cref="AuditingSaveChangesInterceptor"/>.</param>
        /// <returns>The configured <see cref="DbContextOptionsBuilder"/> for chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="optionsBuilder"/> or <paramref name="serviceProvider"/> is <see langword="null"/>.</exception>
        public static DbContextOptionsBuilder UseAuditLogging(
            this DbContextOptionsBuilder optionsBuilder,
            IServiceProvider serviceProvider)
        {
            ArgumentNullException.ThrowIfNull(optionsBuilder);
            ArgumentNullException.ThrowIfNull(serviceProvider);

            var interceptor = serviceProvider.GetRequiredService<AuditingSaveChangesInterceptor>();
            return optionsBuilder.AddInterceptors(interceptor);
        }
    }
}
