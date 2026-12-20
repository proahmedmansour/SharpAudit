using System.Reflection;

namespace SharpAudit.Abstractions.Contracts;

/// <summary>
/// Serializes method parameters and property values for audit logging while redacting sensitive data.
/// </summary>
public interface IAuditSerializer
{
    /// <summary>
    /// Serializes the arguments passed to a method invocation into a JSON string.
    /// </summary>
    /// <param name="methodInfo">The invoked method metadata.</param>
    /// <param name="arguments">The argument values passed to the method.</param>
    /// <returns>A JSON representation of the serialized parameters.</returns>
    string SerializeParameters(MethodInfo methodInfo, object?[] arguments);

    /// <summary>
    /// Serializes a single property or field value for audit logging.
    /// </summary>
    /// <param name="value">The value to serialize.</param>
    /// <param name="propertyName">The optional property name used to check for sensitive data.</param>
    /// <returns>The serialized string representation, or <see langword="null"/> if the value is null or ignored.</returns>
    string? SerializeValue(object? value, string? propertyName = null);

    /// <summary>
    /// Determines whether the specified name matches a configured sensitive property or parameter name.
    /// </summary>
    /// <param name="name">The property or parameter name to check.</param>
    /// <returns><see langword="true"/> if the name is considered sensitive; otherwise, <see langword="false"/>.</returns>
    bool IsSensitiveName(string name);
}
