using System.Net;
using System.Net.Http.Json;
using SharpAudit.Abstractions.Models;
using SharpAudit.EntityFrameworkCore.Entities;
using SharpAudit.SampleApi.Domain;
using SharpAudit.SampleApi.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace SharpAudit.Tests.SampleApi;

public sealed class SampleApiSmokeTests
{
    [Fact]
    public async Task Post_Product_Audits_Service_And_Entity_Changes_And_Get_AuditLogs_Does_Not_Audit_Itself()
    {
        var dbName = $"SampleSmoke_{Guid.NewGuid():N}";
        var connectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";

        await using var keeperConnection = new SqliteConnection(connectionString);
        await keeperConnection.OpenAsync();

        await using var factory = new SampleApiWebApplicationFactory(connectionString);
        using var client = factory.CreateClient();

        // 1. POST /products creates product, invokes intercepted ProductService + EF Core tracking
        var createRequest = new CreateProductRequest(
            Name: "Audit Widget",
            Price: 49.99m,
            InternalCost: 12.50m,
            ApiSecret: "top-secret-api-key");

        var createResponse = await client.PostAsJsonAsync("/products", createRequest);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var createdProduct = await createResponse.Content.ReadFromJsonAsync<Product>();
        Assert.NotNull(createdProduct);
        Assert.True(createdProduct!.Id > 0);
        Assert.Equal("Audit Widget", createdProduct.Name);

        // 2. GET /audit-logs returns the captured audit log record
        var firstAuditLogs = await client.GetFromJsonAsync<List<SharpAuditRecord>>("/audit-logs");
        Assert.NotNull(firstAuditLogs);
        var SharpAudit = Assert.Single(firstAuditLogs!);

        Assert.Equal("SharpAudit.SampleApi", SharpAudit.ApplicationName);
        Assert.Equal("POST", SharpAudit.HttpMethod);
        Assert.Equal("/products", SharpAudit.Url);
        Assert.Equal(201, SharpAudit.HttpStatusCode);

        // Verify intercepted service action captured and ApiSecret redacted in Parameters
        var action = Assert.Single(SharpAudit.Actions);
        Assert.Equal(nameof(IProductService.CreateAsync), action.MethodName);
        Assert.Contains("***", action.Parameters);
        Assert.DoesNotContain("top-secret-api-key", action.Parameters);

        // Verify EF Core entity change captured with resolved EntityId, redacted ApiSecret, omitted InternalCost
        var entityChange = Assert.Single(SharpAudit.EntityChanges);
        Assert.Equal((byte)EntityChangeType.Created, entityChange.ChangeType);
        Assert.Equal(createdProduct.Id.ToString(), entityChange.EntityId);
        Assert.Equal(typeof(Product).FullName, entityChange.EntityTypeFullName);

        Assert.DoesNotContain(entityChange.PropertyChanges, p => p.PropertyName == nameof(Product.InternalCost));

        var secretChange = Assert.Single(entityChange.PropertyChanges, p => p.PropertyName == nameof(Product.ApiSecret));
        Assert.Null(secretChange.OriginalValue);
        Assert.Equal("***", secretChange.NewValue);

        var nameChange = Assert.Single(entityChange.PropertyChanges, p => p.PropertyName == nameof(Product.Name));
        Assert.Equal("Audit Widget", nameChange.NewValue);

        // 3. Call GET /audit-logs a second time to verify [DisableAuditing] prevented self-auditing
        var secondAuditLogs = await client.GetFromJsonAsync<List<SharpAuditRecord>>("/audit-logs");
        Assert.NotNull(secondAuditLogs);
        Assert.Single(secondAuditLogs!);
    }

    private sealed class SampleApiWebApplicationFactory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default"] = connectionString
                });
            });
        }
    }
}
