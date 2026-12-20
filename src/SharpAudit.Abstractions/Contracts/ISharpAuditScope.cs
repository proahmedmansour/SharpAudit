using SharpAudit.Abstractions.Models;

namespace SharpAudit.Abstractions.Contracts;

/// <summary>
/// Represents an ambient audit logging scope that collects actions, entity changes, and exceptions.
/// </summary>
public interface ISharpAuditScope
{
    /// <summary>
    /// Gets the underlying audit log entry for this scope.
    /// </summary>
    SharpAuditInfo Log { get; }

    /// <summary>
    /// Gets or sets a value indicating whether this scope represents an HTTP request.
    /// </summary>
    bool IsHttpRequest { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether auditing has been explicitly disabled for this scope.
    /// </summary>
    bool IsAuditingDisabled { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether auditing has been explicitly forced for this scope.
    /// </summary>
    bool IsAuditingForced { get; set; }

    /// <summary>
    /// Records an executed method action within this scope.
    /// </summary>
    /// <param name="action">The action details to add.</param>
    void AddAction(SharpAuditActionInfo action);

    /// <summary>
    /// Records an entity change within this scope.
    /// </summary>
    /// <param name="entityChange">The entity change details to add.</param>
    void AddEntityChange(EntityChangeInfo entityChange);

    /// <summary>
    /// Records an exception that occurred within this scope.
    /// </summary>
    /// <param name="exception">The exception to record.</param>
    void AddException(Exception exception);

    /// <summary>
    /// Sets a custom metadata property on the audit log entry.
    /// </summary>
    /// <param name="key">The property key.</param>
    /// <param name="value">The property value.</param>
    void SetExtraProperty(string key, object? value);
}
