using System.Reflection;
using SharpAudit.Abstractions.Attributes;
using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Options;
using Microsoft.Extensions.Options;

namespace SharpAudit.Core;

/// <summary>
/// Default <see cref="IAuditingPolicy"/> implementation evaluating <see cref="AuditingOptions"/> and auditing attributes.
/// </summary>
public sealed class AuditingPolicy : IAuditingPolicy
{
    private readonly AuditingOptions _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="AuditingPolicy"/> class.
    /// </summary>
    /// <param name="options">The audit logging options.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is <see langword="null"/>.</exception>
    public AuditingPolicy(IOptions<AuditingOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="methodInfo"/> is <see langword="null"/>.</exception>
    public bool ShouldAuditMethod(MethodInfo methodInfo, Type? targetType = null)
    {
        ArgumentNullException.ThrowIfNull(methodInfo);

        if (!_options.IsEnabled)
        {
            return false;
        }

        var effectiveTargetType = targetType ?? methodInfo.DeclaringType;

        MethodInfo? implMethod = null;
        MethodInfo? interfaceMethod = null;

        if (methodInfo.DeclaringType is { IsInterface: true })
        {
            interfaceMethod = methodInfo;
            if (effectiveTargetType is { IsInterface: false })
            {
                implMethod = FindImplementationMethod(effectiveTargetType, interfaceMethod);
            }
        }
        else
        {
            implMethod = methodInfo;
            if (effectiveTargetType is { IsInterface: false })
            {
                interfaceMethod = FindInterfaceMethod(effectiveTargetType, implMethod);
            }
        }

        // 1. Implementation method attribute
        if (implMethod is not null && TryGetAttributeDecision(implMethod, out var decision))
        {
            return decision;
        }

        // 2. Interface method attribute
        if (interfaceMethod is not null && TryGetAttributeDecision(interfaceMethod, out decision))
        {
            return decision;
        }

        // 3. Implementation / target class attribute
        if (effectiveTargetType is not null && TryGetAttributeDecision(effectiveTargetType, out decision))
        {
            return decision;
        }

        // 4. Interface type attribute (when distinct from targetType)
        if (interfaceMethod?.DeclaringType is { } interfaceType &&
            interfaceType != effectiveTargetType &&
            TryGetAttributeDecision(interfaceType, out decision))
        {
            return decision;
        }

        return _options.DefaultAuditServiceMethods;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="entityType"/> is <see langword="null"/>.</exception>
    public bool ShouldAuditEntity(Type entityType)
    {
        ArgumentNullException.ThrowIfNull(entityType);

        if (!_options.IsEnabled)
        {
            return false;
        }

        if (entityType.IsDefined(typeof(DisableAuditingAttribute), inherit: true))
        {
            return false;
        }

        if (entityType.IsDefined(typeof(AuditedAttribute), inherit: true))
        {
            return true;
        }

        if (_options.EntityHistorySelectors.Count == 0)
        {
            return true;
        }

        foreach (var selector in _options.EntityHistorySelectors)
        {
            if (selector(entityType))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="scope"/> is <see langword="null"/>.</exception>
    public bool ShouldSaveSharpAudit(ISharpAuditScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);

        var log = scope.Log;

        // 1. Global kill switch always wins
        if (!_options.IsEnabled)
        {
            return false;
        }

        // 2. Always log on exception
        if (log.Exceptions.Count > 0 && _options.AlwaysLogOnException)
        {
            return true;
        }

        // 3. Explicit opt-out on scope
        if (scope.IsAuditingDisabled)
        {
            return false;
        }

        // 4. GET request filtering (unless enabled, forced, or caused entity changes)
        if (scope.IsHttpRequest &&
            string.Equals(log.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase) &&
            !_options.IsEnabledForGetRequests &&
            !scope.IsAuditingForced &&
            log.EntityChanges.Count == 0)
        {
            return false;
        }

        // 5. Empty non-HTTP logs
        if (!_options.SaveEmptyLogs &&
            !scope.IsHttpRequest &&
            log.Actions.Count == 0 &&
            log.EntityChanges.Count == 0 &&
            log.Exceptions.Count == 0)
        {
            return false;
        }

        // 6. Save
        return true;
    }

    private static bool TryGetAttributeDecision(MemberInfo member, out bool shouldAudit)
    {
        if (member.IsDefined(typeof(DisableAuditingAttribute), inherit: true))
        {
            shouldAudit = false;
            return true;
        }

        if (member.IsDefined(typeof(AuditedAttribute), inherit: true))
        {
            shouldAudit = true;
            return true;
        }

        shouldAudit = false;
        return false;
    }

    private static MethodInfo? FindImplementationMethod(Type targetType, MethodInfo interfaceMethod)
    {
        var interfaceType = interfaceMethod.DeclaringType;
        if (interfaceType is null || !interfaceType.IsAssignableFrom(targetType))
        {
            return null;
        }

        var map = targetType.GetInterfaceMap(interfaceType);
        for (var i = 0; i < map.InterfaceMethods.Length; i++)
        {
            if (map.InterfaceMethods[i] == interfaceMethod)
            {
                return map.TargetMethods[i];
            }
        }

        return null;
    }

    private static MethodInfo? FindInterfaceMethod(Type targetType, MethodInfo implementationMethod)
    {
        foreach (var interfaceType in targetType.GetInterfaces())
        {
            var map = targetType.GetInterfaceMap(interfaceType);
            for (var i = 0; i < map.TargetMethods.Length; i++)
            {
                if (map.TargetMethods[i] == implementationMethod)
                {
                    return map.InterfaceMethods[i];
                }
            }
        }

        return null;
    }
}
