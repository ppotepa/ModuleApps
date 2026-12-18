using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Modules.Hosting.Ipc;
using Runtime;

namespace Modules.Hosting;

internal sealed class RemoteExecution(string token, long limit) : IModuleTransport, IDisposable
{
    internal const string Protocol = "remote-https";
    private const string Path = "/_modules/remote";
    private readonly HashSet<string> exposed = new(StringComparer.Ordinal);
    private readonly HttpClient client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false
    }) { MaxResponseContentBufferSize = limit, Timeout = Timeout.InfiniteTimeSpan };
    private readonly byte[] expected = Digest("Bearer " + token);
    public string Scheme => Protocol;
    public void Dispose() => client.Dispose();
    private static byte[] Digest(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));

    internal static bool IsEndpoint(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.AbsolutePath == "/" &&
        uri.UserInfo == "" && uri.Query == "" && uri.Fragment == "" &&
        (uri.Scheme == "https" || uri.Scheme == "http" && IPAddress.TryParse(uri.Host, out var ip) && IPAddress.IsLoopback(ip));

    internal static void Configure(Composition app, Deployment deployment, IServiceCollection services)
    {
        var routes = (deployment.Features ?? []).Where(p => p.Value == "expose" || IsEndpoint(p.Value)).ToArray();
        if (routes.Length == 0) return;
        var secret = Environment.GetEnvironmentVariable("MODULEAPPS_REMOTE_TOKEN");
        if (secret is not { Length: >= 32 }) throw new InvalidDataException("Set MODULEAPPS_REMOTE_TOKEN (32+ characters)");
        var remote = new RemoteExecution(secret, Math.Min(int.MaxValue, app.Limits.MaximumBytes * 4L / 3 + 65536));
        foreach (var (key, mode) in routes)
        {
            var id = key.Replace('/', '.');
            var target = app.Units.Single(u => u.Info.Id == id);
            if (target.Node != 0 || target.Registers<IHostedService>() || target.Registers<IModuleEndpoints>() ||
                target.Address.Scheme != "inproc")
                throw new InvalidDataException($"Remote target must be an ungrouped handler: {key}");
            if (mode == "expose") remote.exposed.Add(id);
            else app.SetEndpoint(new(id, Protocol, mode));
        }
        app.Transports.Add(remote);
        services.AddSingleton(_ => remote);
    }

    public async ValueTask<TransportReply> SendAsync(ModuleAddress address, TransportEnvelope message, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, address.Endpoint.TrimEnd('/') + Path);
        request.Headers.Authorization = new("Bearer", token);
        request.Content = JsonContent.Create(message);
        try
        {
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return new(ErrorCode: "unavailable");
            return await response.Content.ReadFromJsonAsync<TransportReply>(ct) ?? new(ErrorCode: "invalid_payload");
        }
        catch (HttpRequestException) { return new(ErrorCode: "unavailable"); }
        catch (JsonException) { return new(ErrorCode: "invalid_payload"); }
    }

    internal void Map(WebApplication web, Composition app)
    {
        if (exposed.Count == 0) return;
        web.MapPost(Path, async (HttpContext ctx) =>
        {
            if (!ctx.Request.IsHttps && (ctx.Connection.RemoteIpAddress is not { } ip || !IPAddress.IsLoopback(ip)))
                return Results.NotFound();
            if (!CryptographicOperations.FixedTimeEquals(expected, Digest(ctx.Request.Headers.Authorization.ToString())))
                return Results.Unauthorized();
            if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
                size.MaxRequestBodySize = limit;
            try
            {
                var msg = await ctx.Request.ReadFromJsonAsync<TransportEnvelope>(ctx.RequestAborted);
                if (msg?.Payload == null || !exposed.Contains(msg.TargetModule) || msg.Payload.Length > app.Limits.MaximumBytes ||
                    app.Receiver.Resolve(msg) is not { SourceKind: "requires" } receiver ||
                    !app.Units.Any(u => u.Info.Id == msg.SourceModule && u.Routes.Any(r =>
                        r.Kind == "requires" && Unit.Op(r.Message).Key == msg.Operation)))
                    return Results.BadRequest();
                var route = app.Units.Single(u => u.Info.Id == msg.TargetModule).Routes
                    .Single(r => Unit.Op(r.Message).Key == msg.Operation);
                var maxDeadline = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + Unit.Op(route.Message).TimeoutMs;
                using var scope = new CallScope(msg with { DeadlineUnixMilliseconds = Math.Min(msg.DeadlineUnixMilliseconds, maxDeadline),
                    DispatchId = Guid.NewGuid() }, app.MaxDepth);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
                timeout.CancelAfter(scope.Remaining);
                using var permit = await app.Gate.EnterAsync(timeout.Token);
                return Results.Json(await receiver.Invoke(msg.Payload, timeout.Token));
            }
            catch (ModuleError error) { return Results.Json(new TransportReply(ErrorCode: error.Message)); }
            catch (OperationCanceledException) { return Results.Json(new TransportReply(ErrorCode: "timeout")); }
            catch (JsonException) { return Results.BadRequest(); }
        });
    }
}
