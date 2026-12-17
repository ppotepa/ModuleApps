using System.Buffers.Binary;
using System.Text.Json;

namespace Runtime.Ipc;

internal sealed record Frame(Guid Id, string Operation, JsonElement? Payload = null, string? Error = null);
internal static class Frames
{
    private const int MaxBytes = 8 * 1024 * 1024;
    internal static async Task WriteAsync(this Stream stream, Frame frame, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(frame);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("IPC frame too large");
        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, ct);
        await stream.WriteAsync(bytes, ct);
        await stream.FlushAsync(ct);
    }
    internal static async Task<Frame> ReceiveAsync(this Stream stream, CancellationToken ct)
    {
        byte[] header = new byte[4];
        await stream.ReadExactlyAsync(header, ct);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxBytes) throw new InvalidDataException("Invalid IPC frame size");
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, ct);
        return JsonSerializer.Deserialize<Frame>(bytes) ?? throw new InvalidDataException("Empty frame");
    }
}
