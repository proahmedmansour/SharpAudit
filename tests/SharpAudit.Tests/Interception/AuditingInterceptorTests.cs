using System.Text.Json;
using SharpAudit.Abstractions.Attributes;
using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Options;
using SharpAudit.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace SharpAudit.Tests.Interception;

public sealed class AuditingInterceptorTests
{
    [Fact]
    public async Task Intercepts_Sync_Task_TaskT_ValueTask_And_ValueTaskT_Standalone_Calls()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store, services =>
        {
            services.AddAuditedScoped<IAllShapesService, AllShapesService>();
        });

        using var diScope = provider.CreateScope();
        var svc = diScope.ServiceProvider.GetRequiredService<IAllShapesService>();

        svc.DoSyncVoid("alpha");
        Assert.Equal(42, svc.DoSyncResult(21));
        await svc.DoTaskAsync("beta");
        Assert.Equal("hello:gamma", await svc.DoTaskResultAsync("gamma"));
        await svc.DoValueTaskAsync("delta");
        Assert.Equal(100, await svc.DoValueTaskResultAsync(50));

        Assert.Equal(6, store.Logs.Count);
        var methods = store.Logs.Select(l => Assert.Single(l.Actions).MethodName).ToList();
        Assert.Equal(
            [
                nameof(IAllShapesService.DoSyncVoid),
                nameof(IAllShapesService.DoSyncResult),
                nameof(IAllShapesService.DoTaskAsync),
                nameof(IAllShapesService.DoTaskResultAsync),
                nameof(IAllShapesService.DoValueTaskAsync),
                nameof(IAllShapesService.DoValueTaskResultAsync)
            ],
            methods);
    }

    [Fact]
    public async Task Multiple_Calls_Inside_Explicit_BeginScope_Aggregate_Into_One_SharpAuditInfo()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store, services =>
        {
            services.AddAuditedScoped<IAllShapesService, AllShapesService>();
        });

        using var diScope = provider.CreateScope();
        var manager = diScope.ServiceProvider.GetRequiredService<IAuditingManager>();
        var svc = diScope.ServiceProvider.GetRequiredService<IAllShapesService>();

        await using (var handle = manager.BeginScope())
        {
            svc.DoSyncVoid("one");
            await svc.DoTaskAsync("two");
            await svc.DoValueTaskResultAsync(7);

            Assert.Empty(store.Logs);
            await handle.SaveAsync();
        }

        var log = Assert.Single(store.Logs);
        Assert.Equal(3, log.Actions.Count);
        Assert.Equal(nameof(IAllShapesService.DoSyncVoid), log.Actions[0].MethodName);
        Assert.Equal(nameof(IAllShapesService.DoTaskAsync), log.Actions[1].MethodName);
        Assert.Equal(nameof(IAllShapesService.DoValueTaskResultAsync), log.Actions[2].MethodName);
    }

    [Fact]
    public async Task Concurrent_TaskWhenAll_Standalone_Async_Calls_Stay_Isolated()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store, services =>
        {
            services.AddAuditedTransient<IAllShapesService, AllShapesService>();
        });

        var svc = provider.GetRequiredService<IAllShapesService>();
        var manager = provider.GetRequiredService<IAuditingManager>();

        const int callCount = 15;
        var tasks = Enumerable.Range(0, callCount)
            .Select(i => svc.DoDelayedTaskResultAsync($"call-{i}"))
            .ToArray();

        // Ambient scope must already be null right after launching all async tasks
        Assert.Null(manager.Current);

        var results = await Task.WhenAll(tasks);

        Assert.Null(manager.Current);
        Assert.Equal(callCount, results.Length);
        Assert.Equal(callCount, store.Logs.Count);

        var capturedParams = new HashSet<string>();
        foreach (var log in store.Logs)
        {
            var action = Assert.Single(log.Actions);
            Assert.Equal(nameof(IAllShapesService.DoDelayedTaskResultAsync), action.MethodName);
            using var doc = JsonDocument.Parse(action.Parameters);
            capturedParams.Add(doc.RootElement.GetProperty("label").GetString()!);
        }

        Assert.Equal(callCount, capturedParams.Count);
    }

    [Fact]
    public async Task Concrete_Class_Virtual_Method_Interception_Resolves_Greedy_DI_Constructor()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store, services =>
        {
            services.AddSingleton(new GreetingPrefix("Hi"));
            services.AddSingleton(new GreetingSuffix("!"));
            services.AddAuditedScoped<ConcreteGreetingService>();
        });

        using var diScope = provider.CreateScope();
        var svc = diScope.ServiceProvider.GetRequiredService<ConcreteGreetingService>();

        var result = await svc.GreetAsync("Ahmed");

        Assert.Equal("Hi Ahmed!", result);
        var log = Assert.Single(store.Logs);
        var action = Assert.Single(log.Actions);
        Assert.Equal(nameof(ConcreteGreetingService.GreetAsync), action.MethodName);
        Assert.Contains("Ahmed", action.Parameters);
    }

    [Fact]
    public async Task DisableAuditing_Works_On_Class_Method_And_Parameter_With_Sensitive_Redaction()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store, services =>
        {
            services.AddAuditedScoped<IPolicyAwareService, PolicyAwareService>();
            services.AddAuditedScoped<IDisabledClassService, DisabledClassService>();
        });

        using var diScope = provider.CreateScope();
        var policySvc = diScope.ServiceProvider.GetRequiredService<IPolicyAwareService>();
        var disabledSvc = diScope.ServiceProvider.GetRequiredService<IDisabledClassService>();

        disabledSvc.SkippedByClass();
        Assert.Empty(store.Logs);

        disabledSvc.ForcedByMethod();
        Assert.Single(store.Logs);
        store.Clear();

        policySvc.SkippedMethod("ignored");
        Assert.Empty(store.Logs);

        await policySvc.AuditedWithHiddenAndSecretAsync("visible", "do-not-log", "my-secret-token");
        var log = Assert.Single(store.Logs);
        var action = Assert.Single(log.Actions);

        using var doc = JsonDocument.Parse(action.Parameters);
        var root = doc.RootElement;
        Assert.Equal("visible", root.GetProperty("visibleName").GetString());
        Assert.False(root.TryGetProperty("hiddenPin", out _));
        Assert.Equal("***", root.GetProperty("apiToken").GetString());
    }

    [Fact]
    public async Task Exceptions_In_Sync_And_Async_Methods_Are_Recorded_And_Rethrown()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store, services =>
        {
            services.AddAuditedScoped<IAllShapesService, AllShapesService>();
        });

        using var diScope = provider.CreateScope();
        var svc = diScope.ServiceProvider.GetRequiredService<IAllShapesService>();

        Assert.Throws<InvalidOperationException>(() => svc.ThrowSync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ThrowTaskAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await svc.ThrowValueTaskResultAsync());

        Assert.Equal(3, store.Logs.Count);
        foreach (var log in store.Logs)
        {
            Assert.Single(log.Actions);
            var exceptionText = Assert.Single(log.Exceptions);
            Assert.Contains("InvalidOperationException", exceptionText);
        }
    }

    [Fact]
    public void AddAuditedSingleton_Resolves_Cleanly_With_ValidateScopes_True()
    {
        var store = new InMemorySharpAuditStore();
        using var provider = BuildServiceProvider(store, services =>
        {
            services.AddSingleton(new GreetingPrefix("Hello"));
            services.AddSingleton(new GreetingSuffix("?"));
            services.AddAuditedSingleton<IAllShapesService, AllShapesService>();
            services.AddAuditedSingleton<ConcreteGreetingService>();
        });

        var ifaceSvc1 = provider.GetRequiredService<IAllShapesService>();
        var ifaceSvc2 = provider.GetRequiredService<IAllShapesService>();
        Assert.Same(ifaceSvc1, ifaceSvc2);

        var concrete1 = provider.GetRequiredService<ConcreteGreetingService>();
        var concrete2 = provider.GetRequiredService<ConcreteGreetingService>();
        Assert.Same(concrete1, concrete2);

        Assert.Equal(10, ifaceSvc1.DoSyncResult(5));
        Assert.Single(store.Logs);
    }

    private static ServiceProvider BuildServiceProvider(
        ISharpAuditStore store,
        Action<IServiceCollection> configureServices,
        Action<AuditingOptions>? configureOptions = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuditLogging(configureOptions);
        services.Replace(ServiceDescriptor.Singleton(store));
        configureServices(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public interface IAllShapesService
    {
        void DoSyncVoid(string input);
        int DoSyncResult(int value);
        Task DoTaskAsync(string input);
        Task<string> DoTaskResultAsync(string input);
        Task<string> DoDelayedTaskResultAsync(string label);
        ValueTask DoValueTaskAsync(string input);
        ValueTask<int> DoValueTaskResultAsync(int value);
        void ThrowSync();
        Task ThrowTaskAsync();
        ValueTask<int> ThrowValueTaskResultAsync();
    }

    [Audited]
    public sealed class AllShapesService : IAllShapesService
    {
        public void DoSyncVoid(string input) { }

        public int DoSyncResult(int value) => value * 2;

        public async Task DoTaskAsync(string input)
        {
            await Task.Yield();
        }

        public async Task<string> DoTaskResultAsync(string input)
        {
            await Task.Yield();
            return $"hello:{input}";
        }

        public async Task<string> DoDelayedTaskResultAsync(string label)
        {
            await Task.Delay(Random.Shared.Next(2, 15));
            return label;
        }

        public async ValueTask DoValueTaskAsync(string input)
        {
            await Task.Yield();
        }

        public async ValueTask<int> DoValueTaskResultAsync(int value)
        {
            await Task.Yield();
            return value * 2;
        }

        public void ThrowSync() => throw new InvalidOperationException("Sync boom");

        public async Task ThrowTaskAsync()
        {
            await Task.Yield();
            throw new InvalidOperationException("Task boom");
        }

        public async ValueTask<int> ThrowValueTaskResultAsync()
        {
            await Task.Yield();
            throw new InvalidOperationException("ValueTask boom");
        }
    }

    public sealed record GreetingPrefix(string Value);

    public sealed record GreetingSuffix(string Value);

    [Audited]
    public class ConcreteGreetingService
    {
        private readonly string _prefix;
        private readonly string _suffix;

        public ConcreteGreetingService(GreetingPrefix prefix)
        {
            _prefix = prefix.Value;
            _suffix = string.Empty;
        }

        public ConcreteGreetingService(GreetingPrefix prefix, GreetingSuffix suffix)
        {
            _prefix = prefix.Value;
            _suffix = suffix.Value;
        }

        public virtual async Task<string> GreetAsync(string name)
        {
            await Task.Yield();
            return $"{_prefix} {name}{_suffix}";
        }
    }

    public interface IPolicyAwareService
    {
        void SkippedMethod(string value);
        Task AuditedWithHiddenAndSecretAsync(string visibleName, [DisableAuditing] string hiddenPin, string apiToken);
    }

    [Audited]
    public sealed class PolicyAwareService : IPolicyAwareService
    {
        [DisableAuditing]
        public void SkippedMethod(string value) { }

        public async Task AuditedWithHiddenAndSecretAsync(string visibleName, [DisableAuditing] string hiddenPin, string apiToken)
        {
            await Task.Yield();
        }
    }

    public interface IDisabledClassService
    {
        void SkippedByClass();
        void ForcedByMethod();
    }

    [DisableAuditing]
    public sealed class DisabledClassService : IDisabledClassService
    {
        public void SkippedByClass() { }

        [Audited]
        public void ForcedByMethod() { }
    }
}
