// Керований годинник для детермінованих тестів Stale-Cache (REL-001).

namespace Waterfall.Services.Tests;

internal sealed class TestTimeProvider(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan delta) => _now += delta;
}
