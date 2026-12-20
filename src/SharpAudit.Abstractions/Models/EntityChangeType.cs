namespace SharpAudit.Abstractions.Models;

/// <summary>
/// Specifies the type of persistence operation performed on an entity.
/// </summary>
public enum EntityChangeType : byte
{
    /// <summary>
    /// The entity was newly created.
    /// </summary>
    Created = 0,

    /// <summary>
    /// An existing entity was modified.
    /// </summary>
    Updated = 1,

    /// <summary>
    /// An existing entity was deleted.
    /// </summary>
    Deleted = 2
}
