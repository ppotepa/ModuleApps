using System.Globalization;
using System.Net;
using System.Text.Json;
using Modules;

namespace Modules.Hosting.Ipc;

public sealed class PeerTransport(Func<int, HttpClient> client, int lastNode, long maximumFrameBytes) : IModuleTransport
{
    public string Scheme => "local-ipc";

    public async ValueTask<TransportReply> SendAsync(ModuleAddress destination,
        TransportEnvelope envelope, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(destination.ModuleId, envelope.TargetModule, StringComparison.Ordinal))
            throw new ModuleError("invalid_route");
        if (!int.TryParse(destination.Endpoint, NumberStyles.None, CultureInfo.InvariantCulture, out var node)
            || node < 0 || node > lastNode)
            throw new ModuleError("transport_unavailable");

        var requestBytes = JsonSerializer.SerializeToUtf8Bytes(envelope);
        if (requestBytes.LongLength > maximumFrameBytes) throw new ModuleError("message_too_large");
        try
        {
            using var content = new ByteArrayContent(requestBytes);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            using var response = await client(node).PostAsync("/_modules/send", content, cancellationToken)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge) throw new ModuleError("message_too_large");
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                    throw new ModuleError("busy");
                throw new ModuleError("unavailable");
            }

            var responseBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            if (responseBytes.LongLength > maximumFrameBytes) throw new ModuleError("message_too_large");
            try
            {
                return JsonSerializer.Deserialize<TransportReply>(responseBytes)
                    ?? throw new ModuleError("invalid_payload");
            }
            catch (ModuleError) { throw; }
            catch (JsonException) { throw new ModuleError("invalid_payload"); }
        }
        catch (OperationCanceledException) { throw; }
        catch (ModuleError) { throw; }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException)
        {
            throw new ModuleError("unavailable");
        }
    }
}
