using System.Net;
using System.Security.Claims;
using SharpAudit.Abstractions.Attributes;
using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Options;
using SharpAudit.Tests.Fakes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace SharpAudit.Tests.AspNetCore;

public sealed class AuditLoggingMiddlewareTests
{
    [Fact]
    public async Task Post_Without_Service_Or_EfCore_Change_Is_Persisted()
    {
        var store = new InMemorySharpAuditStore();
        await using var app = await CreateTestAppAsync(store);
        using var client = app.GetTestClient();

        var response = await client.PostAsync("/ping", content: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var log = Assert.Single(store.Logs);
        Assert.Equal("POST", log.HttpMethod);
        Assert.Equal("/ping", log.Url);
        Assert.Equal(200, log.HttpStatusCode);
        Assert.Empty(log.Actions);
        Assert.Empty(log.EntityChanges);
    }

    [Fact]
    public async Task Get_Respects_IsEnabledForGetRequests_And_Endpoint_Audited_Attribute()
    {
        // IsEnabledForGetRequests = false: plain GET skipped, [Audited] GET recorded
        var storeDisabled = new InMemorySharpAuditStore();
        await using (var app = await CreateTestAppAsync(storeDisabled, opts => opts.IsEnabledForGetRequests = false))
        {
            using var client = app.GetTestClient();

            var plainResp = await client.GetAsync("/plain-get");
            Assert.Equal(HttpStatusCode.OK, plainResp.StatusCode);
            Assert.Empty(storeDisabled.Logs);

            var forcedResp = await client.GetAsync("/audited-get");
            Assert.Equal(HttpStatusCode.OK, forcedResp.StatusCode);
            var log = Assert.Single(storeDisabled.Logs);
            Assert.Equal("GET", log.HttpMethod);
            Assert.Equal("/audited-get", log.Url);
        }

        // IsEnabledForGetRequests = true: plain GET recorded
        var storeEnabled = new InMemorySharpAuditStore();
        await using (var app = await CreateTestAppAsync(storeEnabled, opts => opts.IsEnabledForGetRequests = true))
        {
            using var client = app.GetTestClient();

            var plainResp = await client.GetAsync("/plain-get");
            Assert.Equal(HttpStatusCode.OK, plainResp.StatusCode);
            var log = Assert.Single(storeEnabled.Logs);
            Assert.Equal("GET", log.HttpMethod);
            Assert.Equal("/plain-get", log.Url);
        }
    }

    [Fact]
    public async Task DisableAuditing_Endpoint_Skipped_On_Success_And_Recorded_On_Exception()
    {
        var store = new InMemorySharpAuditStore();
        await using var app = await CreateTestAppAsync(store, opts => opts.AlwaysLogOnException = true);
        using var client = app.GetTestClient();

        var okResp = await client.PostAsync("/disabled-ok", content: null);
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
        Assert.Empty(store.Logs);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.PostAsync("/disabled-fail", content: null));

        var log = Assert.Single(store.Logs);
        Assert.Equal(500, log.HttpStatusCode);
        var exText = Assert.Single(log.Exceptions);
        Assert.Contains("Disabled endpoint failed", exText);
    }

    [Fact]
    public async Task Unhandled_Exception_Normalizes_Status_To_500_And_Is_Not_Double_Recorded_With_Interceptor()
    {
        var store = new InMemorySharpAuditStore();
        await using var app = await CreateTestAppAsync(
            store,
            configureServices: services => services.AddAuditedScoped<IFailingService, FailingService>());

        using var client = app.GetTestClient();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.PostAsync("/service-fail", content: null));

        var log = Assert.Single(store.Logs);
        Assert.Equal(500, log.HttpStatusCode);
        Assert.Single(log.Actions);
        // Same exception instance thrown inside AuditingInterceptor and caught in AuditLoggingMiddleware -> recorded once!
        var exceptionText = Assert.Single(log.Exceptions);
        Assert.Contains("Service exploded", exceptionText);
    }

    [Fact]
    public async Task IncludeQueryString_Omits_When_False_And_Redacts_Sensitive_Params_When_True()
    {
        // IncludeQueryString = false
        var storeOmit = new InMemorySharpAuditStore();
        await using (var app = await CreateTestAppAsync(storeOmit, opts => opts.IncludeQueryString = false))
        {
            using var client = app.GetTestClient();
            await client.PostAsync("/ping?page=2&token=secret-tok&apiKey=k123", content: null);

            var log = Assert.Single(storeOmit.Logs);
            Assert.Equal("/ping", log.Url);
        }

        // IncludeQueryString = true
        var storeInclude = new InMemorySharpAuditStore();
        await using (var app = await CreateTestAppAsync(storeInclude, opts => opts.IncludeQueryString = true))
        {
            using var client = app.GetTestClient();
            await client.PostAsync("/ping?page=2&token=secret-tok&apiKey=k123", content: null);

            var log = Assert.Single(storeInclude.Logs);
            Assert.NotNull(log.Url);
            Assert.Contains("page=2", log.Url);
            Assert.Contains("token=***", log.Url);
            Assert.Contains("apiKey=***", log.Url);
            Assert.DoesNotContain("secret-tok", log.Url);
            Assert.DoesNotContain("k123", log.Url);
        }
    }

    [Fact]
    public async Task Captures_HttpContext_User_Claims_And_CorrelationId_Header()
    {
        var store = new InMemorySharpAuditStore();
        await using var app = await CreateTestAppAsync(store);
        using var client = app.GetTestClient();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/ping");
        request.Headers.Add("X-Correlation-Id", "corr-xyz-987");
        request.Headers.Add("X-Test-UserId", "user-42");
        request.Headers.Add("X-Test-UserName", "ahmed");
        request.Headers.Add("X-Test-TenantId", "tenant-7");
        request.Headers.UserAgent.ParseAdd("AuditTestAgent/1.0");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var log = Assert.Single(store.Logs);
        Assert.Equal("corr-xyz-987", log.CorrelationId);
        Assert.Equal("user-42", log.UserId);
        Assert.Equal("ahmed", log.UserName);
        Assert.Equal("tenant-7", log.TenantId);
        Assert.Equal("AuditTestAgent/1.0", log.BrowserInfo);
    }

    private static async Task<WebApplication> CreateTestAppAsync(
        InMemorySharpAuditStore store,
        Action<AuditingOptions>? configureOptions = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();

        builder.Services.AddAuditLogging(configureOptions);
        builder.Services.AddAuditLoggingAspNetCore();
        builder.Services.Replace(ServiceDescriptor.Singleton<ISharpAuditStore>(store));
        configureServices?.Invoke(builder.Services);

        var app = builder.Build();

        app.UseRouting();

        // Populate test ClaimsPrincipal when headers are provided (simulating Authentication middleware)
        app.Use(async (context, next) =>
        {
            var claims = new List<Claim>();
            if (context.Request.Headers.TryGetValue("X-Test-UserId", out var userId))
            {
                claims.Add(new Claim(ClaimTypes.NameIdentifier, userId.ToString()));
            }

            if (context.Request.Headers.TryGetValue("X-Test-UserName", out var userName))
            {
                claims.Add(new Claim(ClaimTypes.Name, userName.ToString()));
            }

            if (context.Request.Headers.TryGetValue("X-Test-TenantId", out var tenantId))
            {
                claims.Add(new Claim("tenant_id", tenantId.ToString()));
            }

            if (claims.Count > 0)
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
            }

            await next();
        });

        app.UseAuditLogging();

        app.MapPost("/ping", () => Results.Ok("pong"));
        app.MapGet("/plain-get", () => Results.Ok("plain"));
        app.MapGet("/audited-get", [Audited] () => Results.Ok("audited"));
        app.MapPost("/disabled-ok", [DisableAuditing] () => Results.Ok("disabled"));
        app.MapPost("/disabled-fail", [DisableAuditing] () =>
        {
            throw new InvalidOperationException("Disabled endpoint failed");
        });
        app.MapPost("/service-fail", async (IFailingService svc) =>
        {
            await svc.FailAsync();
            return Results.Ok();
        });

        await app.StartAsync();
        return app;
    }

    public interface IFailingService
    {
        Task FailAsync();
    }

    [Audited]
    public sealed class FailingService : IFailingService
    {
        public async Task FailAsync()
        {
            await Task.Yield();
            throw new InvalidOperationException("Service exploded");
        }
    }
}
