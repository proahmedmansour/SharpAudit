using SharpAudit.SampleApi.Domain;
using Microsoft.EntityFrameworkCore;

namespace SharpAudit.SampleApi.Data;

/// <summary>
/// Entity Framework Core <see cref="DbContext"/> for the sample product catalog.
/// </summary>
public sealed class SampleDbContext : DbContext
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SampleDbContext"/> class.
    /// </summary>
    /// <param name="options">The <see cref="DbContextOptions{TContext}"/> for this context.</param>
    public SampleDbContext(DbContextOptions<SampleDbContext> options)
        : base(options)
    {
    }

    /// <summary>
    /// Gets the <see cref="DbSet{TEntity}"/> of products.
    /// </summary>
    public DbSet<Product> Products => Set<Product>();
}
