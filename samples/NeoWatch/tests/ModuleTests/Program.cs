using Catalog;
using ModuleTesting;
using Modules;
using Neo;

static void Assert(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine("PASS " + description);
}

RegistrationTests.Run();
HostingTests.Run();
await OutboxTests.Run();

var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
var clock = new Clock();
var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
var fail = false;
try
{
    using var app = new ModuleTest(new CatalogModule(path, "fake"))
        .WithClock(clock)
        .Mock<FetchEarthApproaches, Approach[]>(q => fail ? throw new ModuleError("nasa_unavailable") : [])
        .Observe<ApproachesChanged>();
    await app.StartAsync();
    Task<long> Ensure(DateOnly first, DateOnly last) => app.SendAsync<EnsureCoverage, long>(new(first, last));
    await Ensure(today, today);
    await Ensure(today, today);
    Assert(app.Recorded<FetchEarthApproaches>().Count() == 1, "skip fresh day");
    await Ensure(today.AddDays(-1), today.AddDays(1));
    Assert(app.Recorded<FetchEarthApproaches>().Count() == 3, "split missing ranges");
    await app.Resolve<Outbox>().FlushAsync(CancellationToken.None);
    Assert(app.Recorded<ApproachesChanged>().Count() == 3, "publish after commits");
    clock.Now = clock.Now.AddHours(6);
    Assert(await Ensure(today, today) == 4, "fake time expiry");
    fail = true;
    try { await app.SendAsync<RefreshApproaches, long>(new(today, today)); throw new Exception("expected error"); }
    catch (ModuleError e) when (e.Message == "nasa_unavailable") { }
    var data = await app.SendAsync<GetApproaches, ApproachesResult>(new(today, today));
    Assert(data is { Revision: 4, IsComplete: true } && data.Items.Length == 0, "retain empty complete day on failure");
    await app.Resolve<Outbox>().FlushAsync(CancellationToken.None);
    Assert(app.Recorded<ApproachesChanged>().Count() == 4, "no event on failure");
}
finally { File.Delete(path); }

using var mockHttp = new FakeHttp();
using var gateway = new ModuleTest(new NasaGateway.GatewayModule(false, mockHttp));
await gateway.StartAsync();
async Task<Approach[]> Fetch() => await gateway.SendAsync<FetchEarthApproaches, Approach[]>(new(today, today));
try { await Fetch(); throw new Exception("expected HTTP 429"); }
catch (ModuleError e) when (e.Message == "nasa_rate_limit") { Assert(true, "rate limit"); }
mockHttp.Code = System.Net.HttpStatusCode.OK;
mockHttp.Payload = """{"element_count":1,"near_earth_objects":{"2026-12-17":[]}}""";
try { await Fetch(); throw new Exception("expected incomplete feed"); }
catch (ModuleError e) when (e.Message == "invalid_feed") { Assert(true, "incomplete feed"); }
mockHttp.Payload = """{"element_count":0,"near_earth_objects":{"2026-12-17":[]}}""";
Assert((await Fetch()).Length == 0, "complete empty feed");

sealed class FakeHttp : HttpMessageHandler
{
    internal System.Net.HttpStatusCode Code = System.Net.HttpStatusCode.TooManyRequests;
    internal string Payload = "";
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        => Task.FromResult(new HttpResponseMessage(Code) { Content = new StringContent(Payload) });
}

sealed class Clock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 17, 0, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}
