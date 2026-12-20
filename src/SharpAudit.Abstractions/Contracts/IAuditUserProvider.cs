namespace SharpAudit.Abstractions.Contracts;

/// <summary>
/// Represents the current user identity associated with an audit log entry.
/// </summary>
/// <param name="UserId">The unique identifier of the current user, if available.</param>
/// <param name="UserName">The username of the current user, if available.</param>
/// <param name="TenantId">The tenant identifier of the current user, if available.</param>
public sealed record AuditUserInfo(string? UserId, string? UserName, string? TenantId);

/// <summary>
/// Resolves information about the current user for audit logging.
/// </summary>
public interface IAuditUserProvider
{
    /// <summary>
    /// Gets the current user information.
    /// </summary>
    /// <returns>An <see cref="AuditUserInfo"/> describing the current user.</returns>
    AuditUserInfo GetCurrentUser();
}
