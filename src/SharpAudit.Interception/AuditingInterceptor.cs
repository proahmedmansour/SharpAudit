using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Models;
using Castle.DynamicProxy;

namespace SharpAudit.Interception;

/// <summary>
/// Castle DynamicProxy <see cref="IInterceptor"/> that records synchronous and asynchronous
/// method invocations as <see cref="SharpAuditActionInfo"/> entries.
/// </summary>
public sealed class AuditingInterceptor : IInterceptor
{
    private static readonly ConcurrentDictionary<Type, Func<object, ISharpAuditScope, SharpAuditActionInfo, Stopwatch, ISharpAuditSaveHandle?, object>> TaskWrapperCache = new();
    private static readonly ConcurrentDictionary<Type, Func<object, ISharpAuditScope, SharpAuditActionInfo, Stopwatch, ISharpAuditSaveHandle?, object>> ValueTaskWrapperCache = new();

    private readonly IAuditingManager _auditingManager;
    private readonly IAuditingPolicy _policy;
    private readonly IAuditSerializer _serializer;

    /// <summary>
    /// Initializes a new instance of the <see cref="AuditingInterceptor"/> class.
    /// </summary>
    /// <param name="auditingManager">The auditing manager used to access or create audit scopes.</param>
    /// <param name="policy">The policy used to determine whether a method invocation should be audited.</param>
    /// <param name="serializer">The serializer used to capture method arguments.</param>
    /// <exception cref="ArgumentNullException">Thrown when any required dependency is <see langword="null"/>.</exception>
    public AuditingInterceptor(
        IAuditingManager auditingManager,
        IAuditingPolicy policy,
        IAuditSerializer serializer)
    {
        _auditingManager = auditingManager ?? throw new ArgumentNullException(nameof(auditingManager));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
    }

    /// <summary>
    /// Intercepts a method invocation, recording execution duration, parameters, and exceptions when auditing applies.
    /// </summary>
    /// <param name="invocation">The Castle DynamicProxy invocation context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="invocation"/> is <see langword="null"/>.</exception>
    public void Intercept(IInvocation invocation)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        var method = invocation.MethodInvocationTarget ?? invocation.Method;
        if (!_policy.ShouldAuditMethod(method, invocation.TargetType))
        {
            invocation.Proceed();
            return;
        }

        ISharpAuditSaveHandle? localHandle = null;
        var scope = _auditingManager.Current;
        if (scope is null)
        {
            localHandle = _auditingManager.BeginScope();
            scope = localHandle.Scope;
        }

        var action = new SharpAuditActionInfo
        {
            ServiceName = (invocation.TargetType ?? method.DeclaringType)?.FullName
                ?? method.DeclaringType?.Name
                ?? string.Empty,
            MethodName = method.Name,
            Parameters = _serializer.SerializeParameters(method, invocation.Arguments),
            ExecutionTime = DateTimeOffset.UtcNow
        };

        var stopwatch = Stopwatch.StartNew();
        var returnType = method.ReturnType;
        var asyncKind = ClassifyReturnType(returnType);

        if (asyncKind == AsyncReturnKind.None)
        {
            InterceptSync(invocation, scope, action, stopwatch, localHandle);
            return;
        }

        InterceptAsync(invocation, returnType, asyncKind, scope, action, stopwatch, localHandle);
    }

    private static void InterceptSync(
        IInvocation invocation,
        ISharpAuditScope scope,
        SharpAuditActionInfo action,
        Stopwatch stopwatch,
        ISharpAuditSaveHandle? localHandle)
    {
        try
        {
            invocation.Proceed();
        }
        catch (Exception ex)
        {
            scope.AddException(ex);
            throw;
        }
        finally
        {
            stopwatch.Stop();
            action.ExecutionDuration = stopwatch.ElapsedMilliseconds;
            scope.AddAction(action);

            if (localHandle is not null)
            {
                localHandle.Dispose();
                localHandle.SaveAsync(CancellationToken.None).GetAwaiter().GetResult();
            }
        }
    }

    private static void InterceptAsync(
        IInvocation invocation,
        Type returnType,
        AsyncReturnKind asyncKind,
        ISharpAuditScope scope,
        SharpAuditActionInfo action,
        Stopwatch stopwatch,
        ISharpAuditSaveHandle? localHandle)
    {
        try
        {
            invocation.Proceed();
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            action.ExecutionDuration = stopwatch.ElapsedMilliseconds;
            scope.AddAction(action);
            scope.AddException(ex);

            if (localHandle is not null)
            {
                localHandle.Dispose();
                localHandle.SaveAsync(CancellationToken.None).GetAwaiter().GetResult();
            }

            throw;
        }

        // Restore caller's ambient AsyncLocal synchronously right after invocation.Proceed()
        // so concurrent standalone async calls (e.g. Task.WhenAll) remain isolated.
        localHandle?.Dispose();

        switch (asyncKind)
        {
            case AsyncReturnKind.Task:
                if (invocation.ReturnValue is Task task)
                {
                    invocation.ReturnValue = InterceptTaskAsync(task, scope, action, stopwatch, localHandle);
                }
                else
                {
                    CompleteNullAsyncReturn(scope, action, stopwatch, localHandle);
                }

                break;

            case AsyncReturnKind.TaskWithResult:
                if (invocation.ReturnValue is not null)
                {
                    var resultType = returnType.GetGenericArguments()[0];
                    var wrapper = TaskWrapperCache.GetOrAdd(resultType, CreateTaskWithResultWrapper);
                    invocation.ReturnValue = wrapper(invocation.ReturnValue, scope, action, stopwatch, localHandle);
                }
                else
                {
                    CompleteNullAsyncReturn(scope, action, stopwatch, localHandle);
                }

                break;

            case AsyncReturnKind.ValueTask:
                invocation.ReturnValue = InterceptValueTaskAsync(
                    (ValueTask)invocation.ReturnValue!,
                    scope,
                    action,
                    stopwatch,
                    localHandle);
                break;

            case AsyncReturnKind.ValueTaskWithResult:
                var vtResultType = returnType.GetGenericArguments()[0];
                var vtWrapper = ValueTaskWrapperCache.GetOrAdd(vtResultType, CreateValueTaskWithResultWrapper);
                invocation.ReturnValue = vtWrapper(invocation.ReturnValue!, scope, action, stopwatch, localHandle);
                break;
        }
    }

    private static void CompleteNullAsyncReturn(
        ISharpAuditScope scope,
        SharpAuditActionInfo action,
        Stopwatch stopwatch,
        ISharpAuditSaveHandle? localHandle)
    {
        stopwatch.Stop();
        action.ExecutionDuration = stopwatch.ElapsedMilliseconds;
        scope.AddAction(action);

        if (localHandle is not null)
        {
            localHandle.SaveAsync(CancellationToken.None).GetAwaiter().GetResult();
        }
    }

    private static async Task InterceptTaskAsync(
        Task task,
        ISharpAuditScope scope,
        SharpAuditActionInfo action,
        Stopwatch stopwatch,
        ISharpAuditSaveHandle? localHandle)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            scope.AddException(ex);
            throw;
        }
        finally
        {
            stopwatch.Stop();
            action.ExecutionDuration = stopwatch.ElapsedMilliseconds;
            scope.AddAction(action);

            if (localHandle is not null)
            {
                await localHandle.SaveAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static async Task<T> InterceptTaskWithResultAsync<T>(
        Task<T> task,
        ISharpAuditScope scope,
        SharpAuditActionInfo action,
        Stopwatch stopwatch,
        ISharpAuditSaveHandle? localHandle)
    {
        try
        {
            return await task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            scope.AddException(ex);
            throw;
        }
        finally
        {
            stopwatch.Stop();
            action.ExecutionDuration = stopwatch.ElapsedMilliseconds;
            scope.AddAction(action);

            if (localHandle is not null)
            {
                await localHandle.SaveAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static async ValueTask InterceptValueTaskAsync(
        ValueTask valueTask,
        ISharpAuditScope scope,
        SharpAuditActionInfo action,
        Stopwatch stopwatch,
        ISharpAuditSaveHandle? localHandle)
    {
        try
        {
            await valueTask.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            scope.AddException(ex);
            throw;
        }
        finally
        {
            stopwatch.Stop();
            action.ExecutionDuration = stopwatch.ElapsedMilliseconds;
            scope.AddAction(action);

            if (localHandle is not null)
            {
                await localHandle.SaveAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static async ValueTask<T> InterceptValueTaskWithResultAsync<T>(
        ValueTask<T> valueTask,
        ISharpAuditScope scope,
        SharpAuditActionInfo action,
        Stopwatch stopwatch,
        ISharpAuditSaveHandle? localHandle)
    {
        try
        {
            return await valueTask.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            scope.AddException(ex);
            throw;
        }
        finally
        {
            stopwatch.Stop();
            action.ExecutionDuration = stopwatch.ElapsedMilliseconds;
            scope.AddAction(action);

            if (localHandle is not null)
            {
                await localHandle.SaveAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static Func<object, ISharpAuditScope, SharpAuditActionInfo, Stopwatch, ISharpAuditSaveHandle?, object> CreateTaskWithResultWrapper(Type resultType)
    {
        var method = typeof(AuditingInterceptor)
            .GetMethod(nameof(CreateTypedTaskWrapper), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(resultType);

        return (Func<object, ISharpAuditScope, SharpAuditActionInfo, Stopwatch, ISharpAuditSaveHandle?, object>)method.Invoke(null, null)!;
    }

    private static Func<object, ISharpAuditScope, SharpAuditActionInfo, Stopwatch, ISharpAuditSaveHandle?, object> CreateTypedTaskWrapper<T>()
    {
        return static (returnValue, scope, action, stopwatch, localHandle) =>
            InterceptTaskWithResultAsync((Task<T>)returnValue, scope, action, stopwatch, localHandle);
    }

    private static Func<object, ISharpAuditScope, SharpAuditActionInfo, Stopwatch, ISharpAuditSaveHandle?, object> CreateValueTaskWithResultWrapper(Type resultType)
    {
        var method = typeof(AuditingInterceptor)
            .GetMethod(nameof(CreateTypedValueTaskWrapper), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(resultType);

        return (Func<object, ISharpAuditScope, SharpAuditActionInfo, Stopwatch, ISharpAuditSaveHandle?, object>)method.Invoke(null, null)!;
    }

    private static Func<object, ISharpAuditScope, SharpAuditActionInfo, Stopwatch, ISharpAuditSaveHandle?, object> CreateTypedValueTaskWrapper<T>()
    {
        return static (returnValue, scope, action, stopwatch, localHandle) =>
            InterceptValueTaskWithResultAsync((ValueTask<T>)returnValue, scope, action, stopwatch, localHandle);
    }

    private static AsyncReturnKind ClassifyReturnType(Type returnType)
    {
        if (returnType == typeof(Task))
        {
            return AsyncReturnKind.Task;
        }

        if (returnType == typeof(ValueTask))
        {
            return AsyncReturnKind.ValueTask;
        }

        if (returnType.IsGenericType)
        {
            var genericDef = returnType.GetGenericTypeDefinition();
            if (genericDef == typeof(Task<>))
            {
                return AsyncReturnKind.TaskWithResult;
            }

            if (genericDef == typeof(ValueTask<>))
            {
                return AsyncReturnKind.ValueTaskWithResult;
            }
        }

        return AsyncReturnKind.None;
    }

    private enum AsyncReturnKind
    {
        None,
        Task,
        TaskWithResult,
        ValueTask,
        ValueTaskWithResult
    }
}
