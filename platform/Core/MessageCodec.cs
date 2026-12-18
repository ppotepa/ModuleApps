using System.Text.Json;
using Modules;

namespace Runtime;

/// <summary>Enforces copy and size semantics identically for in-process and IPC calls.</summary>
internal static class MessageCodec
{
    internal static byte[] Encode<T>(T value, MessageLimits limits)
    {
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
            if (bytes.Length > limits.MaximumBytes) throw new ModuleError("message_too_large");
            return bytes;
        }
        catch (ModuleError) { throw; }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new ModuleError("invalid_payload");
        }
    }

    internal static T Decode<T>(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(bytes)
                ?? throw new ModuleError("invalid_payload");
        }
        catch (ModuleError) { throw; }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new ModuleError("invalid_payload");
        }
    }
}
