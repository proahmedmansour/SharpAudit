namespace SharpAudit.Abstractions.Contracts;

/// <summary>
/// Represents an active audit log scope handle that can be explicitly saved and disposed.
/// </summary>
public interface ISharpAuditSaveHandle : IAsyncDisposable, IDisposable
{
    /// <summary>
    /// Gets the audit log scope associated with this handle.
    /// </summary>
    ISharpAuditScope Scope { get; }

    /// <summary>
    /// Persists the audit log scope if this handle owns the outermost scope.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous save operation.</returns>
    Task SaveAsync(CancellationToken cancellationToken = default);
}
