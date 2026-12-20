namespace SharpAudit.Abstractions.Models;

/// <summary>
/// Represents an audited service or method invocation within an audit log scope.
/// </summary>
public sealed class SharpAuditActionInfo
{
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
    public DateTimeOffset ExecutionTime { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Gets or sets the execution duration in milliseconds.
    /// </summary>
    public long ExecutionDuration { get; set; }

    /// <summary>
    /// Gets or sets custom metadata properties associated with this action.
    /// </summary>
    public Dictionary<string, object?> ExtraProperties { get; set; } = [];
}
