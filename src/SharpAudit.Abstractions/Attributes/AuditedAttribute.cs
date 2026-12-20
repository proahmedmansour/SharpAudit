namespace SharpAudit.Abstractions.Attributes;

/// <summary>
/// Marks a class, method, or property as explicitly eligible for audit logging.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class AuditedAttribute : Attribute
{
}
