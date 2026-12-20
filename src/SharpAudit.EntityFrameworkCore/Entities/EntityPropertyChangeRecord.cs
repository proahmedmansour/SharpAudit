namespace SharpAudit.EntityFrameworkCore.Entities;

/// <summary>
/// Represents a persisted database record for a single changed property on an audited entity.
/// </summary>
public sealed class EntityPropertyChangeRecord
{
    /// <summary>
    /// Gets or sets the primary key of the property change record.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the foreign key of the parent <see cref="EntityChangeRecord"/>.
    /// </summary>
    public Guid EntityChangeId { get; set; }

    /// <summary>
    /// Gets or sets the name of the modified property.
    /// </summary>
    public string PropertyName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the full CLR type name of the property.
    /// </summary>
    public string PropertyTypeFullName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the serialized value before the change.
    /// </summary>
    public string? OriginalValue { get; set; }

    /// <summary>
    /// Gets or sets the serialized value after the change.
    /// </summary>
    public string? NewValue { get; set; }
}
