using SharpAudit.SampleApi.Domain;

namespace SharpAudit.SampleApi.Services;

/// <summary>
/// Request payload for creating a new <see cref="Product"/>.
/// </summary>
public sealed record CreateProductRequest(string Name, decimal Price, decimal InternalCost, string? ApiSecret);

/// <summary>
/// Request payload for updating an existing <see cref="Product"/>.
/// </summary>
public sealed record UpdateProductRequest(string Name, decimal Price, decimal InternalCost, string? ApiSecret);

/// <summary>
/// Defines application service operations for managing <see cref="Product"/> entities.
/// </summary>
public interface IProductService
{
    /// <summary>
    /// Retrieves all products.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of products.</returns>
    Task<IReadOnlyList<Product>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates and persists a new product.
    /// </summary>
    /// <param name="request">The product creation details.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The created product.</returns>
    Task<Product> CreateAsync(CreateProductRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates an existing product by identifier.
    /// </summary>
    /// <param name="id">The product identifier.</param>
    /// <param name="request">The updated product details.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated product, or <see langword="null"/> if no matching product exists.</returns>
    Task<Product?> UpdateAsync(int id, UpdateProductRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a product by identifier.
    /// </summary>
    /// <param name="id">The product identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the product was deleted; otherwise, <see langword="false"/>.</returns>
    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default);
}
