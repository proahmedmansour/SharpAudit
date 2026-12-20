using System.Runtime.CompilerServices;
using SharpAudit.Abstractions.Attributes;
using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Models;
using SharpAudit.Abstractions.Options;
using SharpAudit.EntityFrameworkCore.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Options;

namespace SharpAudit.EntityFrameworkCore.Interceptors;

/// <summary>
/// Entity Framework Core <see cref="SaveChangesInterceptor"/> that captures entity and property changes
/// and records them into the active <see cref="ISharpAuditScope"/> upon successful save.
/// </summary>
public sealed class AuditingSaveChangesInterceptor : SaveChangesInterceptor
{
    private readonly ConditionalWeakTable<DbContext, List<PendingEntityChange>> _pendingChanges = new();
    private readonly IAuditingManager _auditingManager;
    private readonly IAuditingPolicy _policy;
    private readonly IAuditSerializer _serializer;
    private readonly AuditingOptions _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="AuditingSaveChangesInterceptor"/> class.
    /// </summary>
    /// <param name="auditingManager">The auditing manager providing the current scope.</param>
    /// <param name="policy">The policy used to determine which entity types are audited.</param>
    /// <param name="serializer">The serializer used to format and redact property values.</param>
    /// <param name="options">The audit logging options.</param>
    /// <exception cref="ArgumentNullException">Thrown when any required dependency is <see langword="null"/>.</exception>
    public AuditingSaveChangesInterceptor(
        IAuditingManager auditingManager,
        IAuditingPolicy policy,
        IAuditSerializer serializer,
        IOptions<AuditingOptions> options)
    {
        _auditingManager = auditingManager ?? throw new ArgumentNullException(nameof(auditingManager));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
    }

    /// <inheritdoc />
    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        CaptureChanges(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        CaptureChanges(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    /// <inheritdoc />
    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        PublishCapturedChanges(eventData.Context);
        return base.SavedChanges(eventData, result);
    }

    /// <inheritdoc />
    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        PublishCapturedChanges(eventData.Context);
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    /// <inheritdoc />
    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        ClearCapturedChanges(eventData.Context);
        base.SaveChangesFailed(eventData);
    }

    /// <inheritdoc />
    public override Task SaveChangesFailedAsync(
        DbContextErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        ClearCapturedChanges(eventData.Context);
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    private void CaptureChanges(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        _pendingChanges.Remove(context);

        if (!_options.IsEnabled || _auditingManager.Current is null)
        {
            return;
        }

        var pending = new List<PendingEntityChange>();
        var changeTime = DateTimeOffset.UtcNow;

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            var entityType = entry.Metadata.ClrType;
            if (IsAuditRecordEntity(entityType) || !_policy.ShouldAuditEntity(entityType))
            {
                continue;
            }

            var changeType = entry.State switch
            {
                EntityState.Added => EntityChangeType.Created,
                EntityState.Modified => EntityChangeType.Updated,
                EntityState.Deleted => EntityChangeType.Deleted,
                _ => throw new InvalidOperationException($"Unsupported entity state: {entry.State}")
            };

            var changeInfo = new EntityChangeInfo
            {
                ChangeTime = changeTime,
                ChangeType = changeType,
                EntityId = FormatEntityId(entry),
                EntityTypeFullName = entityType.FullName ?? entityType.Name
            };

            var temporaryProperties = new List<(PropertyEntry Property, EntityPropertyChangeInfo PropertyChange)>();

            foreach (var property in entry.Properties)
            {
                if (IsPropertyExcluded(property.Metadata))
                {
                    continue;
                }

                var propertyName = property.Metadata.Name;
                var propertyTypeFullName = property.Metadata.ClrType.FullName ?? property.Metadata.ClrType.Name;

                switch (entry.State)
                {
                    case EntityState.Added:
                    {
                        var propertyChange = new EntityPropertyChangeInfo
                        {
                            PropertyName = propertyName,
                            PropertyTypeFullName = propertyTypeFullName,
                            OriginalValue = null,
                            NewValue = _serializer.SerializeValue(property.CurrentValue, propertyName)
                        };

                        changeInfo.PropertyChanges.Add(propertyChange);

                        if (property.IsTemporary)
                        {
                            temporaryProperties.Add((property, propertyChange));
                        }

                        break;
                    }

                    case EntityState.Modified:
                    {
                        if (!property.IsModified || Equals(property.OriginalValue, property.CurrentValue))
                        {
                            continue;
                        }

                        changeInfo.PropertyChanges.Add(new EntityPropertyChangeInfo
                        {
                            PropertyName = propertyName,
                            PropertyTypeFullName = propertyTypeFullName,
                            OriginalValue = _serializer.SerializeValue(property.OriginalValue, propertyName),
                            NewValue = _serializer.SerializeValue(property.CurrentValue, propertyName)
                        });

                        break;
                    }

                    case EntityState.Deleted:
                    {
                        changeInfo.PropertyChanges.Add(new EntityPropertyChangeInfo
                        {
                            PropertyName = propertyName,
                            PropertyTypeFullName = propertyTypeFullName,
                            OriginalValue = _serializer.SerializeValue(property.OriginalValue, propertyName),
                            NewValue = null
                        });

                        break;
                    }
                }
            }

            if (changeType == EntityChangeType.Updated && changeInfo.PropertyChanges.Count == 0)
            {
                continue;
            }

            pending.Add(new PendingEntityChange(entry, changeInfo, temporaryProperties));
        }

        if (pending.Count > 0)
        {
            _pendingChanges.AddOrUpdate(context, pending);
        }
    }

    private void PublishCapturedChanges(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        if (!_pendingChanges.TryGetValue(context, out var pending))
        {
            return;
        }

        _pendingChanges.Remove(context);

        var scope = _auditingManager.Current;
        if (scope is null || !_options.IsEnabled)
        {
            return;
        }

        foreach (var item in pending)
        {
            item.ChangeInfo.EntityId = FormatEntityId(item.Entry);

            foreach (var (property, propertyChange) in item.TemporaryProperties)
            {
                propertyChange.NewValue = _serializer.SerializeValue(property.CurrentValue, property.Metadata.Name);
            }

            scope.AddEntityChange(item.ChangeInfo);
        }
    }

    private void ClearCapturedChanges(DbContext? context)
    {
        if (context is not null)
        {
            _pendingChanges.Remove(context);
        }
    }

    private bool IsPropertyExcluded(IProperty propertyMetadata)
    {
        if (propertyMetadata.PropertyInfo is { } propInfo &&
            propInfo.IsDefined(typeof(DisableAuditingAttribute), inherit: true))
        {
            return true;
        }

        var clrType = Nullable.GetUnderlyingType(propertyMetadata.ClrType) ?? propertyMetadata.ClrType;
        foreach (var ignoredType in _options.IgnoredTypes)
        {
            if (ignoredType.IsAssignableFrom(clrType))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAuditRecordEntity(Type entityType)
        => entityType == typeof(SharpAuditRecord) ||
           entityType == typeof(SharpAuditActionRecord) ||
           entityType == typeof(EntityChangeRecord) ||
           entityType == typeof(EntityPropertyChangeRecord);

    private static string FormatEntityId(EntityEntry entry)
    {
        var primaryKey = entry.Metadata.FindPrimaryKey();
        if (primaryKey is null || primaryKey.Properties.Count == 0)
        {
            return string.Empty;
        }

        if (primaryKey.Properties.Count == 1)
        {
            var keyProp = entry.Property(primaryKey.Properties[0].Name);
            var keyValue = keyProp.CurrentValue ?? keyProp.OriginalValue;
            return keyValue?.ToString() ?? string.Empty;
        }

        var parts = new string[primaryKey.Properties.Count];
        for (var i = 0; i < primaryKey.Properties.Count; i++)
        {
            var propMeta = primaryKey.Properties[i];
            var keyProp = entry.Property(propMeta.Name);
            var keyValue = keyProp.CurrentValue ?? keyProp.OriginalValue;
            parts[i] = $"{propMeta.Name}={keyValue}";
        }

        return string.Join(",", parts);
    }

    private sealed record PendingEntityChange(
        EntityEntry Entry,
        EntityChangeInfo ChangeInfo,
        List<(PropertyEntry Property, EntityPropertyChangeInfo PropertyChange)> TemporaryProperties);
}
