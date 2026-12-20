using SharpAudit.EntityFrameworkCore.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace SharpAudit.EntityFrameworkCore.EntityFrameworkCore;

/// <summary>
/// Configuration options for <see cref="SharpAuditDbContext"/>.
/// </summary>
public sealed class SharpAuditEntityFrameworkCoreOptions
{
    /// <summary>
    /// Gets or sets the optional database schema name used for audit log tables.
    /// </summary>
    public string? Schema { get; set; }
}

/// <summary>
/// Entity Framework Core <see cref="DbContext"/> used to persist audit log records.
/// </summary>
public sealed class SharpAuditDbContext : DbContext
{
    internal string? Schema { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="SharpAuditDbContext"/> class.
    /// </summary>
    /// <param name="options">The <see cref="DbContextOptions{TContext}"/> for this context.</param>
    /// <param name="efOptions">Optional Entity Framework Core schema configuration.</param>
    public SharpAuditDbContext(
        DbContextOptions<SharpAuditDbContext> options,
        SharpAuditEntityFrameworkCoreOptions? efOptions = null)
        : base(options)
    {
        Schema = efOptions?.Schema;
    }

    /// <summary>
    /// Gets the <see cref="DbSet{TEntity}"/> of audit log records.
    /// </summary>
    public DbSet<SharpAuditRecord> AuditLogs => Set<SharpAuditRecord>();

    /// <summary>
    /// Gets the <see cref="DbSet{TEntity}"/> of audit log action records.
    /// </summary>
    public DbSet<SharpAuditActionRecord> AuditLogActions => Set<SharpAuditActionRecord>();

    /// <summary>
    /// Gets the <see cref="DbSet{TEntity}"/> of entity change records.
    /// </summary>
    public DbSet<EntityChangeRecord> AuditLogEntityChanges => Set<EntityChangeRecord>();

    /// <summary>
    /// Gets the <see cref="DbSet{TEntity}"/> of entity property change records.
    /// </summary>
    public DbSet<EntityPropertyChangeRecord> AuditLogEntityPropertyChanges => Set<EntityPropertyChangeRecord>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ConfigureAuditLogging(Schema);
    }
}

internal sealed class SharpAuditModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime)
        => context is SharpAuditDbContext auditContext
            ? (context.GetType(), auditContext.Schema, designTime)
            : (object)(context.GetType(), designTime);
}
