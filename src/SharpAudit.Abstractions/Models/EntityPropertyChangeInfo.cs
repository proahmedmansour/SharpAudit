namespace SharpAudit.Abstractions.Models;

/// <summary>
/// Represents a change to a single property of an audited entity.
/// </summary>
public sealed class EntityPropertyChangeInfo
{
    /// <summary>
    /// Gets or sets the name of the modified property.
    /// </summary>
    public string PropertyName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the full CLR type name of the property.
    /// </summary>
    public string PropertyTypeFullName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the serialized value before the change, or <see langword="null"/> for newly created entities.
    /// </summary>
    public string? OriginalValue { get; set; }

    /// <summary>
    /// Gets or sets the serialized value after the change, or <see langword="null"/> for deleted entities.
    /// </summary>
    public string? NewValue { get; set; }
}
