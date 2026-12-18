using System.Diagnostics;
using Modules;

namespace Runtime;

internal sealed record CallContext(string Source, string TraceId, long Deadline, string[] Path, Guid MessageId, Guid DispatchId);

internal sealed class CallScope : IDisposable
{
    private static readonly AsyncLocal<CallContext?> Context = new();
    private readonly CallContext? prior = Context.Value;
    internal static CallContext? Current => Context.Value;
    internal bool IsRoot { get; }
    internal TimeSpan Remaining
    {
        get
        {
            var milliseconds = Context.Value?.Deadline - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() ?? 0;
            return TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
        }
    }

    internal CallScope(string source, OperationAttribute op, int maxDepth, int? timeoutMs = null)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var deadline = Math.Min(now + (timeoutMs ?? op.TimeoutMs), prior?.Deadline ?? long.MaxValue);
        if (deadline <= now) throw new ModuleError("timeout");
        var path = prior?.Path ?? [];
        if (path.Length >= maxDepth) throw new ModuleError("max_depth");
        if (path.Contains(op.Key)) throw new ModuleError("recursive_call");
        IsRoot = prior == null;
        var trace = prior?.TraceId ?? Activity.Current?.TraceId.ToString() ?? ActivityTraceId.CreateRandom().ToString();
        var messageId = Guid.NewGuid();
        Context.Value = new(source, trace, deadline, [.. path, op.Key], messageId, prior?.DispatchId ?? messageId);
        Activity.Current?.SetTag("module.operation", op.Key);
        Activity.Current?.SetTag("module.correlation_id", trace);
    }

    // Keep the full distributed call path active while the receiver executes the operation.
    internal CallScope(TransportEnvelope received, int maxDepth)
    {
        if (received.CallPath is not { Length: > 0 } || received.CallPath.Length > maxDepth ||
            received.Depth != received.CallPath.Length || received.CallPath[^1] != received.Operation ||
            string.IsNullOrWhiteSpace(received.SourceModule) || string.IsNullOrWhiteSpace(received.CorrelationId))
            throw new ModuleError("invalid_route");
        if (received.DeadlineUnixMilliseconds <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) throw new ModuleError("timeout");
        IsRoot = false;
        Context.Value = new CallContext(received.SourceModule, received.CorrelationId,
            received.DeadlineUnixMilliseconds, received.CallPath, received.MessageId,
            received.DispatchId == Guid.Empty ? received.MessageId : received.DispatchId);
    }

    public void Dispose() => Context.Value = prior;
}
