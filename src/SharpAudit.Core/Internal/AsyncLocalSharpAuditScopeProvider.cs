using SharpAudit.Abstractions.Contracts;

namespace SharpAudit.Core.Internal;

internal sealed class ScopeNode
{
    public ScopeNode(ISharpAuditScope scope, ScopeNode? parent)
    {
        Scope = scope;
        Parent = parent;
    }

    public ISharpAuditScope Scope { get; }

    public ScopeNode? Parent { get; }
}

internal sealed class AsyncLocalSharpAuditScopeProvider
{
    private readonly AsyncLocal<ScopeNode?> _current = new();

    public ISharpAuditScope? Current => _current.Value?.Scope;

    public IDisposable Push(ISharpAuditScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);

        var parent = _current.Value;
        var node = new ScopeNode(scope, parent);
        _current.Value = node;

        return new ScopePopper(_current, node);
    }

    private sealed class ScopePopper : IDisposable
    {
        private readonly AsyncLocal<ScopeNode?> _current;
        private readonly ScopeNode _node;
        private int _disposed;

        public ScopePopper(AsyncLocal<ScopeNode?> current, ScopeNode node)
        {
            _current = current;
            _node = node;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _current.Value = _node.Parent;
        }
    }
}
