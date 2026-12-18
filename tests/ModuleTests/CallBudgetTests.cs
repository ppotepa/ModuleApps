using Modules;
using Runtime;

internal static class CallBudgetTests
{
    internal static async Task Run()
    {
        using var app = new Composition(new Fixture());
        app.Build(new() { ["fixture"] = "1" });
        app.Ready = () => true;
        var outer = app.Extensions<IClient<Outer, int>>().Single();
        try
        {
            await outer.SendAsync(new(), CancellationToken.None);
            throw new Exception("Outer deadline ignored");
        }
        catch (ModuleError e) when (e.Message == "timeout") { }
        await InnerHandler.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Console.WriteLine("PASS child deadline bounded even without forwarding cancellation");

        try
        {
            await app.Extensions<IClient<Loop, int>>().Single().SendAsync(new(), CancellationToken.None);
            throw new Exception("Recursive dispatch accepted");
        }
        catch (ModuleError e) when (e.Message == "recursive_call") { }
        Console.WriteLine("PASS runtime recursive operation rejected");
    }

    private sealed class Fixture : IAppModule
    {
        public void Register(IModuleBuilder b)
        {
            b.WithIdentity("fixture", "1");
            b.Messages.Handle<Outer, int, OuterHandler>().Require<Outer>()
                .Handle<Inner, int, InnerHandler>().Require<Inner>()
                .Handle<Loop, int, LoopHandler>().Require<Loop>();
        }
    }

    [Operation("test.outer", 1, "Short deadline", TimeoutMs = 350)]
    private sealed record Outer : IQuery<int>;
    [Operation("test.inner", 1, "Long deadline", TimeoutMs = 10000)]
    private sealed record Inner : IQuery<int>;
    [Operation("test.loop", 1, "Recursion")]
    private sealed record Loop : IQuery<int>;

    private sealed class OuterHandler(IClient<Inner, int> client) : IHandler<Outer, int>
    {
        public Task<int> HandleAsync(Outer q, CancellationToken ct) => client.SendAsync(new(), CancellationToken.None);
    }

    private sealed class InnerHandler : IHandler<Inner, int>
    {
        internal static readonly TaskCompletionSource Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<int> HandleAsync(Inner q, CancellationToken ct)
        {
            try { await Task.Delay(Timeout.Infinite, ct); }
            finally { if (ct.IsCancellationRequested) Cancelled.TrySetResult(); }
            return 0;
        }
    }

    private sealed class LoopHandler(IClient<Loop, int> client) : IHandler<Loop, int>
    {
        public Task<int> HandleAsync(Loop q, CancellationToken ct) => client.SendAsync(q, ct);
    }
}
