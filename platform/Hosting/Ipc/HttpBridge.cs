using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Modules.Hosting.Ipc;

// Only the browser-facing request enters via the host. Module calls use PeerTransport.
internal static class HttpBridge
{
    internal static void Map(WebApplication web, PeerNetwork network, Runtime.Unit unit)
    {
        web.MapFallback("{**path}", async ctx =>
        {
            var node = network.DirectoryView.Candidates(unit, null, false)[0];
            var client = network[node];
            var input = ctx.Request;
            var url = new Uri(client.BaseAddress!, input.Path.ToUriComponent() + input.QueryString.ToUriComponent());
            if (url.Authority != client.BaseAddress!.Authority) { ctx.Response.StatusCode = 400; return; }
            using var request = new HttpRequestMessage(new HttpMethod(input.Method), url)
            {
                Version = client.DefaultRequestVersion,
                VersionPolicy = client.DefaultVersionPolicy
            };
            request.Headers.Add("X-Module-Http", "1");
            if (input.ContentLength > 0 || input.Headers.ContainsKey("Transfer-Encoding"))
            {
                request.Content = new StreamContent(input.Body);
                if (input.ContentType != null) request.Content.Headers.TryAddWithoutValidation("Content-Type", input.ContentType);
            }
            try
            {
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted);
                ctx.Response.StatusCode = (int)response.StatusCode;
                ctx.Response.ContentType = response.Content.Headers.ContentType?.ToString();
                if (response.Headers.CacheControl != null) ctx.Response.Headers.CacheControl = response.Headers.CacheControl.ToString();
                await response.Content.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
            }
            catch (HttpRequestException) when (!ctx.Response.HasStarted) { ctx.Response.StatusCode = 503; }
        });
    }
}
