using System.Collections.Concurrent;
using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Models;

namespace SharpAudit.Tests.Fakes;

public sealed class InMemorySharpAuditStore : ISharpAuditStore
{
    private readonly ConcurrentQueue<SharpAuditInfo> _logs = new();

    public IReadOnlyCollection<SharpAuditInfo> Logs => _logs.ToArray();

    public Task SaveAsync(SharpAuditInfo SharpAudit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(SharpAudit);
        _logs.Enqueue(SharpAudit);
        return Task.CompletedTask;
    }

    public void Clear()
    {
        while (_logs.TryDequeue(out _))
        {
        }
    }
}
