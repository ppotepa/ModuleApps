using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;

namespace Modules.Hosting.Ipc;

internal sealed class PeerClientFactory(PeerNetwork network)
{
    internal HttpClient Create(int node)
    {
        var address = network.Address(node);
        var handler = new SocketsHttpHandler
        {
            UseProxy = false, UseCookies = false, AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(2),
            ConnectCallback = async (_, ct) =>
            {
                if (OperatingSystem.IsWindows())
                {
                    var pipe = new NamedPipeClientStream(".", address, PipeDirection.InOut,
                        PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                    try { await pipe.ConnectAsync(ct); return pipe; }
                    catch { pipe.Dispose(); throw; }
                }
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try { await socket.ConnectAsync(new UnixDomainSocketEndPoint(address), ct); return new NetworkStream(socket, true); }
                catch { socket.Dispose(); throw; }
            }
        };
        return new HttpClient(handler)
        {
            BaseAddress = new Uri("http://module.local/"),
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact,
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = network.MaximumFrameBytes,
            DefaultRequestHeaders = { { "X-Module-Release", network.Release }, { "X-Module-Node", network.Node.ToString() } }
        };
    }

}
