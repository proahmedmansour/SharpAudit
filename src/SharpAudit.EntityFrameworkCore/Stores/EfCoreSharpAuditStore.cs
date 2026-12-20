using System.Text.Json;
using System.Text.Json.Serialization;
using System.Transactions;
using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Models;
using SharpAudit.EntityFrameworkCore.Entities;
using SharpAudit.EntityFrameworkCore.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace SharpAudit.EntityFrameworkCore.Stores;

/// <summary>
/// Entity Framework Core <see cref="ISharpAuditStore"/> implementation that persists audit logs
/// to <see cref="SharpAuditDbContext"/> in a suppressed ambient transaction.
/// </summary>
public sealed class EfCoreSharpAuditStore : ISharpAuditStore
{
    private const string TruncationSuffix = "...[truncated]";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReferenceHandler = ReferenceHandler.IgnoreCycles
    };

    private readonly IDbContextFactory<SharpAuditDbContext> _dbContextFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="EfCoreSharpAuditStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The factory used to create <see cref="SharpAuditDbContext"/> instances.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContextFactory"/> is <see langword="null"/>.</exception>
    public EfCoreSharpAuditStore(IDbContextFactory<SharpAuditDbContext> dbContextFactory)
    {
        _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="SharpAudit"/> is <see langword="null"/>.</exception>
    public async Task SaveAsync(SharpAuditInfo SharpAudit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(SharpAudit);

        using var transactionScope = new TransactionScope(
            TransactionScopeOption.Suppress,
            TransactionScopeAsyncFlowOption.Enabled);

        await using var dbContext = await _dbContextFactory
            .CreateDbContextAsync(CancellationToken.None)
            .ConfigureAwait(false);

        var record = MapToRecord(SharpAudit);
        dbContext.AuditLogs.Add(record);

        await dbContext.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);

        transactionScope.Complete();
    }

    private static SharpAuditRecord MapToRecord(SharpAuditInfo SharpAudit)
    {
        var AuditLogId = SharpAudit.Id == Guid.Empty ? Guid.NewGuid() : SharpAudit.Id;

        var record = new SharpAuditRecord
        {
            Id = AuditLogId,
            ApplicationName = TruncateNullable(SharpAudit.ApplicationName, 128),
            UserId = TruncateNullable(SharpAudit.UserId, 128),
            UserName = TruncateNullable(SharpAudit.UserName, 256),
            TenantId = TruncateNullable(SharpAudit.TenantId, 128),
            ExecutionTime = SharpAudit.ExecutionTime,
            ExecutionDuration = SharpAudit.ExecutionDuration,
            ClientIpAddress = TruncateNullable(SharpAudit.ClientIpAddress, 64),
            BrowserInfo = TruncateNullable(SharpAudit.BrowserInfo, 512),
            HttpMethod = TruncateNullable(SharpAudit.HttpMethod, 16),
            Url = TruncateNullable(SharpAudit.Url, 2048),
            HttpStatusCode = SharpAudit.HttpStatusCode,
            CorrelationId = TruncateNullable(SharpAudit.CorrelationId, 128),
            Comments = SerializeCollectionOrNull(SharpAudit.Comments, 2048),
            Exceptions = SerializeCollectionOrNull(SharpAudit.Exceptions, 4096),
            ExtraProperties = SerializeDictionaryOrNull(SharpAudit.ExtraProperties, 4096)
        };

        foreach (var action in SharpAudit.Actions)
        {
            record.Actions.Add(new SharpAuditActionRecord
            {
                Id = Guid.NewGuid(),
                AuditLogId = AuditLogId,
                ServiceName = TruncateRequired(action.ServiceName, 256),
                MethodName = TruncateRequired(action.MethodName, 128),
                Parameters = TruncateRequired(action.Parameters, 4096),
                ExecutionTime = action.ExecutionTime,
                ExecutionDuration = action.ExecutionDuration,
                ExtraProperties = SerializeDictionaryOrNull(action.ExtraProperties, 4096)
            });
        }

        foreach (var entityChange in SharpAudit.EntityChanges)
        {
            var entityChangeId = Guid.NewGuid();
            var changeRecord = new EntityChangeRecord
            {
                Id = entityChangeId,
                AuditLogId = AuditLogId,
                ChangeTime = entityChange.ChangeTime,
                ChangeType = (byte)entityChange.ChangeType,
                EntityId = TruncateRequired(entityChange.EntityId, 128),
                EntityTypeFullName = TruncateRequired(entityChange.EntityTypeFullName, 256),
                ExtraProperties = SerializeDictionaryOrNull(entityChange.ExtraProperties, 4096)
            };

            foreach (var propChange in entityChange.PropertyChanges)
            {
                changeRecord.PropertyChanges.Add(new EntityPropertyChangeRecord
                {
                    Id = Guid.NewGuid(),
                    EntityChangeId = entityChangeId,
                    PropertyName = TruncateRequired(propChange.PropertyName, 128),
                    PropertyTypeFullName = TruncateRequired(propChange.PropertyTypeFullName, 256),
                    OriginalValue = TruncateNullable(propChange.OriginalValue, 2048),
                    NewValue = TruncateNullable(propChange.NewValue, 2048)
                });
            }

            record.EntityChanges.Add(changeRecord);
        }

        return record;
    }

    private static string? SerializeCollectionOrNull(List<string> items, int maxLength)
    {
        if (items.Count == 0)
        {
            return null;
        }

        return TruncateNullable(JsonSerializer.Serialize(items, JsonOptions), maxLength);
    }

    private static string? SerializeDictionaryOrNull(Dictionary<string, object?> dictionary, int maxLength)
    {
        if (dictionary.Count == 0)
        {
            return null;
        }

        return TruncateNullable(JsonSerializer.Serialize(dictionary, JsonOptions), maxLength);
    }

    private static string TruncateRequired(string? value, int maxLength)
        => TruncateNullable(value ?? string.Empty, maxLength) ?? string.Empty;

    private static string? TruncateNullable(string? value, int maxLength)
    {
        if (value is null || value.Length <= maxLength)
        {
            return value;
        }

        if (maxLength <= 0)
        {
            return string.Empty;
        }

        if (maxLength <= TruncationSuffix.Length)
        {
            return value[..maxLength];
        }

        return string.Concat(value.AsSpan(0, maxLength - TruncationSuffix.Length), TruncationSuffix);
    }
}
