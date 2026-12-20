namespace SharpAudit.EntityFrameworkCore.Entities;

/// <summary>
/// Represents a persisted database record for an audit log entry.
/// </summary>
public sealed class SharpAuditRecord
{
    /// <summary>
    /// Gets or sets the primary key of the audit log record.
    /// </summary>
    public Guid Id { get; set; }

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
    public DateTimeOffset ExecutionTime { get; set; }

    /// <summary>
    /// Gets or sets the total execution duration in milliseconds.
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
    /// Gets or sets the HTTP request method.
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
    /// Gets or sets the JSON-serialized comments associated with the audit log.
    /// </summary>
    public string? Comments { get; set; }

    /// <summary>
    /// Gets or sets the JSON-serialized exception details captured during execution.
    /// </summary>
    public string? Exceptions { get; set; }

    /// <summary>
    /// Gets or sets the JSON-serialized custom metadata properties.
    /// </summary>
    public string? ExtraProperties { get; set; }

    /// <summary>
    /// Gets or sets the collection of audited method actions belonging to this audit log.
    /// </summary>
    public List<SharpAuditActionRecord> Actions { get; set; } = [];

    /// <summary>
    /// Gets or sets the collection of entity changes belonging to this audit log.
    /// </summary>
    public List<EntityChangeRecord> EntityChanges { get; set; } = [];
}
