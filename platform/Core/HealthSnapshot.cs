namespace Runtime;

internal sealed class HealthSnapshot(Composition app, Health health, Report[] results)
{
    internal object Render() => new
    {
        ready = health.Ready,
        started = health.Started,
        live = health.Live,
        modules = app.Units.Select(u =>
        {
            var local = u.Node == app.Node;
            var remote = health.RemoteStatus(u);
            return new
            {
                u.Info.Id, u.Info.Version, u.Required,
                processId = local ? Environment.ProcessId : remote?.ProcessId,
                isolated = !local,
                ready = local ? u.Available && health.Live : remote?.Ready == true &&
                    remote.Checks.All(r => r.Module != u.Info.Id || r.Passed),
                checks = (local ? results : remote?.Checks ?? []).Where(r => r.Module == u.Info.Id).ToArray(),
                incoming = local ? new Dictionary<string, long>(u.Traffic) : remote?.Incoming.GetValueOrDefault(u.Info.Id),
                lastTrace = local ? new Dictionary<string, string>(u.LastTrace) : remote?.Traces.GetValueOrDefault(u.Info.Id)
            };
        })
    };

}
