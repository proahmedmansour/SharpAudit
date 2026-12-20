namespace SharpAudit.EntityFrameworkCore.Entities;

/// <summary>
/// Represents a persisted database record for an audited method action.
/// </summary>
public sealed class SharpAuditActionRecord
{
    /// <summary>
    /// Gets or sets the primary key of the action record.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the foreign key of the parent <see cref="SharpAuditRecord"/>.
    /// </summary>
    public Guid AuditLogId { get; set; }

    /// <summary>
    /// Gets or sets the name of the service or declaring type.
    /// </summary>
    public string ServiceName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the name of the invoked method.
    /// </summary>
    public string MethodName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the serialized JSON representation of the method parameters.
    /// </summary>
    public string Parameters { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the UTC timestamp when the method execution started.
    /// </summary>
    public DateTimeOffset ExecutionTime { get; set; }

    /// <summary>
    /// Gets or sets the execution duration in milliseconds.
    /// </summary>
    public long ExecutionDuration { get; set; }

    /// <summary>
    /// Gets or sets the JSON-serialized custom metadata properties for this action.
    /// </summary>
    public string? ExtraProperties { get; set; }
}
