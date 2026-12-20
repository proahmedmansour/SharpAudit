using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Models;
using SharpAudit.EntityFrameworkCore.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace SharpAudit.Tests.EntityFrameworkCore;

public sealed class EfCoreSharpAuditStoreTests
{
    [Fact]
    public async Task Persists_And_Retrieves_All_Four_Tables_With_Zero_Recursive_Entity_Changes()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuditLogging(opts => opts.ApplicationName = "TestApp");
        services.AddAuditLoggingEntityFrameworkCore(opts => opts.UseSqlite(connection));

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var factory = provider.GetRequiredService<IDbContextFactory<SharpAuditDbContext>>();
        await using (var setupDb = await factory.CreateDbContextAsync())
        {
            await setupDb.Database.EnsureCreatedAsync();
        }

        var manager = provider.GetRequiredService<IAuditingManager>();
        Guid savedId;

        await using (var handle = manager.BeginScope())
        {
            handle.Scope.IsHttpRequest = true;
            handle.Scope.Log.HttpMethod = "POST";
            handle.Scope.Log.Url = "/products";
            handle.Scope.Log.HttpStatusCode = 201;
            handle.Scope.Log.CorrelationId = "corr-123";
            handle.Scope.Log.Comments.Add("Created via test");
            handle.Scope.SetExtraProperty("env", "test");

            handle.Scope.AddAction(new SharpAuditActionInfo
            {
                ServiceName = "ProductService",
                MethodName = "CreateAsync",
                Parameters = "{\"name\":\"Widget\"}",
                ExecutionDuration = 12
            });

            handle.Scope.AddEntityChange(new EntityChangeInfo
            {
                ChangeType = EntityChangeType.Created,
                EntityId = "42",
                EntityTypeFullName = "Sample.Product",
                PropertyChanges =
                [
                    new EntityPropertyChangeInfo
                    {
                        PropertyName = "Name",
                        PropertyTypeFullName = typeof(string).FullName!,
                        OriginalValue = null,
                        NewValue = "Widget"
                    }
                ]
            });

            savedId = handle.Scope.Log.Id;
            await handle.SaveAsync();
        }

        await using var verifyDb = await factory.CreateDbContextAsync();
        var records = await verifyDb.AuditLogs
            .Include(x => x.Actions)
            .Include(x => x.EntityChanges)
                .ThenInclude(c => c.PropertyChanges)
            .ToListAsync();

        var record = Assert.Single(records);
        Assert.Equal(savedId, record.Id);
        Assert.Equal("TestApp", record.ApplicationName);
        Assert.Equal("POST", record.HttpMethod);
        Assert.Equal("/products", record.Url);
        Assert.Equal(201, record.HttpStatusCode);
        Assert.Equal("corr-123", record.CorrelationId);
        Assert.Contains("Created via test", record.Comments);
        Assert.Contains("env", record.ExtraProperties);

        var action = Assert.Single(record.Actions);
        Assert.Equal("ProductService", action.ServiceName);
        Assert.Equal("CreateAsync", action.MethodName);

        // Exactly 1 EntityChange -> zero recursive changes from saving SharpAuditRecord itself
        var change = Assert.Single(record.EntityChanges);
        Assert.Equal("42", change.EntityId);
        Assert.Equal((byte)EntityChangeType.Created, change.ChangeType);

        var prop = Assert.Single(change.PropertyChanges);
        Assert.Equal("Name", prop.PropertyName);
        Assert.Null(prop.OriginalValue);
        Assert.Equal("Widget", prop.NewValue);
    }

    [Fact]
    public async Task Error_Audit_Log_Persists_When_Business_DbContext_Transaction_Rolls_Back()
    {
        var dbName = $"AuditRollback_{Guid.NewGuid():N}";
        var connectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";

        // Keep shared-cache in-memory SQLite alive for the duration of the test
        await using var keeperConnection = new SqliteConnection(connectionString);
        await keeperConnection.OpenAsync();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuditLogging(opts =>
        {
            opts.ApplicationName = "RollbackTest";
            opts.AlwaysLogOnException = true;
        });
        services.AddAuditLoggingEntityFrameworkCore(opts => opts.UseSqlite(connectionString));
        services.AddDbContext<RollbackBusinessDbContext>((sp, opts) =>
            opts.UseSqlite(connectionString).UseAuditLogging(sp));

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        // Create both schemas in the shared in-memory database
        await using (var auditInit = await provider.GetRequiredService<IDbContextFactory<SharpAuditDbContext>>().CreateDbContextAsync())
        {
            await auditInit.Database.EnsureCreatedAsync();
        }

        using (var bizInitScope = provider.CreateScope())
        {
            var bizInit = bizInitScope.ServiceProvider.GetRequiredService<RollbackBusinessDbContext>();
            await bizInit.Database.ExecuteSqlRawAsync(
                "CREATE TABLE IF NOT EXISTS BusinessItems (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL);");
        }

        // Simulate a failed business transaction that rolls back while recording an error audit log
        using (var workScope = provider.CreateScope())
        {
            var manager = workScope.ServiceProvider.GetRequiredService<IAuditingManager>();
            var businessDb = workScope.ServiceProvider.GetRequiredService<RollbackBusinessDbContext>();

            await using var handle = manager.BeginScope();
            await using var tx = await businessDb.Database.BeginTransactionAsync();

            try
            {
                businessDb.BusinessItems.Add(new BusinessItem { Name = "WillRollBack" });
                await businessDb.SaveChangesAsync();

                throw new InvalidOperationException("Business failure before commit");
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                handle.Scope.AddException(ex);
                await handle.SaveAsync();
            }
        }

        // Verify business row was rolled back
        using (var checkBizScope = provider.CreateScope())
        {
            var bizDb = checkBizScope.ServiceProvider.GetRequiredService<RollbackBusinessDbContext>();
            Assert.Equal(0, await bizDb.BusinessItems.CountAsync());
        }

        // Verify error audit log WAS persisted in SharpAuditDbContext
        await using var verifyAuditDb = await provider.GetRequiredService<IDbContextFactory<SharpAuditDbContext>>().CreateDbContextAsync();
        var auditRecord = Assert.Single(await verifyAuditDb.AuditLogs.ToListAsync());
        Assert.NotNull(auditRecord.Exceptions);
        Assert.Contains("Business failure before commit", auditRecord.Exceptions);
    }

    [Fact]
    public async Task AddAuditLoggingEntityFrameworkCore_WithSchema_MapsAllTablesToTargetSchema()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuditLogging();
        services.AddAuditLoggingEntityFrameworkCore(
            opts => opts.UseSqlite("DataSource=:memory:"),
            schema: "audit");

        using var provider = services.BuildServiceProvider();
        await using var db = await provider.GetRequiredService<IDbContextFactory<SharpAuditDbContext>>().CreateDbContextAsync();

        var entityTypes = new[]
        {
            typeof(SharpAudit.EntityFrameworkCore.Entities.SharpAuditRecord),
            typeof(SharpAudit.EntityFrameworkCore.Entities.SharpAuditActionRecord),
            typeof(SharpAudit.EntityFrameworkCore.Entities.EntityChangeRecord),
            typeof(SharpAudit.EntityFrameworkCore.Entities.EntityPropertyChangeRecord)
        };

        foreach (var clrType in entityTypes)
        {
            var entityType = db.Model.FindEntityType(clrType);
            Assert.NotNull(entityType);
            Assert.Equal("audit", entityType!.GetSchema());
        }
    }

    private sealed class RollbackBusinessDbContext(DbContextOptions<RollbackBusinessDbContext> options) : DbContext(options)
    {
        public DbSet<BusinessItem> BusinessItems => Set<BusinessItem>();
    }

    private sealed class BusinessItem
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;
    }
}
