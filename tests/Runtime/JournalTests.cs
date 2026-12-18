using Modules;
using Runtime;

internal static class JournalTests
{
    internal static async Task Run()
    {
        var path = Directory.CreateTempSubdirectory("journal-");
        try
        {
            async Task<int> Execute(string key, int amount)
            {
                using var app = new Composition(new Fixture(path.FullName));
                app.Build(new() { ["journal"] = "1" });
                app.Ready = () => true;
                return await app.Extensions<IClient<Debit, int>>().Single().SendAsync(new(key, amount), default);
            }
            if (await Execute("a", 9) != 9 || await Execute("a", 9) != 9 || Handler.Calls != 1)
                throw new Exception("Duplicate command was executed");
            try { await Execute("a", 10); throw new Exception("Changed payload accepted"); }
            catch (ModuleError e) when (e.Message == "idempotency_conflict") { }
            try { await Execute("b", -1); throw new Exception("Expected interrupted operation"); }
            catch (ModuleError e) when (e.Message == "unknown_outcome") { }
            try { await Execute("b", -1); throw new Exception("Unknown outcome retried"); }
            catch (ModuleError e) when (e.Message == "idempotency_pending") { }
            if (Handler.Calls != 2) throw new Exception("Unexpected side effects");
            Console.WriteLine("PASS durable command replay, conflicting payload and ambiguous outcome");
        }
        finally { path.Delete(true); }
    }

    [Operation("fixture.debit", 1, "Journal fixture")]
    private sealed record Debit(string IdempotencyKey, int Amount) : IIdempotentCommand<int>;
    private sealed class Fixture(string path) : IAppModule
    {
        public void Register(IModuleBuilder b)
        {
            b.WithIdentity("journal", "1");
            b.Messages.Require<Debit>().Handle<Debit,int,Handler>();
            b.Services.AddCommandJournal<Debit,int>(path);
        }
    }
    private sealed class Handler : IHandler<Debit,int>
    {
        internal static int Calls;
        public Task<int> HandleAsync(Debit request, CancellationToken ct)
        {
            Calls++;
            if (request.Amount < 0) throw new ModuleError("unknown_outcome");
            return Task.FromResult(request.Amount);
        }
    }
}
