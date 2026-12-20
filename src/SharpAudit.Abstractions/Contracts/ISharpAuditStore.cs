using SharpAudit.Abstractions.Models;

namespace SharpAudit.Abstractions.Contracts;

/// <summary>
/// Persists completed audit log entries to a backing store.
/// </summary>
public interface ISharpAuditStore
{
    /// <summary>
    /// Saves the specified audit log entry asynchronously.
    /// </summary>
    /// <param name="SharpAudit">The audit log entry to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous save operation.</returns>
    Task SaveAsync(SharpAuditInfo SharpAudit, CancellationToken cancellationToken = default);
}
