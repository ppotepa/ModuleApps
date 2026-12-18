using System.Net;
using System.Text;
using Runtime;

namespace Modules.Hosting;

internal static class FlowView
{
    internal static string Render(Composition app, Health health)
    {
        var rows = new List<(string Source, string Target, string Operation, string Transport, long Count)>();
        foreach (var target in app.Units)
        {
            var counts = target.Node == app.Node ? new Dictionary<string, long>(target.Traffic)
                : health.RemoteStatus(target)?.Incoming.GetValueOrDefault(target.Info.Id);
            if (counts == null) continue;
            foreach (var (key, count) in counts)
            {
                var parts = key.Split('/', 2);
                var source = app.Units.FirstOrDefault(u => u.Info.Id == parts[0]);
                rows.Add((parts[0], target.Info.Id, parts[1], source?.Node == target.Node ? "Local" : "IPC", count));
            }
        }
        var html = new StringBuilder("""
            <!doctype html><html lang="en"><meta charset="utf-8"><meta http-equiv="refresh" content="5">
            <title>ModuleApps | Live flows</title>
            <style>
            body{font:16px system-ui;background:#091520;color:#bdd1e2;max-width:1120px;margin:6vh auto;padding:16px}
            h1,strong{color:#65dfc3}table{width:100%;border-collapse:collapse;text-align:left;background:#112537}
            th,td{padding:14px;border-bottom:1px solid #284557}th{color:#8cc6ff}meter{width:8em;margin-right:12px}
            </style><h1>ModuleApps / Live flows</h1>
            <p>Observed deliveries since each receiver started, including retries. Updates every five seconds.</p>
            <table><thead><tr><th>Sender</th><th>Receiver</th><th>Operation</th><th>Transport</th><th>Deliveries</th></tr></thead><tbody>
            """);
        var max = rows.Select(r => r.Count).DefaultIfEmpty(1).Max();
        if (rows.Count == 0) html.Append("<tr><td colspan=5>Waiting for the first operation</td></tr>");
        foreach (var r in rows.OrderByDescending(r => r.Count).ThenBy(r => r.Source))
        {
            html.Append($"<tr><td>{WebUtility.HtmlEncode(r.Source)}</td><td>{WebUtility.HtmlEncode(r.Target)}</td>");
            html.Append($"<td>{WebUtility.HtmlEncode(r.Operation)}</td><td><strong>{r.Transport}</strong></td>");
            html.Append($"<td><meter value='{r.Count}' max='{max}'></meter>{r.Count}</td></tr>");
        }
        return html.Append("</tbody></table></html>").ToString();
    }
}
