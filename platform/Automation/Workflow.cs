namespace Modules.Automation;

public sealed class WorkflowUncertainException(Exception inner) : Exception("Reconcile workflow before replay",inner);

/// <summary>Steps and compensations must deduplicate by job ID and step name.</summary>
public sealed class Workflow<T>
{
    public delegate Task Action(IServiceProvider services, T request, Guid jobId, CancellationToken ct);
    private sealed record StepDefinition(string Name, Action Run, Action Undo);
    private readonly List<StepDefinition> steps = [];
    private sealed record Cursor(string[] Names,int Done,bool Reversing);

    public Workflow<T> Step(string name, Action execute, Action compensate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (steps.Any(s => s.Name == name)) throw new InvalidOperationException("Duplicate step");
        steps.Add(new(name,execute,compensate));
        return this;
    }

    public AutomationBuilder Register(AutomationBuilder builder, string kind)
    {
        if (steps.Count == 0) throw new InvalidOperationException("Empty workflow");
        var sequence = steps.ToArray();
        var names = sequence.Select(s => s.Name).ToArray();
        return builder.Job<T,bool>(kind, async (services,request,context,ct) =>
        {
            var cursor = context.Restore<Cursor>() ?? new(names,0,false);
            if (!cursor.Names.SequenceEqual(names))
                throw new WorkflowUncertainException(new InvalidOperationException("Workflow changed"));
            while (!cursor.Reversing && cursor.Done < sequence.Length)
            {
                var step = sequence[cursor.Done];
                context.Report(100 * cursor.Done / sequence.Length, step.Name);
                try
                {
                    await step.Run(services,request,context.Id,ct);
                    cursor = cursor with { Done = cursor.Done + 1 };
                }
                catch (StepRejectedException)
                {
                    cursor = cursor with { Reversing = true };
                }
                catch (Exception ex) { throw new WorkflowUncertainException(ex); }
                context.Save(cursor);
            }
            if (!cursor.Reversing) return true;
            while (cursor.Done > 0)
            {
                var step = sequence[cursor.Done-1];
                context.Report(100 * cursor.Done / sequence.Length,"Undo " + step.Name);
                try { await step.Undo(services,request,context.Id,ct); }
                catch (Exception ex) { throw new WorkflowUncertainException(ex); }
                cursor = cursor with { Done = cursor.Done - 1 };
                context.Save(cursor);
            }
            throw new ModuleError("workflow_compensated");
        });
    }
}

/// <summary>Signal a confirmed rejection with no partial effects in this step.</summary>
public sealed class StepRejectedException : Exception;
