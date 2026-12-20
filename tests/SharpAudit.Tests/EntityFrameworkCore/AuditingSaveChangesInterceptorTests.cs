using SharpAudit.Abstractions.Attributes;
using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Models;
using SharpAudit.Abstractions.Options;
using SharpAudit.EntityFrameworkCore.Interceptors;
using SharpAudit.Tests.Fakes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace SharpAudit.Tests.EntityFrameworkCore;

public sealed class AuditingSaveChangesInterceptorTests
{
    [Fact]
    public async Task Tracks_Created_Updated_Deleted_And_Resolves_AutoIncrement_Temporary_Keys()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store, connection);

        await EnsureSchemaCreatedAsync(provider);

        int createdId;

        // Created
        using (var diScope = provider.CreateScope())
        {
            var manager = diScope.ServiceProvider.GetRequiredService<IAuditingManager>();
            var db = diScope.ServiceProvider.GetRequiredService<TestBusinessDbContext>();

            await using var handle = manager.BeginScope();
            var item = new TrackedItem
            {
                Sku = "SKU-001",
                Name = "Keyboard",
                Price = 99.95m,
                InternalCost = 40m,
                ApiSecret = "secret-v1",
                BinaryBlob = [1, 2, 3]
            };

            db.Items.Add(item);
            await db.SaveChangesAsync();
            createdId = item.Id;
        }

        Assert.True(createdId > 0);
        var createLog = Assert.Single(store.Logs);
        var createChange = Assert.Single(createLog.EntityChanges);
        Assert.Equal(EntityChangeType.Created, createChange.ChangeType);
        Assert.Equal(createdId.ToString(), createChange.EntityId);
        Assert.Equal(typeof(TrackedItem).FullName, createChange.EntityTypeFullName);

        // Verify temporary key property was refreshed to the DB-generated ID
        var idProp = Assert.Single(createChange.PropertyChanges, p => p.PropertyName == nameof(TrackedItem.Id));
        Assert.Null(idProp.OriginalValue);
        Assert.Equal(createdId.ToString(), idProp.NewValue);

        // Verify [DisableAuditing] property and byte[] were omitted
        Assert.DoesNotContain(createChange.PropertyChanges, p => p.PropertyName == nameof(TrackedItem.InternalCost));
        Assert.DoesNotContain(createChange.PropertyChanges, p => p.PropertyName == nameof(TrackedItem.BinaryBlob));

        // Verify SensitivePropertyNames redaction
        var secretProp = Assert.Single(createChange.PropertyChanges, p => p.PropertyName == nameof(TrackedItem.ApiSecret));
        Assert.Null(secretProp.OriginalValue);
        Assert.Equal("***", secretProp.NewValue);

        store.Clear();

        // Updated
        using (var diScope = provider.CreateScope())
        {
            var manager = diScope.ServiceProvider.GetRequiredService<IAuditingManager>();
            var db = diScope.ServiceProvider.GetRequiredService<TestBusinessDbContext>();

            await using var handle = manager.BeginScope();
            var item = await db.Items.SingleAsync(x => x.Id == createdId);
            item.Name = "Mechanical Keyboard";
            item.ApiSecret = "secret-v2";
            await db.SaveChangesAsync();
        }

        var updateLog = Assert.Single(store.Logs);
        var updateChange = Assert.Single(updateLog.EntityChanges);
        Assert.Equal(EntityChangeType.Updated, updateChange.ChangeType);
        Assert.Equal(createdId.ToString(), updateChange.EntityId);
        Assert.Equal(2, updateChange.PropertyChanges.Count);

        var nameChange = Assert.Single(updateChange.PropertyChanges, p => p.PropertyName == nameof(TrackedItem.Name));
        Assert.Equal("Keyboard", nameChange.OriginalValue);
        Assert.Equal("Mechanical Keyboard", nameChange.NewValue);

        var updatedSecret = Assert.Single(updateChange.PropertyChanges, p => p.PropertyName == nameof(TrackedItem.ApiSecret));
        Assert.Equal("***", updatedSecret.OriginalValue);
        Assert.Equal("***", updatedSecret.NewValue);

        store.Clear();

        // Deleted
        using (var diScope = provider.CreateScope())
        {
            var manager = diScope.ServiceProvider.GetRequiredService<IAuditingManager>();
            var db = diScope.ServiceProvider.GetRequiredService<TestBusinessDbContext>();

            await using var handle = manager.BeginScope();
            var item = await db.Items.SingleAsync(x => x.Id == createdId);
            db.Items.Remove(item);
            await db.SaveChangesAsync();
        }

        var deleteLog = Assert.Single(store.Logs);
        var deleteChange = Assert.Single(deleteLog.EntityChanges);
        Assert.Equal(EntityChangeType.Deleted, deleteChange.ChangeType);
        Assert.Equal(createdId.ToString(), deleteChange.EntityId);
        Assert.All(deleteChange.PropertyChanges, p => Assert.Null(p.NewValue));
        Assert.Equal("***", Assert.Single(deleteChange.PropertyChanges, p => p.PropertyName == nameof(TrackedItem.ApiSecret)).OriginalValue);
    }

    [Fact]
    public async Task Formats_Composite_Primary_Key_As_KeyValue_Pairs()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store, connection);

        await EnsureSchemaCreatedAsync(provider);

        using (var diScope = provider.CreateScope())
        {
            var manager = diScope.ServiceProvider.GetRequiredService<IAuditingManager>();
            var db = diScope.ServiceProvider.GetRequiredService<TestBusinessDbContext>();

            await using var handle = manager.BeginScope();
            db.CompositeLines.Add(new CompositeOrderLine
            {
                OrderId = 10,
                LineNumber = 2,
                Quantity = 5
            });
            await db.SaveChangesAsync();
        }

        var log = Assert.Single(store.Logs);
        var change = Assert.Single(log.EntityChanges);
        Assert.Equal("OrderId=10,LineNumber=2", change.EntityId);
    }

    [Fact]
    public async Task Disconnected_Update_Suppresses_Unchanged_Properties_And_NoOp_Updates()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store, connection);

        await EnsureSchemaCreatedAsync(provider);

        TrackedItem seeded;
        using (var seedScope = provider.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<TestBusinessDbContext>();
            seeded = new TrackedItem { Sku = "SKU-DISC", Name = "Mouse", Price = 25m };
            db.Items.Add(seeded);
            await db.SaveChangesAsync();
        }

        // Completely disconnected Update() where EF Core marks all properties IsModified=true with OriginalValue == CurrentValue
        using (var diScope = provider.CreateScope())
        {
            var manager = diScope.ServiceProvider.GetRequiredService<IAuditingManager>();
            var db = diScope.ServiceProvider.GetRequiredService<TestBusinessDbContext>();

            await using var handle = manager.BeginScope();
            var detached = new TrackedItem
            {
                Id = seeded.Id,
                Sku = seeded.Sku,
                Name = seeded.Name,
                Price = seeded.Price
            };
            db.Items.Update(detached);
            await db.SaveChangesAsync();
        }

        // No actual property values differed -> empty scope skipped
        Assert.Empty(store.Logs);

        // Update where OriginalValues differs on only one property while all properties are marked IsModified = true
        using (var diScope = provider.CreateScope())
        {
            var manager = diScope.ServiceProvider.GetRequiredService<IAuditingManager>();
            var db = diScope.ServiceProvider.GetRequiredService<TestBusinessDbContext>();

            await using var handle = manager.BeginScope();
            var detached = new TrackedItem
            {
                Id = seeded.Id,
                Sku = seeded.Sku,
                Name = "Wireless Mouse",
                Price = seeded.Price
            };
            var entry = db.Items.Update(detached);
            entry.OriginalValues[nameof(TrackedItem.Name)] = "Mouse";
            await db.SaveChangesAsync();
        }

        var log = Assert.Single(store.Logs);
        var change = Assert.Single(log.EntityChanges);
        var singleDiff = Assert.Single(change.PropertyChanges);
        Assert.Equal(nameof(TrackedItem.Name), singleDiff.PropertyName);
        Assert.Equal("Mouse", singleDiff.OriginalValue);
        Assert.Equal("Wireless Mouse", singleDiff.NewValue);
    }

    [Fact]
    public async Task SaveChangesFailedAsync_Clears_Pending_Snapshots_Without_Emitting_False_Changes()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store, connection);

        await EnsureSchemaCreatedAsync(provider);

        // Seed SKU-UNIQUE outside audit scope
        using (var seedScope = provider.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<TestBusinessDbContext>();
            db.Items.Add(new TrackedItem { Sku = "SKU-UNIQUE", Name = "First", Price = 10m });
            await db.SaveChangesAsync();
        }

        using (var diScope = provider.CreateScope())
        {
            var manager = diScope.ServiceProvider.GetRequiredService<IAuditingManager>();
            var db = diScope.ServiceProvider.GetRequiredService<TestBusinessDbContext>();

            await using var handle = manager.BeginScope();
            db.Items.Add(new TrackedItem { Sku = "SKU-UNIQUE", Name = "Duplicate", Price = 20m });

            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            handle.Scope.AddException(ex);
        }

        var failedLog = Assert.Single(store.Logs);
        Assert.Single(failedLog.Exceptions);
        Assert.Empty(failedLog.EntityChanges);
    }

    [Fact]
    public async Task Skips_DisableAuditing_Entities_And_NoOps_Without_Ambient_Scope()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store, connection);

        await EnsureSchemaCreatedAsync(provider);

        // Save outside any BeginScope() -> no-op
        using (var diScope = provider.CreateScope())
        {
            var db = diScope.ServiceProvider.GetRequiredService<TestBusinessDbContext>();
            db.Items.Add(new TrackedItem { Sku = "SKU-NOSCOPE", Name = "NoScope", Price = 1m });
            await db.SaveChangesAsync();
        }

        Assert.Empty(store.Logs);

        // Save [DisableAuditing] entity inside active scope -> ignored
        using (var diScope = provider.CreateScope())
        {
            var manager = diScope.ServiceProvider.GetRequiredService<IAuditingManager>();
            var db = diScope.ServiceProvider.GetRequiredService<TestBusinessDbContext>();

            await using var handle = manager.BeginScope();
            db.ExcludedEntities.Add(new ExcludedEntity { Label = "SecretRow" });
            await db.SaveChangesAsync();
        }

        Assert.Empty(store.Logs);
    }

    private static ServiceProvider BuildServiceProvider(
        ISharpAuditStore store,
        SqliteConnection connection,
        Action<AuditingOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuditLogging(configure);
        services.Replace(ServiceDescriptor.Singleton(store));
        services.TryAddSingleton<AuditingSaveChangesInterceptor>();
        services.AddDbContext<TestBusinessDbContext>((sp, opts) =>
            opts.UseSqlite(connection).UseAuditLogging(sp));

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static async Task EnsureSchemaCreatedAsync(ServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TestBusinessDbContext>();
        await db.Database.EnsureCreatedAsync();
    }

    private sealed class TestBusinessDbContext(DbContextOptions<TestBusinessDbContext> options) : DbContext(options)
    {
        public DbSet<TrackedItem> Items => Set<TrackedItem>();

        public DbSet<CompositeOrderLine> CompositeLines => Set<CompositeOrderLine>();

        public DbSet<ExcludedEntity> ExcludedEntities => Set<ExcludedEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<TrackedItem>(b =>
            {
                b.HasKey(x => x.Id);
                b.HasIndex(x => x.Sku).IsUnique();
            });

            modelBuilder.Entity<CompositeOrderLine>(b =>
            {
                b.HasKey(x => new { x.OrderId, x.LineNumber });
            });

            modelBuilder.Entity<ExcludedEntity>(b =>
            {
                b.HasKey(x => x.Id);
            });
        }
    }

    private sealed class TrackedItem
    {
        public int Id { get; set; }

        public string Sku { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public decimal Price { get; set; }

        [DisableAuditing]
        public decimal InternalCost { get; set; }

        public string? ApiSecret { get; set; }

        public byte[]? BinaryBlob { get; set; }
    }

    private sealed class CompositeOrderLine
    {
        public int OrderId { get; set; }

        public int LineNumber { get; set; }

        public int Quantity { get; set; }
    }

    [DisableAuditing]
    private sealed class ExcludedEntity
    {
        public int Id { get; set; }

        public string Label { get; set; } = string.Empty;
    }
}
