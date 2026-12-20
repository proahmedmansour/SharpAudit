using SharpAudit.EntityFrameworkCore.Entities;

namespace Microsoft.EntityFrameworkCore;

/// <summary>
/// Provides extension methods for configuring audit log entity mappings on an Entity Framework Core <see cref="ModelBuilder"/>.
/// </summary>
public static class SharpAuditModelBuilderExtensions
{
    /// <summary>
    /// Configures the audit logging entity mappings using the default database schema.
    /// </summary>
    /// <param name="modelBuilder">The model builder to configure.</param>
    /// <returns>The configured <see cref="ModelBuilder"/> for chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="modelBuilder"/> is <see langword="null"/>.</exception>
    public static ModelBuilder ConfigureAuditLogging(this ModelBuilder modelBuilder)
        => modelBuilder.ConfigureAuditLogging(schema: null);

    /// <summary>
    /// Configures the audit logging entity mappings using the specified optional database schema.
    /// </summary>
    /// <param name="modelBuilder">The model builder to configure.</param>
    /// <param name="schema">The optional database schema name, or <see langword="null"/> for the default schema.</param>
    /// <returns>The configured <see cref="ModelBuilder"/> for chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="modelBuilder"/> is <see langword="null"/>.</exception>
    public static ModelBuilder ConfigureAuditLogging(this ModelBuilder modelBuilder, string? schema)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        var targetSchema = string.IsNullOrWhiteSpace(schema) ? null : schema.Trim();

        modelBuilder.Entity<SharpAuditRecord>(b =>
        {
            b.ToTable("AuditLogs", targetSchema);
            b.HasKey(x => x.Id);

            b.Property(x => x.ApplicationName).HasMaxLength(128);
            b.Property(x => x.UserId).HasMaxLength(128);
            b.Property(x => x.UserName).HasMaxLength(256);
            b.Property(x => x.TenantId).HasMaxLength(128);
            b.Property(x => x.ClientIpAddress).HasMaxLength(64);
            b.Property(x => x.BrowserInfo).HasMaxLength(512);
            b.Property(x => x.HttpMethod).HasMaxLength(16);
            b.Property(x => x.Url).HasMaxLength(2048);
            b.Property(x => x.CorrelationId).HasMaxLength(128);
            b.Property(x => x.Comments).HasMaxLength(2048);
            b.Property(x => x.Exceptions).HasMaxLength(4096);
            b.Property(x => x.ExtraProperties).HasMaxLength(4096);

            b.HasMany(x => x.Actions)
                .WithOne()
                .HasForeignKey(x => x.AuditLogId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasMany(x => x.EntityChanges)
                .WithOne()
                .HasForeignKey(x => x.AuditLogId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(x => x.ExecutionTime);
            b.HasIndex(x => x.UserId);
            b.HasIndex(x => x.CorrelationId);
        });

        modelBuilder.Entity<SharpAuditActionRecord>(b =>
        {
            b.ToTable("AuditLogActions", targetSchema);
            b.HasKey(x => x.Id);

            b.Property(x => x.ServiceName).HasMaxLength(256).IsRequired();
            b.Property(x => x.MethodName).HasMaxLength(128).IsRequired();
            b.Property(x => x.Parameters).HasMaxLength(4096).IsRequired();
            b.Property(x => x.ExtraProperties).HasMaxLength(4096);

            b.HasIndex(x => x.AuditLogId);
        });

        modelBuilder.Entity<EntityChangeRecord>(b =>
        {
            b.ToTable("AuditLogEntityChanges", targetSchema);
            b.HasKey(x => x.Id);

            b.Property(x => x.EntityId).HasMaxLength(128).IsRequired();
            b.Property(x => x.EntityTypeFullName).HasMaxLength(256).IsRequired();
            b.Property(x => x.ExtraProperties).HasMaxLength(4096);

            b.HasMany(x => x.PropertyChanges)
                .WithOne()
                .HasForeignKey(x => x.EntityChangeId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(x => x.AuditLogId);
            b.HasIndex(x => new { x.EntityTypeFullName, x.EntityId });
        });

        modelBuilder.Entity<EntityPropertyChangeRecord>(b =>
        {
            b.ToTable("AuditLogEntityPropertyChanges", targetSchema);
            b.HasKey(x => x.Id);

            b.Property(x => x.PropertyName).HasMaxLength(128).IsRequired();
            b.Property(x => x.PropertyTypeFullName).HasMaxLength(256).IsRequired();
            b.Property(x => x.OriginalValue).HasMaxLength(2048);
            b.Property(x => x.NewValue).HasMaxLength(2048);

            b.HasIndex(x => x.EntityChangeId);
        });

        return modelBuilder;
    }
}
