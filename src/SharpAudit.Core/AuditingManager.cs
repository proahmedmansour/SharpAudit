using System.Diagnostics;
using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Models;
using SharpAudit.Abstractions.Options;
using SharpAudit.Core.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace SharpAudit.Core;

/// <summary>
/// Default <see cref="IAuditingManager"/> implementation that manages ambient scopes via <see cref="AsyncLocal{T}"/>
/// and coordinates contributors, policies, and persistence.
/// </summary>
public sealed class AuditingManager : IAuditingManager
{
    private readonly AsyncLocalSharpAuditScopeProvider _scopeProvider = new();
    private readonly AuditingOptions _options;
    private readonly IAuditingPolicy _policy;
    private readonly ISharpAuditStore _store;
    private readonly IAuditUserProvider _userProvider;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<AuditingManager> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="AuditingManager"/> class.
    /// </summary>
    /// <param name="options">The audit logging options.</param>
    /// <param name="policy">The policy used to evaluate whether scopes should be saved.</param>
    /// <param name="store">The store used to persist completed audit logs.</param>
    /// <param name="userProvider">The provider used to resolve the current user.</param>
    /// <param name="serviceProvider">The root service provider used to create scopes for contributors.</param>
    /// <param name="logger">The logger used to record persistence errors.</param>
    /// <exception cref="ArgumentNullException">Thrown when any required dependency is <see langword="null"/>.</exception>
    public AuditingManager(
        IOptions<AuditingOptions> options,
        IAuditingPolicy policy,
        ISharpAuditStore store,
        IAuditUserProvider userProvider,
        IServiceProvider serviceProvider,
        ILogger<AuditingManager> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _userProvider = userProvider ?? throw new ArgumentNullException(nameof(userProvider));
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public ISharpAuditScope? Current => _scopeProvider.Current;

    /// <inheritdoc />
    public ISharpAuditSaveHandle BeginScope()
    {
        var existingScope = _scopeProvider.Current;
        if (existingScope is not null)
        {
            return new NoOpSharpAuditSaveHandle(existingScope);
        }

        var user = _userProvider.GetCurrentUser();
        var log = new SharpAuditInfo
        {
            ApplicationName = _options.ApplicationName,
            UserId = user.UserId,
            UserName = user.UserName,
            TenantId = user.TenantId,
            ExecutionTime = DateTimeOffset.UtcNow
        };

        var scope = new SharpAuditScope(log, _options.MaxExceptionsLength);
        var scopeDisposer = _scopeProvider.Push(scope);
        var stopwatch = Stopwatch.StartNew();

        return new OutermostSharpAuditSaveHandle(this, scope, scopeDisposer, stopwatch);
    }

    private async Task SaveScopeAsync(SharpAuditScope scope, long elapsedMilliseconds)
    {
        var snapshot = scope.FreezeAndSnapshot(elapsedMilliseconds);
        var frozenScope = new FrozenSharpAuditScope(
            snapshot,
            scope.IsHttpRequest,
            scope.IsAuditingDisabled,
            scope.IsAuditingForced);

        try
        {
            using var serviceScope = _serviceProvider.CreateScope();
            var contributors = serviceScope.ServiceProvider.GetServices<ISharpAuditContributor>();
            var contributionContext = new SharpAuditContributionContext(snapshot, serviceScope.ServiceProvider);

            foreach (var contributor in contributors)
            {
                await contributor.ContributeAsync(contributionContext, CancellationToken.None).ConfigureAwait(false);
            }

            if (!_policy.ShouldSaveSharpAudit(frozenScope))
            {
                return;
            }

            await _store.SaveAsync(snapshot, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save audit log {AuditLogId}.", snapshot.Id);

            if (_options.ThrowOnSaveError)
            {
                throw;
            }
        }
    }

    private sealed class NoOpSharpAuditSaveHandle : ISharpAuditSaveHandle
    {
        public NoOpSharpAuditSaveHandle(ISharpAuditScope scope)
        {
            Scope = scope;
        }

        public ISharpAuditScope Scope { get; }

        public Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class OutermostSharpAuditSaveHandle : ISharpAuditSaveHandle
    {
        private readonly AuditingManager _manager;
        private readonly SharpAuditScope _scope;
        private readonly IDisposable _scopeDisposer;
        private readonly Stopwatch _stopwatch;
        private int _saved;
        private int _disposed;

        public OutermostSharpAuditSaveHandle(
            AuditingManager manager,
            SharpAuditScope scope,
            IDisposable scopeDisposer,
            Stopwatch stopwatch)
        {
            _manager = manager;
            _scope = scope;
            _scopeDisposer = scopeDisposer;
            _stopwatch = stopwatch;
        }

        public ISharpAuditScope Scope => _scope;

        public Task SaveAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _saved, 1) != 0)
            {
                return Task.CompletedTask;
            }

            _stopwatch.Stop();
            return _manager.SaveScopeAsync(_scope, _stopwatch.ElapsedMilliseconds);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _scopeDisposer.Dispose();
            }
        }

        public ValueTask DisposeAsync()
        {
            // Restore the ambient AsyncLocal synchronously on the caller's ExecutionContext
            // (an async method would copy-on-write ExecutionContext and fail to flow the reset back).
            Dispose();

            var saveTask = SaveAsync(CancellationToken.None);
            return saveTask.IsCompletedSuccessfully
                ? ValueTask.CompletedTask
                : new ValueTask(saveTask);
        }
    }

    private sealed class FrozenSharpAuditScope : ISharpAuditScope
    {
        public FrozenSharpAuditScope(
            SharpAuditInfo log,
            bool isHttpRequest,
            bool isAuditingDisabled,
            bool isAuditingForced)
        {
            Log = log;
            IsHttpRequest = isHttpRequest;
            IsAuditingDisabled = isAuditingDisabled;
            IsAuditingForced = isAuditingForced;
        }

        public SharpAuditInfo Log { get; }

        public bool IsHttpRequest { get; set; }

        public bool IsAuditingDisabled { get; set; }

        public bool IsAuditingForced { get; set; }

        public void AddAction(SharpAuditActionInfo action)
        {
        }

        public void AddEntityChange(EntityChangeInfo entityChange)
        {
        }

        public void AddException(Exception exception)
        {
        }

        public void SetExtraProperty(string key, object? value)
        {
        }
    }
}
