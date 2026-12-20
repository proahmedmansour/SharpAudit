namespace SharpAudit.Abstractions.Models;

/// <summary>
/// Represents a complete audit log entry capturing request, user, action, entity change, and exception details.
/// </summary>
public sealed class SharpAuditInfo
{
    /// <summary>
    /// Gets or sets the unique identifier for this audit log entry.
    /// </summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// Gets or sets the name of the application that generated the audit log.
    /// </summary>
    public string? ApplicationName { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the user who initiated the operation.
    /// </summary>
    public string? UserId { get; set; }

    /// <summary>
    /// Gets or sets the username of the user who initiated the operation.
    /// </summary>
    public string? UserName { get; set; }

    /// <summary>
    /// Gets or sets the tenant identifier associated with the operation.
    /// </summary>
    public string? TenantId { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the audit scope started.
    /// </summary>
    public DateTimeOffset ExecutionTime { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Gets or sets the total execution duration of the audit scope in milliseconds.
    /// </summary>
    public long ExecutionDuration { get; set; }

    /// <summary>
    /// Gets or sets the client IP address for HTTP requests.
    /// </summary>
    public string? ClientIpAddress { get; set; }

    /// <summary>
    /// Gets or sets the client browser or user-agent string.
    /// </summary>
    public string? BrowserInfo { get; set; }

    /// <summary>
    /// Gets or sets the HTTP request method (e.g., GET, POST).
    /// </summary>
    public string? HttpMethod { get; set; }

    /// <summary>
    /// Gets or sets the request URL path (and optional query string).
    /// </summary>
    public string? Url { get; set; }

    /// <summary>
    /// Gets or sets the HTTP response status code.
    /// </summary>
    public int? HttpStatusCode { get; set; }

    /// <summary>
    /// Gets or sets the correlation identifier for tracing related operations.
    /// </summary>
    public string? CorrelationId { get; set; }

    /// <summary>
    /// Gets or sets informational comments attached to the audit log.
    /// </summary>
    public List<string> Comments { get; set; } = [];

    /// <summary>
    /// Gets or sets formatted exception details captured during execution.
    /// </summary>
    public List<string> Exceptions { get; set; } = [];

    /// <summary>
    /// Gets or sets the list of audited method actions executed within this scope.
    /// </summary>
    public List<SharpAuditActionInfo> Actions { get; set; } = [];

    /// <summary>
    /// Gets or sets the list of entity changes recorded within this scope.
    /// </summary>
    public List<EntityChangeInfo> EntityChanges { get; set; } = [];

    /// <summary>
    /// Gets or sets custom metadata properties associated with the audit log.
    /// </summary>
    public Dictionary<string, object?> ExtraProperties { get; set; } = [];
}
