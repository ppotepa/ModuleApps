using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Modules.Automation;

public interface ITrigger<in T>
{
    Guid Enqueue(T request, int priority = 0, DateTimeOffset? due = null);
}

public sealed record JobStatus(Guid Id, string Kind, string State, int Attempts, int Progress,
    string? Detail, string? Result, string? Error);

public sealed class JobContext
{
    private readonly JobStore store;
    internal JobContext(JobStore store, Guid id) => (this.store, Id) = (store, id);
    public Guid Id { get; }
    public void Report(int percent, string detail)
    {
        if (percent is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(percent));
        store.Update(Id, "progress=$a,detail=$b", percent, detail);
    }
    public T? Restore<T>() => store.Checkpoint(Id) is { } data ? JsonSerializer.Deserialize<T>(data) : default;
    public void Save<T>(T checkpoint) => store.Update(Id, "checkpoint=$a", JsonSerializer.Serialize(checkpoint));
}

public sealed record Schedule(string Id, DateTimeOffset First, TimeSpan? Interval = null, bool CatchUp = false);

public sealed class AutomationBuilder
{
    internal sealed record Handler(int Attempts, Func<IServiceProvider,string,JobContext,CancellationToken,Task<string>> Run);
    internal sealed record Timer(Schedule Schedule, string Kind, string Input);
    internal readonly Dictionary<string,Handler> Handlers = [];
    internal readonly Dictionary<Type,string> Names = [];
    internal readonly Dictionary<string,Timer> Timers = [];

    public AutomationBuilder Job<T,R>(string kind,
        Func<IServiceProvider,T,JobContext,CancellationToken,Task<R>> run, int attempts = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        if (attempts is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(attempts));
        Names.Add(typeof(T), kind);
        Handlers.Add(kind,new(attempts, async (services,data,context,ct) =>
            JsonSerializer.Serialize(await run(services,JsonSerializer.Deserialize<T>(data)!,context,ct))));
        return this;
    }

    public AutomationBuilder Operation<T,R>(string kind, int attempts = 1) where T : IRequest<R>
        => Job<T,R>(kind, (s,q,_,ct) => s.GetRequiredService<IClient<T,R>>().SendAsync(q,ct), attempts);

    public AutomationBuilder Schedule<T>(Schedule schedule, T request)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schedule.Id);
        if (schedule.Interval is { TotalMilliseconds: < 1 }) throw new ArgumentOutOfRangeException(nameof(schedule));
        Timers.Add(schedule.Id,new(schedule,Names[typeof(T)],JsonSerializer.Serialize(request)));
        return this;
    }
}

public static class Registration
{
    public static IServiceCollection AddAutomation(this IServiceCollection services, string database,
        Action<AutomationBuilder> configure)
    {
        if (!Path.IsPathFullyQualified(database)) throw new ArgumentException("Expected an absolute queue path");
        if (services.Any(s => s.ServiceType == typeof(JobQueue))) throw new InvalidOperationException("Duplicate queue");
        var plan = new AutomationBuilder();
        configure(plan);
        services.AddSingleton(s => new JobQueue(database, plan, s, s.GetService<TimeProvider>() ?? TimeProvider.System));
        services.AddSingleton<IHostedService>(s => s.GetRequiredService<JobQueue>());
        services.AddSingleton(typeof(ITrigger<>), typeof(Trigger<>));
        return services;
    }

    private sealed class Trigger<T>(JobQueue queue) : ITrigger<T>
    {
        public Guid Enqueue(T request, int priority = 0, DateTimeOffset? due = null) => queue.Enqueue(request, priority, due);
    }
}
