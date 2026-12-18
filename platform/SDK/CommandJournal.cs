using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Modules;

/// <summary>Local, fail-closed deduplication. Use a private, durable directory shared by all
/// replicas. An interrupted attempt requires reconciliation before the key can be reused.</summary>
public static class CommandJournal
{
    public static void AddCommandJournal<Q, T>(this IServiceCollection services, string directory)
        where Q : IIdempotentCommand<T>
    {
        if (!Path.IsPathFullyQualified(directory)) throw new ArgumentException("Expected an absolute journal directory");
        services.AddSingleton<IPipelineBehavior<Q,T>>(new Behavior<Q,T>(directory));
    }

    private sealed record Receipt<T>(string Fingerprint, T Result);

    private sealed class Behavior<Q,T>(string directory) : IPipelineBehavior<Q,T> where Q : IIdempotentCommand<T>
    {
        public async Task<T> InvokeAsync(Q request, Next<T> next, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(request.IdempotencyKey)) throw new ModuleError("missing_idempotency_key");
            Directory.CreateDirectory(directory);
            var identity = Encoding.UTF8.GetBytes(typeof(Q).FullName + "/" + request.IdempotencyKey);
            var key = Path.Combine(directory, Convert.ToHexString(SHA256.HashData(identity)));
            var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
            var receipt = key + ".json";
            var pending = key + ".pending";
            if (File.Exists(receipt)) return Replay(receipt, fingerprint);
            try
            {
                using var claim = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                claim.Write(Encoding.ASCII.GetBytes(fingerprint));
                claim.Flush(true);
            }
            catch (IOException) when (File.Exists(pending) || File.Exists(receipt))
            {
                if (File.Exists(receipt)) return Replay(receipt, fingerprint);
                throw new ModuleError("idempotency_pending");
            }
            // Keep the claim permanently. A crash between the side effect and result write
            // must not make another attempt appear safe.
            var result = await next(ct);
            using (var file = new FileStream(key + ".tmp", FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, new Receipt<T>(fingerprint, result));
                file.Flush(true);
            }
            File.Move(key + ".tmp", receipt);
            return result;
        }

        private static T Replay(string path, string fingerprint)
        {
            var saved = JsonSerializer.Deserialize<Receipt<T>>(File.ReadAllBytes(path));
            if (saved == null || saved.Fingerprint != fingerprint) throw new ModuleError("idempotency_conflict");
            return saved.Result;
        }
    }
}
