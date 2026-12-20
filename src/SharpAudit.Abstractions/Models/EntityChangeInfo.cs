namespace SharpAudit.Abstractions.Models;

/// <summary>
/// Represents a tracked change to a persisted entity within an audit log scope.
/// </summary>
public sealed class EntityChangeInfo
{
    /// <summary>
    /// Gets or sets the UTC timestamp when the entity change was captured.
    /// </summary>
    public DateTimeOffset ChangeTime { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Gets or sets the kind of change applied to the entity.
    /// </summary>
    public EntityChangeType ChangeType { get; set; }

    /// <summary>
    /// Gets or sets the formatted primary key identifier of the entity.
    /// </summary>
    public string EntityId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the full CLR type name of the entity.
    /// </summary>
    public string EntityTypeFullName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the list of individual property changes for this entity.
    /// </summary>
    public List<EntityPropertyChangeInfo> PropertyChanges { get; set; } = [];

    /// <summary>
    /// Gets or sets custom metadata properties associated with this entity change.
    /// </summary>
    public Dictionary<string, object?> ExtraProperties { get; set; } = [];
}
