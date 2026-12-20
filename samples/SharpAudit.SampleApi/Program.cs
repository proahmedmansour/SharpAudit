using SharpAudit.EntityFrameworkCore.EntityFrameworkCore;
using SharpAudit.SampleApi.Data;
using SharpAudit.SampleApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? "Data Source=sample_audit.db";

builder.Services.AddControllers();

builder.Services.AddAuditLogging(options =>
{
    options.ApplicationName = "SharpAudit.SampleApi";
});
builder.Services.AddAuditLoggingAspNetCore();
builder.Services.AddAuditLoggingEntityFrameworkCore(options =>
    options.UseSqlite(connectionString));

builder.Services.AddDbContext<SampleDbContext>((sp, options) =>
    options.UseSqlite(connectionString).UseAuditLogging(sp));

builder.Services.AddAuditedScoped<IProductService, ProductService>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var sampleDb = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
    sampleDb.Database.EnsureCreated();

    var auditFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<SharpAuditDbContext>>();
    using var auditDb = auditFactory.CreateDbContext();
    EnsureAuditTablesCreated(auditDb);
}

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseAuditLogging();

app.MapControllers();

app.Run();

static void EnsureAuditTablesCreated(SharpAuditDbContext auditDb)
{
    if (auditDb.Database.EnsureCreated())
    {
        return;
    }

    var connection = auditDb.Database.GetDbConnection();
    var shouldClose = connection.State != System.Data.ConnectionState.Open;
    if (shouldClose)
    {
        connection.Open();
    }

    try
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'AuditLogs';";
        var count = Convert.ToInt64(command.ExecuteScalar());
        if (count == 0)
        {
            var creator = auditDb.GetService<IRelationalDatabaseCreator>();
            creator.CreateTables();
        }
    }
    finally
    {
        if (shouldClose)
        {
            connection.Close();
        }
    }
}

public partial class Program
{
}
