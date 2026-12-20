using System.Security.Claims;
using SharpAudit.Abstractions.Contracts;
using Microsoft.AspNetCore.Http;

namespace SharpAudit.AspNetCore.Providers;

/// <summary>
/// Resolves <see cref="AuditUserInfo"/> from the current <see cref="HttpContext.User"/> claims.
/// </summary>
public sealed class HttpContextAuditUserProvider : IAuditUserProvider
{
    /// <summary>
    /// The claim type name used to resolve the tenant identifier.
    /// </summary>
    public const string TenantIdClaimType = "tenant_id";

    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Initializes a new instance of the <see cref="HttpContextAuditUserProvider"/> class.
    /// </summary>
    /// <param name="httpContextAccessor">The accessor used to obtain the current <see cref="HttpContext"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="httpContextAccessor"/> is <see langword="null"/>.</exception>
    public HttpContextAuditUserProvider(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
    }

    /// <inheritdoc />
    public AuditUserInfo GetCurrentUser()
    {
        var user = _httpContextAccessor.HttpContext?.User;
        if (user is null)
        {
            return new AuditUserInfo(null, null, null);
        }

        return new AuditUserInfo(
            UserId: user.FindFirst(ClaimTypes.NameIdentifier)?.Value,
            UserName: user.FindFirst(ClaimTypes.Name)?.Value,
            TenantId: user.FindFirst(TenantIdClaimType)?.Value);
    }
}
