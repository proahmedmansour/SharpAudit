using System.Reflection;

namespace SharpAudit.Abstractions.Contracts;

/// <summary>
/// Defines rules that determine which methods, entities, and audit scopes are audited.
/// </summary>
public interface IAuditingPolicy
{
    /// <summary>
    /// Determines whether invocations of the specified method should be audited.
    /// </summary>
    /// <param name="methodInfo">The method being invoked.</param>
    /// <param name="targetType">The concrete target type, if known.</param>
    /// <returns><see langword="true"/> if the method should be audited; otherwise, <see langword="false"/>.</returns>
    bool ShouldAuditMethod(MethodInfo methodInfo, Type? targetType = null);

    /// <summary>
    /// Determines whether changes to the specified entity type should be audited.
    /// </summary>
    /// <param name="entityType">The CLR type of the entity.</param>
    /// <returns><see langword="true"/> if the entity type should be audited; otherwise, <see langword="false"/>.</returns>
    bool ShouldAuditEntity(Type entityType);

    /// <summary>
    /// Determines whether the specified audit log scope should be persisted.
    /// </summary>
    /// <param name="scope">The completed audit log scope.</param>
    /// <returns><see langword="true"/> if the audit log should be saved; otherwise, <see langword="false"/>.</returns>
    bool ShouldSaveSharpAudit(ISharpAuditScope scope);
}
