using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Models;

namespace SharpAudit.Core.Internal;

internal sealed class SharpAuditScope : ISharpAuditScope
{
    private const string TruncationSuffix = "...[truncated]";

    private readonly object _syncRoot = new();
    private readonly HashSet<Exception> _recordedExceptions = new(ReferenceEqualityComparer.Instance);
    private readonly int _maxExceptionsLength;
    private bool _isFrozen;

    private volatile bool _isHttpRequest;
    private volatile bool _isAuditingDisabled;
    private volatile bool _isAuditingForced;

    public SharpAuditScope(SharpAuditInfo log, int maxExceptionsLength)
    {
        Log = log ?? throw new ArgumentNullException(nameof(log));
        _maxExceptionsLength = maxExceptionsLength;
    }

    public SharpAuditInfo Log { get; }

    public bool IsHttpRequest
    {
        get => _isHttpRequest;
        set => _isHttpRequest = value;
    }

    public bool IsAuditingDisabled
    {
        get => _isAuditingDisabled;
        set => _isAuditingDisabled = value;
    }

    public bool IsAuditingForced
    {
        get => _isAuditingForced;
        set => _isAuditingForced = value;
    }

    public void AddAction(SharpAuditActionInfo action)
    {
        ArgumentNullException.ThrowIfNull(action);

        lock (_syncRoot)
        {
            if (_isFrozen)
            {
                return;
            }

            Log.Actions.Add(action);
        }
    }

    public void AddEntityChange(EntityChangeInfo entityChange)
    {
        ArgumentNullException.ThrowIfNull(entityChange);

        lock (_syncRoot)
        {
            if (_isFrozen)
            {
                return;
            }

            Log.EntityChanges.Add(entityChange);
        }
    }

    public void AddException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        lock (_syncRoot)
        {
            if (_isFrozen)
            {
                return;
            }

            if (!_recordedExceptions.Add(exception))
            {
                return;
            }

            var text = Truncate(exception.ToString(), _maxExceptionsLength);
            Log.Exceptions.Add(text);
        }
    }

    public void SetExtraProperty(string key, object? value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        lock (_syncRoot)
        {
            if (_isFrozen)
            {
                return;
            }

            Log.ExtraProperties[key] = value;
        }
    }

    public SharpAuditInfo FreezeAndSnapshot(long elapsedMilliseconds)
    {
        lock (_syncRoot)
        {
            _isFrozen = true;

            if (Log.ExecutionDuration == 0 && elapsedMilliseconds > 0)
            {
                Log.ExecutionDuration = elapsedMilliseconds;
            }

            return new SharpAuditInfo
            {
                Id = Log.Id,
                ApplicationName = Log.ApplicationName,
                UserId = Log.UserId,
                UserName = Log.UserName,
                TenantId = Log.TenantId,
                ExecutionTime = Log.ExecutionTime,
                ExecutionDuration = Log.ExecutionDuration,
                ClientIpAddress = Log.ClientIpAddress,
                BrowserInfo = Log.BrowserInfo,
                HttpMethod = Log.HttpMethod,
                Url = Log.Url,
                HttpStatusCode = Log.HttpStatusCode,
                CorrelationId = Log.CorrelationId,
                Comments = new List<string>(Log.Comments),
                Exceptions = new List<string>(Log.Exceptions),
                Actions = new List<SharpAuditActionInfo>(Log.Actions),
                EntityChanges = new List<EntityChangeInfo>(Log.EntityChanges),
                ExtraProperties = new Dictionary<string, object?>(Log.ExtraProperties)
            };
        }
    }

    private static string Truncate(string value, int maxLength)
    {
        if (maxLength <= 0)
        {
            return string.Empty;
        }

        if (value.Length <= maxLength)
        {
            return value;
        }

        if (maxLength <= TruncationSuffix.Length)
        {
            return value[..maxLength];
        }

        return string.Concat(value.AsSpan(0, maxLength - TruncationSuffix.Length), TruncationSuffix);
    }
}
