using SharpAudit.Abstractions.Attributes;
using SharpAudit.SampleApi.Data;
using SharpAudit.SampleApi.Domain;
using Microsoft.EntityFrameworkCore;

namespace SharpAudit.SampleApi.Services;

/// <summary>
/// Sample <see cref="IProductService"/> implementation backed by <see cref="SampleDbContext"/>.
/// </summary>
[Audited]
public sealed class ProductService : IProductService
{
    private readonly SampleDbContext _dbContext;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProductService"/> class.
    /// </summary>
    /// <param name="dbContext">The sample database context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public ProductService(SampleDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Product>> GetAllAsync(CancellationToken cancellationToken = default)
        => await _dbContext.Products.AsNoTracking().ToListAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<Product> CreateAsync(CreateProductRequest request, CancellationToken cancellationToken = default)
    {
        var product = new Product
        {
            Name = request.Name,
            Price = request.Price,
            InternalCost = request.InternalCost,
            ApiSecret = request.ApiSecret
        };

        _dbContext.Products.Add(product);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return product;
    }

    /// <inheritdoc />
    public async Task<Product?> UpdateAsync(int id, UpdateProductRequest request, CancellationToken cancellationToken = default)
    {
        var product = await _dbContext.Products.FindAsync([id], cancellationToken);
        if (product is null)
        {
            return null;
        }

        product.Name = request.Name;
        product.Price = request.Price;
        product.InternalCost = request.InternalCost;
        product.ApiSecret = request.ApiSecret;

        await _dbContext.SaveChangesAsync(cancellationToken);
        return product;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var product = await _dbContext.Products.FindAsync([id], cancellationToken);
        if (product is null)
        {
            return false;
        }

        _dbContext.Products.Remove(product);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }
}
