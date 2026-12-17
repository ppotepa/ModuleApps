namespace Ephemeris;

internal sealed record EphemerisSettings(bool Demo);
internal sealed class JplSession
{
    internal readonly SemaphoreSlim Gate = new(1);
}
