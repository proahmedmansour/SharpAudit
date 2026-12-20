namespace SharpAudit.Abstractions.Contracts;

/// <summary>
/// Manages the lifecycle of ambient audit log scopes.
/// </summary>
public interface IAuditingManager
{
    /// <summary>
    /// Gets the currently active audit log scope, or <see langword="null"/> if no scope is active.
    /// </summary>
    ISharpAuditScope? Current { get; }

    /// <summary>
    /// Begins a new audit log scope or joins an existing ambient scope.
    /// </summary>
    /// <returns>A handle used to save and dispose the audit log scope.</returns>
    ISharpAuditSaveHandle BeginScope();
}
