using SharpAudit.Abstractions.Attributes;

namespace SharpAudit.SampleApi.Domain;

/// <summary>
/// Represents a sample product domain entity tracked by audit logging.
/// </summary>
public sealed class Product
{
    /// <summary>
    /// Gets or sets the unique product identifier.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Gets or sets the display name of the product.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the retail price of the product.
    /// </summary>
    public decimal Price { get; set; }

    /// <summary>
    /// Gets or sets the internal cost of the product, excluded from audit logging.
    /// </summary>
    [DisableAuditing]
    public decimal InternalCost { get; set; }

    /// <summary>
    /// Gets or sets an optional API secret associated with the product, redacted during audit serialization.
    /// </summary>
    public string? ApiSecret { get; set; }
}
