using SharpAudit.Abstractions.Contracts;

namespace SharpAudit.Core.Providers;

/// <summary>
/// Default <see cref="IAuditUserProvider"/> implementation that returns an empty <see cref="AuditUserInfo"/>.
/// </summary>
public sealed class NullAuditUserProvider : IAuditUserProvider
{
    private static readonly AuditUserInfo EmptyUser = new(null, null, null);

    /// <inheritdoc />
    public AuditUserInfo GetCurrentUser() => EmptyUser;
}
