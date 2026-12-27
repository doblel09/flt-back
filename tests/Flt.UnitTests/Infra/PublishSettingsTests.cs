namespace Flt.UnitTests.Infra;

/// <summary>
/// 028.9 (END-01, END-03, END-11): el compose de <c>infra</c> (el que se publica con cloudflared en el equipo) y el ejemplo de entorno.
/// Revisiones de texto, sin Docker. No leen ningún <c>.env</c>: solo <c>.env.example</c>.
/// </summary>
public class PublishSettingsTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "infra", "docker-compose.yml"))) return dir.FullName;
        throw new DirectoryNotFoundException("No se encontró infra/docker-compose.yml.");
    }

    private static string Compose() => string.Join('\n', File.ReadAllLines(Path.Combine(Root, "infra", "docker-compose.yml")).Where(l => !l.TrimStart().StartsWith('#')));

    private static string ProdCompose() => string.Join('\n', File.ReadAllLines(Path.Combine(Root, "infra", "prod", "docker-compose.yml")).Where(l => !l.TrimStart().StartsWith('#')));

    private static string EnvExample() => File.ReadAllText(Path.Combine(Root, ".env.example"));

    [Fact]
    public void END_01_the_api_gets_its_trusted_networks_from_the_environment()
    {
        Assert.Contains("RateLimits__TrustedProxies__0: ${RATE_LIMIT_TRUSTED_PROXIES", Compose());
        Assert.Contains("RATE_LIMIT_TRUSTED_PROXIES=", EnvExample());
    }

    [Fact]
    public void END_01_the_compose_network_has_a_fixed_subnet_that_does_not_clash_with_production()
    {
        var text = Compose();
        var match = System.Text.RegularExpressions.Regex.Match(text, @"subnet:\s*(\d+\.\d+\.\d+)\.0/24");
        Assert.True(match.Success, "El compose debe fijar la subred de su red.");
        Assert.NotEqual("172.29.77", match.Groups[1].Value); // la de infra/prod
        // La puerta de enlace de esa subred (la .1) es la dirección desde la que llega cloudflared del equipo.
        Assert.Contains($"RATE_LIMIT_TRUSTED_PROXIES={match.Groups[1].Value}.1", EnvExample());
    }

    [Fact]
    public void END_03_the_api_is_published_only_on_localhost_unless_api_bind_says_otherwise()
    {
        Assert.Contains("\"${API_BIND:-127.0.0.1}:5080:8080\"", Compose());
        Assert.DoesNotContain("\"5080:8080\"", Compose());
        Assert.Contains("API_BIND", EnvExample());
    }

    [Fact]
    public void END_11_allowed_hosts_comes_from_the_environment_in_both_composes()
    {
        Assert.Contains("AllowedHosts: ${ALLOWED_HOSTS:-*}", Compose());
        Assert.Contains("AllowedHosts: ${ALLOWED_HOSTS", ProdCompose());
        Assert.Contains("ALLOWED_HOSTS=", EnvExample());
    }

    [Fact]
    public void END_01_the_production_compose_keeps_trusting_only_its_edge_network()
    {
        Assert.Contains("RateLimits__TrustedProxies__0: ${EDGE_SUBNET", ProdCompose());
        Assert.DoesNotContain(ProdCompose().Split('\n'), l => l.TrimStart().StartsWith("ports:", StringComparison.Ordinal));
    }
}
