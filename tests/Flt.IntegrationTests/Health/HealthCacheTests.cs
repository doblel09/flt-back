using System.Net;
using Flt.Application.Health;
using Flt.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flt.IntegrationTests.Health;

/// <summary>028.9, END-09: el estado se responde de una caché de 5 segundos y sigue sin contar para los límites.</summary>
public class HealthCacheTests
{
    private sealed class CountingProbe : IDatabaseProbe
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        public volatile bool Available = true;

        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(Available);
        }
    }

    private static ApiFactory Factory(CountingProbe probe, Action<Dictionary<string, string?>>? configure = null)
        => new(configure: configure, configureServices: s =>
        {
            s.RemoveAll<IDatabaseProbe>();
            s.AddSingleton<IDatabaseProbe>(probe);
        });

    [Fact]
    public async Task END_09_a_thousand_calls_in_five_seconds_ask_the_database_once()
    {
        var probe = new CountingProbe();
        using var factory = Factory(probe);
        var client = factory.CreateClient();

        for (var batch = 0; batch < 20; batch++)
        {
            var responses = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => client.GetAsync("/v1/health")));
            Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            factory.Clock.Advance(TimeSpan.FromMilliseconds(100)); // 2 segundos en total
        }

        Assert.Equal(1, probe.Calls);
    }

    [Fact]
    public async Task END_09_after_five_seconds_the_database_is_asked_again()
    {
        var probe = new CountingProbe();
        using var factory = Factory(probe);
        var client = factory.CreateClient();

        (await client.GetAsync("/v1/health")).Dispose();
        factory.Clock.Advance(TimeSpan.FromSeconds(4.9));
        (await client.GetAsync("/v1/health")).Dispose();
        Assert.Equal(1, probe.Calls);

        factory.Clock.Advance(TimeSpan.FromSeconds(0.1));
        (await client.GetAsync("/v1/health")).Dispose();
        Assert.Equal(2, probe.Calls);
    }

    [Fact]
    public async Task END_09_if_the_database_goes_down_the_503_shows_within_five_seconds()
    {
        var probe = new CountingProbe();
        using var factory = Factory(probe);
        var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/health")).StatusCode);

        probe.Available = false;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/health")).StatusCode); // aún dentro de los 5 s: responde lo guardado

        factory.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/v1/health")).StatusCode);
    }

    [Fact]
    public async Task END_09_when_the_database_comes_back_the_200_shows_within_five_seconds()
    {
        var probe = new CountingProbe { Available = false };
        using var factory = Factory(probe);
        var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/v1/health")).StatusCode);

        probe.Available = true;
        factory.Clock.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/health")).StatusCode);
    }

    [Fact]
    public async Task END_09_the_answer_still_does_not_count_for_the_limits()
    {
        var probe = new CountingProbe();
        using var factory = Factory(probe, s => s["RateLimits:Public:PermitLimit"] = "2");
        var client = factory.CreateClient();

        for (var i = 0; i < 30; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/health")).StatusCode);
    }
}
