using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Modules;
using Neo;

namespace NasaGateway;

[AppModule("neo.nasa-gateway", "1.1.0")]
[Handles<FetchEarthApproaches, Approach[], Fetch>]
public sealed class GatewayModule(bool demo, HttpMessageHandler? transport = null) : AppModule
{
    public override void Configure(IServiceCollection services)
    {
        services.AddSingleton(new Settings(demo, Environment.GetEnvironmentVariable("NASA_API_KEY") ?? "DEMO_KEY"));
        services.AddSingleton(_ =>
        {
            var client = transport == null ? new HttpClient() : new HttpClient(transport, false);
            client.Timeout = TimeSpan.FromSeconds(18);
            return client;
        });
    }
}
internal sealed record Settings(bool Demo, string Key);
internal sealed class Fetch(Settings settings, HttpClient http) : IHandler<FetchEarthApproaches, Approach[]>
{
    public async Task<Approach[]> HandleAsync(FetchEarthApproaches q, CancellationToken ct)
    {
        Dates.Validate(q.From, q.To);
        if (settings.Demo)
            return Enumerable.Range(0, (q.To.DayNumber - q.From.DayNumber + 1) * 3).Select(i =>
            {
                var day = q.From.AddDays(i / 3);
                var seed = day.DayNumber * 3 + i % 3;
                return new Approach($"sample-{seed}", $"DEMO {seed}", day.ToDateTime(new TimeOnly(2 + 8 * (i % 3), seed % 60), DateTimeKind.Utc),
                    85000m + (seed * 7919L % 2200000), 8 + seed % 25, 12 + seed % 60, 90 + seed % 80);
            }).ToArray();

        var url = $"https://api.nasa.gov/neo/rest/v1/feed?start_date={q.From:yyyy-MM-dd}&end_date={q.To:yyyy-MM-dd}&api_key={Uri.EscapeDataString(settings.Key)}";
        try
        {
            using var response = await http.GetAsync(url, ct);
            if ((int)response.StatusCode == 429) throw new ModuleError("nasa_rate_limit");
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
            return Parse(doc.RootElement, q);
        }
        catch (HttpRequestException) { throw new ModuleError("nasa_unavailable"); }
        catch (Exception ex) when (ex is not (ModuleError or OperationCanceledException))
        { throw new ModuleError("invalid_feed"); }
    }

    internal static Approach[] Parse(JsonElement root, FetchEarthApproaches q)
    {
        var result = new List<Approach>();
        var days = root.GetProperty("near_earth_objects");
        static decimal Number(JsonElement e) => decimal.Parse(e.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture);
        var observed = 0;
        for (var n = q.From.DayNumber; n <= q.To.DayNumber; n++)
        {
            var day = DateOnly.FromDayNumber(n);
            foreach (var obj in days.GetProperty(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).EnumerateArray())
            {
                observed++;
                var size = obj.GetProperty("estimated_diameter").GetProperty("meters");
                foreach (var a in obj.GetProperty("close_approach_data").EnumerateArray())
                {
                    if (a.GetProperty("orbiting_body").GetString() != "Earth") continue;
                    var time = DateTimeOffset.FromUnixTimeMilliseconds(a.GetProperty("epoch_date_close_approach").GetInt64());
                    if (DateOnly.FromDateTime(time.UtcDateTime) != day) continue;
                    result.Add(new(obj.GetProperty("id").GetString()!, obj.GetProperty("name").GetString()!, time,
                        Number(a.GetProperty("miss_distance").GetProperty("kilometers")),
                        Number(a.GetProperty("relative_velocity").GetProperty("kilometers_per_second")),
                        Number(size.GetProperty("estimated_diameter_min")), Number(size.GetProperty("estimated_diameter_max"))));
                }
            }
        }
        if (root.GetProperty("element_count").GetInt32() != observed) throw new ModuleError("invalid_feed");
        return result.ToArray();
    }
}
