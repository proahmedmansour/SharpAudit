using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Options;
using SharpAudit.AspNetCore.Middleware;
using SharpAudit.AspNetCore.Providers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection
{
    /// <summary>
    /// Provides extension methods for registering ASP.NET Core audit logging services.
    /// </summary>
    public static class SharpAuditAspNetCoreServiceCollectionExtensions
    {
        /// <summary>
        /// Registers ASP.NET Core-specific audit logging services, including <see cref="HttpContextAuditUserProvider"/>
        /// and ignored HTTP types.
        /// </summary>
        /// <param name="services">The service collection to configure.</param>
        /// <returns>The configured <see cref="IServiceCollection"/> for chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is <see langword="null"/>.</exception>
        public static IServiceCollection AddAuditLoggingAspNetCore(this IServiceCollection services)
        {
            ArgumentNullException.ThrowIfNull(services);

            services.AddHttpContextAccessor();
            services.Replace(ServiceDescriptor.Singleton<IAuditUserProvider, HttpContextAuditUserProvider>());
            services.TryAddEnumerable(
                ServiceDescriptor.Singleton<IConfigureOptions<AuditingOptions>, AspNetCoreAuditingOptionsSetup>());

            return services;
        }

        private sealed class AspNetCoreAuditingOptionsSetup : IConfigureOptions<AuditingOptions>
        {
            public void Configure(AuditingOptions options)
            {
                options.IgnoredTypes.Add(typeof(IFormFile));
                options.IgnoredTypes.Add(typeof(IFormFileCollection));
                options.IgnoredTypes.Add(typeof(HttpContext));
            }
        }
    }
}

namespace Microsoft.AspNetCore.Builder
{
    /// <summary>
    /// Provides extension methods for adding audit logging middleware to the ASP.NET Core request pipeline.
    /// </summary>
    public static class SharpAuditApplicationBuilderExtensions
    {
        /// <summary>
        /// Adds <see cref="AuditLoggingMiddleware"/> to the application's request pipeline.
        /// </summary>
        /// <param name="app">The application builder.</param>
        /// <returns>The configured <see cref="IApplicationBuilder"/> for chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="app"/> is <see langword="null"/>.</exception>
        public static IApplicationBuilder UseAuditLogging(this IApplicationBuilder app)
        {
            ArgumentNullException.ThrowIfNull(app);
            return app.UseMiddleware<AuditLoggingMiddleware>();
        }
    }
}
