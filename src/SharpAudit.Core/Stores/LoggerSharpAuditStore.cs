using System.Text.Json;
using System.Text.Json.Serialization;
using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Models;
using Microsoft.Extensions.Logging;

namespace SharpAudit.Core.Stores;

/// <summary>
/// Default <see cref="ISharpAuditStore"/> implementation that writes serialized audit logs to an <see cref="ILogger{TCategoryName}"/>.
/// </summary>
public sealed class LoggerSharpAuditStore : ISharpAuditStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        ReferenceHandler = ReferenceHandler.IgnoreCycles
    };

    private readonly ILogger<LoggerSharpAuditStore> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="LoggerSharpAuditStore"/> class.
    /// </summary>
    /// <param name="logger">The logger used to write audit log entries.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="logger"/> is <see langword="null"/>.</exception>
    public LoggerSharpAuditStore(ILogger<LoggerSharpAuditStore> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="SharpAudit"/> is <see langword="null"/>.</exception>
    public Task SaveAsync(SharpAuditInfo SharpAudit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(SharpAudit);

        if (_logger.IsEnabled(LogLevel.Information))
        {
            var payload = JsonSerializer.Serialize(SharpAudit, SerializerOptions);
            _logger.LogInformation("AuditLog: {AuditLog}", payload);
        }

        return Task.CompletedTask;
    }
}
