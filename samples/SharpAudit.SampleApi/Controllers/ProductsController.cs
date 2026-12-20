using SharpAudit.Abstractions.Attributes;
using SharpAudit.EntityFrameworkCore.Entities;
using SharpAudit.EntityFrameworkCore.EntityFrameworkCore;
using SharpAudit.SampleApi.Domain;
using SharpAudit.SampleApi.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SharpAudit.SampleApi.Controllers;

/// <summary>
/// Exposes CRUD endpoints for products and a query endpoint for recorded audit logs.
/// </summary>
[ApiController]
public sealed class ProductsController : ControllerBase
{
    private readonly IProductService _productService;
    private readonly IDbContextFactory<SharpAuditDbContext> _auditDbContextFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProductsController"/> class.
    /// </summary>
    /// <param name="productService">The product application service.</param>
    /// <param name="auditDbContextFactory">The factory for querying persisted audit logs.</param>
    public ProductsController(
        IProductService productService,
        IDbContextFactory<SharpAuditDbContext> auditDbContextFactory)
    {
        _productService = productService;
        _auditDbContextFactory = auditDbContextFactory;
    }

    /// <summary>
    /// Retrieves all products.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A list of all products.</returns>
    [HttpGet("/products")]
    public async Task<ActionResult<IReadOnlyList<Product>>> GetAll(CancellationToken cancellationToken)
    {
        var products = await _productService.GetAllAsync(cancellationToken);
        return Ok(products);
    }

    /// <summary>
    /// Creates a new product.
    /// </summary>
    /// <param name="request">The product creation payload.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The newly created product.</returns>
    [HttpPost("/products")]
    public async Task<ActionResult<Product>> Create([FromBody] CreateProductRequest request, CancellationToken cancellationToken)
    {
        var created = await _productService.CreateAsync(request, cancellationToken);
        return Created($"/products/{created.Id}", created);
    }

    /// <summary>
    /// Updates an existing product by identifier.
    /// </summary>
    /// <param name="id">The product identifier.</param>
    /// <param name="request">The product update payload.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated product, or <see cref="NotFoundResult"/> if not found.</returns>
    [HttpPut("/products/{id:int}")]
    public async Task<ActionResult<Product>> Update(int id, [FromBody] UpdateProductRequest request, CancellationToken cancellationToken)
    {
        var updated = await _productService.UpdateAsync(id, request, cancellationToken);
        return updated is null ? NotFound() : Ok(updated);
    }

    /// <summary>
    /// Deletes a product by identifier.
    /// </summary>
    /// <param name="id">The product identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see cref="NoContentResult"/> if deleted, or <see cref="NotFoundResult"/> if not found.</returns>
    [HttpDelete("/products/{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var deleted = await _productService.DeleteAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }

    /// <summary>
    /// Retrieves recorded audit logs ordered by most recent execution time.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A list of persisted audit log records including actions and entity changes.</returns>
    [DisableAuditing]
    [HttpGet("/audit-logs")]
    public async Task<ActionResult<IReadOnlyList<SharpAuditRecord>>> GetAuditLogs(CancellationToken cancellationToken)
    {
        await using var auditDb = await _auditDbContextFactory.CreateDbContextAsync(cancellationToken);
        var logs = await auditDb.AuditLogs
            .AsNoTracking()
            .Include(x => x.Actions)
            .Include(x => x.EntityChanges)
                .ThenInclude(c => c.PropertyChanges)
            .ToListAsync(cancellationToken);

        var ordered = logs
            .OrderByDescending(x => x.ExecutionTime)
            .ToList();

        return Ok(ordered);
    }
}
