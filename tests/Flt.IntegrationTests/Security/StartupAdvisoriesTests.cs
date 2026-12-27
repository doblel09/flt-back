using System.Net;
using Flt.IntegrationTests.Passwords;
using Flt.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Flt.IntegrationTests.Security;

/// <summary>028.9, END-02 y END-11: en Production la API arranca igual, pero avisa de lo que falta.</summary>
public class StartupAdvisoriesTests
{
    private static async Task<IReadOnlyList<string>> Start(string environment, Action<Dictionary<string, string?>>? configure = null)
    {
        var logs = new CapturingLoggerProvider();
        using var factory = new ApiFactory(configure: configure, configureServices: s => s.AddLogging(b => b.AddProvider(logs)));
        using var production = factory.WithWebHostBuilder(b => b.UseEnvironment(environment));
        using var client = production.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/health")).StatusCode); // arranca y responde
        return logs.Messages;
    }

    [Fact]
    public async Task END_02_production_without_trusted_proxies_starts_and_warns_that_limits_are_shared()
    {
        var logs = await Start("Production", s => s["AllowedHosts"] = "localhost");

        Assert.Contains(logs, m => m.Contains("RateLimits:TrustedProxies") && m.Contains("los límites por visitante son compartidos"));
    }

    [Fact]
    public async Task END_02_production_with_trusted_proxies_does_not_warn()
    {
        var logs = await Start("Production", s => { s["RateLimits:TrustedProxies:0"] = "172.30.88.1"; s["AllowedHosts"] = "localhost"; });

        Assert.DoesNotContain(logs, m => m.Contains("los límites por visitante son compartidos"));
    }

    [Fact]
    public async Task END_02_outside_production_there_is_no_warning()
    {
        var logs = await Start("Testing");

        Assert.DoesNotContain(logs, m => m.Contains("los límites por visitante son compartidos"));
        Assert.DoesNotContain(logs, m => m.Contains("AllowedHosts"));
    }

    [Fact]
    public async Task END_11_production_with_any_host_allowed_starts_and_warns()
    {
        var logs = await Start("Production", s => { s["RateLimits:TrustedProxies:0"] = "172.30.88.1"; s["AllowedHosts"] = "*"; });

        Assert.Contains(logs, m => m.Contains("AllowedHosts") && m.Contains("ALLOWED_HOSTS"));
    }

    [Fact]
    public async Task END_11_production_with_a_fixed_host_does_not_warn()
    {
        var logs = await Start("Production", s => { s["RateLimits:TrustedProxies:0"] = "172.30.88.1"; s["AllowedHosts"] = "localhost"; });

        Assert.DoesNotContain(logs, m => m.Contains("AllowedHosts"));
    }

    [Fact]
    public async Task END_11_a_request_for_another_host_is_refused_when_the_host_is_fixed()
    {
        using var factory = new ApiFactory(configure: s => s["AllowedHosts"] = "api.flt.example");
        using var client = factory.CreateClient();

        using var other = new HttpRequestMessage(HttpMethod.Get, "/v1/health");
        other.Headers.Host = "otro.example";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(other)).StatusCode);

        using var own = new HttpRequestMessage(HttpMethod.Get, "/v1/health");
        own.Headers.Host = "api.flt.example";
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(own)).StatusCode);
    }
}
