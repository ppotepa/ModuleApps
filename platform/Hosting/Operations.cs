using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Modules.Hosting.Ipc;
using Runtime;

namespace Modules.Hosting;

internal static class Operations
{
    private static double Cpu()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return process.TotalProcessorTime.TotalMilliseconds;
    }

    internal static void Map(WebApplication web, Supervisor? supervisor, Health health)
    {
        static bool Local(HttpContext c) => c.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip);
        web.MapGet("/healthz/instances", (HttpContext c) => Local(c)
            ? Results.Json(new { health.Ready, processId = Environment.ProcessId, memoryBytes = Environment.WorkingSet, cpuMilliseconds = Cpu(), pools = supervisor?.Snapshot() ?? Array.Empty<object>() })
            : Results.NotFound());
        web.MapGet("/healthz/dashboard", (HttpContext c) => Local(c) ? Results.Content(Page, "text/html") : Results.NotFound());
        var token = Environment.GetEnvironmentVariable("MODULEAPPS_ADMIN_TOKEN");
        if (token is not { Length: >= 24 }) return;
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes("Bearer " + token));
        bool Authorized(HttpContext c) => Local(c) && CryptographicOperations.FixedTimeEquals(expected,
            SHA256.HashData(Encoding.UTF8.GetBytes(c.Request.Headers.Authorization.ToString())));
        web.MapPost("/_admin/stop", (HttpContext c) =>
        {
            if (!Authorized(c)) return Results.Unauthorized();
            c.Response.OnCompleted(() => { web.Lifetime.StopApplication(); return Task.CompletedTask; });
            return Results.Accepted();
        });
        if (supervisor == null) return;
        web.MapPost("/_admin/scale/{name}/{count:int}", (HttpContext c, string name, int count) =>
            !Authorized(c) ? Results.Unauthorized() : supervisor.Scale(name, count) ? Results.Accepted() : Results.BadRequest());
        web.MapPost("/_admin/restart/{node:int}", (HttpContext c, int node) =>
            !Authorized(c) ? Results.Unauthorized() : supervisor.Restart(node) ? Results.Accepted() : Results.BadRequest());
    }

    private const string Page = """
    <!doctype html><html lang="en"><meta charset="utf-8"><title>ModuleApps operations</title>
    <style>body{background:#091520;color:#bed3e5;font:16px system-ui;margin:5vw}h1,a,strong{color:#65dfc3}
    table{width:100%;border-collapse:collapse;background:#112537}td,th{padding:14px;text-align:left;border-bottom:1px solid #284557}
    button,input{padding:8px;background:#16314a;color:white;border:1px solid #477390;border-radius:4px}</style>
    <h1>ModuleApps / Operations</h1><a href="/healthz/flows">Live flows</a> · <a href="/healthz/modules">Checks</a>
    <p><input id="token" type="password" placeholder="Admin token" autocomplete="off"> <span id="feedback"></span></p>
    <strong id="status"></strong><main></main>
    <script>
    async function act(path){
      const res=await fetch('/_admin/'+path,{method:'POST',headers:{Authorization:'Bearer '+document.querySelector('#token').value}});
      document.querySelector('#feedback').textContent=res.ok?'Accepted':'Rejected ('+res.status+')';
    }
    function button(label,fn){const b=document.createElement('button');b.textContent=label;b.onclick=fn;return b}
    async function render(){
      const r=await (await fetch('/healthz/instances')).json();
      document.querySelector('#status').textContent=(r.ready?'Ready':'Unavailable')+' · Host '+r.processId+' · '+Math.round(r.memoryBytes/1048576)+' MiB';
      const root=document.querySelector('main');root.replaceChildren();
      for(const p of r.pools){
        const h=document.createElement('h3');h.textContent=p.name+' / '+p.state+' · '+p.ready+' of '+p.desired+' ';
        h.append(button('Scale',()=>{const n=prompt('Desired replicas '+p.minimumReady+'–'+p.capacity,p.desired);
          if(n)act('scale/'+encodeURIComponent(p.name)+'/'+encodeURIComponent(n))}));root.append(h);
        const t=document.createElement('table');root.append(t);
        const row=values=>{const tr=t.insertRow();for(const v of values)tr.insertCell().textContent=v??'—';return tr};
        row(['Instance','PID','State','Active','Queue','Completed','RAM MiB','CPU ms','Restarts','Action']);
        for(const i of p.instances){
          const tr=row([i.instanceId,i.processId,i.draining?'Draining':i.ready?'Ready':'Offline',i.active,i.waiting,i.completed,
            Math.round(i.memoryBytes/1048576),Math.round(i.cpuMilliseconds),i.restarts]);
          if(i.processId)tr.insertCell().append(button('Restart',()=>act('restart/'+i.node)));
        }
      }
    }
    render();setInterval(render,2000)
    </script></html>
    """;
}
