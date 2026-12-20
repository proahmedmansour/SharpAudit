namespace SharpAudit.Abstractions.Attributes;

/// <summary>
/// Excludes a class, method, property, or parameter from audit logging.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Parameter, AllowMultiple = false, Inherited = true)]
public sealed class DisableAuditingAttribute : Attribute
{
}
