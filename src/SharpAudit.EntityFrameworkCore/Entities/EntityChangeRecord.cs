namespace SharpAudit.EntityFrameworkCore.Entities;

/// <summary>
/// Represents a persisted database record for a tracked entity change.
/// </summary>
public sealed class EntityChangeRecord
{
    /// <summary>
    /// Gets or sets the primary key of the entity change record.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the foreign key of the parent <see cref="SharpAuditRecord"/>.
    /// </summary>
    public Guid AuditLogId { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the entity change was captured.
    /// </summary>
    public DateTimeOffset ChangeTime { get; set; }

    /// <summary>
    /// Gets or sets the numeric representation of the <see cref="Abstractions.Models.EntityChangeType"/>.
    /// </summary>
    public byte ChangeType { get; set; }

    /// <summary>
    /// Gets or sets the formatted primary key identifier of the changed entity.
    /// </summary>
    public string EntityId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the full CLR type name of the changed entity.
    /// </summary>
    public string EntityTypeFullName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the JSON-serialized custom metadata properties for this entity change.
    /// </summary>
    public string? ExtraProperties { get; set; }

    /// <summary>
    /// Gets or sets the collection of individual property changes for this entity.
    /// </summary>
    public List<EntityPropertyChangeRecord> PropertyChanges { get; set; } = [];
}
