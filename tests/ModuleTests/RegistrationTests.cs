using Microsoft.Extensions.DependencyInjection;
using Modules;
using Neo;
using Runtime;

internal static class RegistrationTests
{
    internal static void Run()
    {
        Reject("Missing identity", new TestModule(_ => { }));
        Reject("Duplicate message", new TestModule(b =>
        {
            b.WithIdentity("one", "1");
            b.Messages.Require<GetApproaches>().Require<GetApproaches>();
        }));
        Reject("Invalid provider", new TestModule(b =>
        {
            b.WithIdentity("one", "1");
            b.Messages.Require<GetApproaches>();
        }));
        Reject("declare messages", new TestModule(b =>
        {
            b.WithIdentity("one", "1");
            b.Services.AddSingleton<IClient<GetApproaches, ApproachesResult>>(_ => throw new Exception());
        }));

        var owner = new TestModule(b =>
        {
            b.WithIdentity("one", "1");
            b.Services.AddSingleton<PrivateStore>();
        });
        var consumer = new TestModule(b =>
        {
            b.WithIdentity("two", "1");
            b.Services.AddSingleton<Consumer>();
        });
        Reject("Unable to resolve service", owner, consumer);
        using var valid = new Composition(owner);
        valid.Build(new() { ["one"] = "1" });
        Console.WriteLine("PASS isolated module containers");
    }

    private static void Reject(string expected, params IAppModule[] modules)
    {
        try
        {
            using var app = new Composition(modules);
            var versions = new Dictionary<string, string> { ["one"] = "1" };
            if (modules.Length == 2) versions.Add("two", "1");
            app.Build(versions);
        }
        catch (Exception e) when (e.ToString().Contains(expected, StringComparison.Ordinal))
        {
            Console.WriteLine($"PASS registration rejected ({expected})");
            return;
        }
        throw new Exception($"Expected registration failure ({expected})");
    }

    private sealed class TestModule(Action<IModuleBuilder> configure) : IAppModule
    {
        public void Register(IModuleBuilder builder) => configure(builder);
    }

    private sealed class PrivateStore;
    private sealed class Consumer(PrivateStore store)
    {
        public object Store => store;
    }
}
