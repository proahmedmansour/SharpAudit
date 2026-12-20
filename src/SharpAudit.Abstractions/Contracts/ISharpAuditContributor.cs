using SharpAudit.Abstractions.Models;

namespace SharpAudit.Abstractions.Contracts;

/// <summary>
/// Provides context to an <see cref="ISharpAuditContributor"/> when enriching an audit log entry.
/// </summary>
/// <param name="SharpAudit">The audit log entry being enriched.</param>
/// <param name="ServiceProvider">The scoped service provider for resolving dependencies.</param>
public sealed record SharpAuditContributionContext(SharpAuditInfo SharpAudit, IServiceProvider ServiceProvider);

/// <summary>
/// Enriches an <see cref="SharpAuditInfo"/> entry before it is evaluated and persisted.
/// </summary>
public interface ISharpAuditContributor
{
    /// <summary>
    /// Contributes additional information to the current audit log entry.
    /// </summary>
    /// <param name="context">The contribution context containing the audit log and service provider.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous contribution operation.</returns>
    Task ContributeAsync(SharpAuditContributionContext context, CancellationToken cancellationToken = default);
}
