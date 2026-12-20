using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Models;
using SharpAudit.Abstractions.Options;
using SharpAudit.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace SharpAudit.Tests.Core;

public sealed class AuditingManagerTests
{
    [Fact]
    public async Task Nested_BeginScope_Reuses_Outer_Scope_And_Saves_Once()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store);
        var manager = provider.GetRequiredService<IAuditingManager>();

        Assert.Null(manager.Current);

        await using (var outer = manager.BeginScope())
        {
            Assert.Same(outer.Scope, manager.Current);
            outer.Scope.AddAction(new SharpAuditActionInfo { ServiceName = "Outer", MethodName = "Run" });

            await using (var inner = manager.BeginScope())
            {
                Assert.Same(outer.Scope, inner.Scope);
                Assert.Same(outer.Scope, manager.Current);
                inner.Scope.AddAction(new SharpAuditActionInfo { ServiceName = "Inner", MethodName = "Step" });
                await inner.SaveAsync();
            }

            // Inner SaveAsync/DisposeAsync must not have persisted or cleared the outer scope
            Assert.Empty(store.Logs);
            Assert.Same(outer.Scope, manager.Current);

            await outer.SaveAsync();
        }

        Assert.Null(manager.Current);
        var saved = Assert.Single(store.Logs);
        Assert.Equal(2, saved.Actions.Count);
        Assert.Contains(saved.Actions, a => a.ServiceName == "Outer");
        Assert.Contains(saved.Actions, a => a.ServiceName == "Inner");
    }

    [Fact]
    public async Task SaveAsync_Is_Idempotent_And_DisposeAsync_Does_Not_Double_Save()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store);
        var manager = provider.GetRequiredService<IAuditingManager>();

        await using (var handle = manager.BeginScope())
        {
            handle.Scope.AddAction(new SharpAuditActionInfo { ServiceName = "Svc", MethodName = "Op" });

            await handle.SaveAsync();
            await handle.SaveAsync();
        }

        Assert.Single(store.Logs);
        Assert.Null(manager.Current);
    }

    [Fact]
    public async Task Synchronous_Dispose_Restores_Ambient_Scope_Without_Saving_And_Allows_Deferred_SaveAsync()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store);
        var manager = provider.GetRequiredService<IAuditingManager>();

        ISharpAuditSaveHandle handle = manager.BeginScope();
        handle.Scope.AddAction(new SharpAuditActionInfo { ServiceName = "AsyncSvc", MethodName = "RunAsync" });

        handle.Dispose();

        // Ambient scope restored synchronously, nothing persisted yet
        Assert.Null(manager.Current);
        Assert.Empty(store.Logs);

        // Deferred SaveAsync in continuation still persists once
        await handle.SaveAsync();
        Assert.Single(store.Logs);
    }

    [Fact]
    public async Task Concurrent_Scopes_In_TaskWhenAll_Do_Not_Bleed_AsyncLocal_State()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store);
        var manager = provider.GetRequiredService<IAuditingManager>();

        const int taskCount = 20;

        var tasks = Enumerable.Range(0, taskCount).Select(async index =>
        {
            await using var handle = manager.BeginScope();
            var expectedKey = $"task-{index}";
            handle.Scope.SetExtraProperty("owner", expectedKey);
            handle.Scope.AddAction(new SharpAuditActionInfo { ServiceName = "Worker", MethodName = expectedKey });

            await Task.Delay(Random.Shared.Next(1, 15));

            Assert.Same(handle.Scope, manager.Current);
            Assert.Equal(expectedKey, manager.Current!.Log.ExtraProperties["owner"]);
        });

        await Task.WhenAll(tasks);

        Assert.Null(manager.Current);
        Assert.Equal(taskCount, store.Logs.Count);
        foreach (var log in store.Logs)
        {
            var action = Assert.Single(log.Actions);
            Assert.Equal(action.MethodName, log.ExtraProperties["owner"]);
        }
    }

    [Fact]
    public async Task Concurrent_Appends_Within_One_Scope_Do_Not_Corrupt_SharpAuditInfo()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store);
        var manager = provider.GetRequiredService<IAuditingManager>();

        const int workers = 32;

        await using (var handle = manager.BeginScope())
        {
            var tasks = Enumerable.Range(0, workers).Select(i => Task.Run(() =>
            {
                handle.Scope.AddAction(new SharpAuditActionInfo { ServiceName = "S", MethodName = $"M{i}" });
                handle.Scope.AddEntityChange(new EntityChangeInfo { EntityId = i.ToString(), EntityTypeFullName = "Item" });
                handle.Scope.SetExtraProperty($"k{i}", i);
                handle.Scope.AddException(new InvalidOperationException($"err-{i}"));
            }));

            await Task.WhenAll(tasks);
        }

        var log = Assert.Single(store.Logs);
        Assert.Equal(workers, log.Actions.Count);
        Assert.Equal(workers, log.EntityChanges.Count);
        Assert.Equal(workers, log.ExtraProperties.Count);
        Assert.Equal(workers, log.Exceptions.Count);
    }

    [Fact]
    public async Task IsEnabled_False_Overrides_AlwaysLogOnException()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store, opts =>
        {
            opts.IsEnabled = false;
            opts.AlwaysLogOnException = true;
        });
        var manager = provider.GetRequiredService<IAuditingManager>();

        await using (var handle = manager.BeginScope())
        {
            handle.Scope.AddAction(new SharpAuditActionInfo { ServiceName = "Svc", MethodName = "Fail" });
            handle.Scope.AddException(new InvalidOperationException("Boom"));
        }

        Assert.Empty(store.Logs);
    }

    [Fact]
    public async Task ThrowOnSaveError_False_Logs_Error_Without_Throwing()
    {
        var loggerProvider = new CapturingLoggerProvider();
        using var provider = BuildServiceProvider(
            new ThrowingSharpAuditStore(),
            opts => opts.ThrowOnSaveError = false,
            services => services.AddLogging(b => b.AddProvider(loggerProvider)));

        var manager = provider.GetRequiredService<IAuditingManager>();

        await using (var handle = manager.BeginScope())
        {
            handle.Scope.AddAction(new SharpAuditActionInfo { ServiceName = "Svc", MethodName = "Op" });
        }

        Assert.Contains(loggerProvider.Entries, e => e.Level == LogLevel.Error && e.Exception is IOException);
    }

    [Fact]
    public async Task ThrowOnSaveError_True_Rethrows_Store_Exception()
    {
        using var provider = BuildServiceProvider(
            new ThrowingSharpAuditStore(),
            opts => opts.ThrowOnSaveError = true);

        var manager = provider.GetRequiredService<IAuditingManager>();

        await Assert.ThrowsAsync<IOException>(async () =>
        {
            await using var handle = manager.BeginScope();
            handle.Scope.AddAction(new SharpAuditActionInfo { ServiceName = "Svc", MethodName = "Op" });
            await handle.SaveAsync();
        });
    }

    [Fact]
    public async Task Contributor_Enriches_Log_Before_ShouldSaveSharpAudit_Evaluation()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(
            store,
            opts => opts.SaveEmptyLogs = false,
            services => services.AddSingleton<ISharpAuditContributor, ActionAddingContributor>());

        var manager = provider.GetRequiredService<IAuditingManager>();

        // Scope starts empty; contributor adds an action and extra property before ShouldSaveSharpAudit runs.
        await using (manager.BeginScope())
        {
        }

        var saved = Assert.Single(store.Logs);
        Assert.Equal("enriched", saved.ExtraProperties["source"]);
        Assert.Single(saved.Actions);
    }

    [Fact]
    public async Task AddException_Deduplicates_Same_Exception_Instance_By_Reference()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store);
        var manager = provider.GetRequiredService<IAuditingManager>();

        var sharedException = new InvalidOperationException("Duplicate me");
        var secondException = new InvalidOperationException("Duplicate me");

        await using (var handle = manager.BeginScope())
        {
            handle.Scope.AddException(sharedException);
            handle.Scope.AddException(sharedException);
            handle.Scope.AddException(secondException);
        }

        var saved = Assert.Single(store.Logs);
        Assert.Equal(2, saved.Exceptions.Count);
    }

    [Fact]
    public async Task ShouldSaveSharpAudit_Enforces_Precedence_Rules()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store, opts =>
        {
            opts.IsEnabled = true;
            opts.IsEnabledForGetRequests = false;
            opts.AlwaysLogOnException = true;
            opts.SaveEmptyLogs = false;
        });
        var manager = provider.GetRequiredService<IAuditingManager>();

        // Empty non-HTTP scope -> skipped
        await using (manager.BeginScope()) { }
        Assert.Empty(store.Logs);

        // Non-GET HTTP request with no actions/entity changes -> preserved
        await using (var handle = manager.BeginScope())
        {
            handle.Scope.IsHttpRequest = true;
            handle.Scope.Log.HttpMethod = "POST";
        }
        Assert.Single(store.Logs);
        store.Clear();

        // GET HTTP request without entity changes or force -> skipped
        await using (var handle = manager.BeginScope())
        {
            handle.Scope.IsHttpRequest = true;
            handle.Scope.Log.HttpMethod = "GET";
        }
        Assert.Empty(store.Logs);

        // GET HTTP request with IsAuditingForced -> saved
        await using (var handle = manager.BeginScope())
        {
            handle.Scope.IsHttpRequest = true;
            handle.Scope.IsAuditingForced = true;
            handle.Scope.Log.HttpMethod = "GET";
        }
        Assert.Single(store.Logs);
        store.Clear();

        // Disabled scope with exception + AlwaysLogOnException -> saved
        await using (var handle = manager.BeginScope())
        {
            handle.Scope.IsHttpRequest = true;
            handle.Scope.IsAuditingDisabled = true;
            handle.Scope.Log.HttpMethod = "POST";
            handle.Scope.AddException(new Exception("Unhandled"));
        }
        Assert.Single(store.Logs);
    }

    private static ServiceProvider BuildServiceProvider(
        ISharpAuditStore store,
        Action<AuditingOptions>? configure = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuditLogging(configure);
        services.Replace(ServiceDescriptor.Singleton(store));
        configureServices?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private sealed class ThrowingSharpAuditStore : ISharpAuditStore
    {
        public Task SaveAsync(SharpAuditInfo SharpAudit, CancellationToken cancellationToken = default)
            => throw new IOException("Disk full");
    }

    private sealed class ActionAddingContributor : ISharpAuditContributor
    {
        public Task ContributeAsync(SharpAuditContributionContext context, CancellationToken cancellationToken = default)
        {
            context.SharpAudit.ExtraProperties["source"] = "enriched";
            context.SharpAudit.Actions.Add(new SharpAuditActionInfo
            {
                ServiceName = "Contributor",
                MethodName = "Enrich"
            });
            return Task.CompletedTask;
        }
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Entries);

        public void Dispose() { }

        private sealed class CapturingLogger(List<(LogLevel, Exception?, string)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                lock (entries)
                {
                    entries.Add((logLevel, exception, formatter(state, exception)));
                }
            }
        }
    }
}
