namespace Flt.UnitTests.Infra;

/// <summary>
/// 018 (PUB-01, PUB-03): revisiones rápidas, sin Docker, de la configuración de producción en <c>infra/prod</c>.
/// Las pruebas con contenedores (túnel, respaldo y aviso) están en <c>infra/prod/tests</c> (ver README de esa carpeta).
/// </summary>
public class ProductionConfigTests
{
    private static readonly string Prod = FindProd();

    private static string FindProd()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "infra", "prod");
            if (File.Exists(Path.Combine(candidate, "docker-compose.yml"))) return candidate;
        }
        throw new DirectoryNotFoundException("No se encontró infra/prod/docker-compose.yml.");
    }

    private static string[] Lines(string file) => File.ReadAllLines(Path.Combine(Prod, file));

    private static IEnumerable<string> Code(string file) => Lines(file).Where(l => !l.TrimStart().StartsWith('#'));

    private static Dictionary<string, string> EnvExample() =>
        Code(".env.prod.example").Where(l => l.Contains('=')).ToDictionary(l => l[..l.IndexOf('=')], l => l[(l.IndexOf('=') + 1)..]);

    [Fact]
    public void No_service_publishes_ports_on_the_server()
    {
        Assert.DoesNotContain(Code("docker-compose.yml"), l => l.TrimStart().StartsWith("ports:", StringComparison.Ordinal));
    }

    [Fact]
    public void Tunnel_routes_only_web_api_and_files()
    {
        var text = string.Join('\n', Code(Path.Combine("cloudflared", "config.yml")));
        Assert.Contains("http://web:3000", text);
        Assert.Contains("http://api:8080", text);
        Assert.Contains("http://garage:3900", text);
        Assert.DoesNotContain("5432", text);
        Assert.DoesNotContain("3903", text);
        Assert.Contains("http_status:404", text);
    }

    [Theory]
    [InlineData("PUBLIC_DOMAIN")]
    [InlineData("TUNNEL_TOKEN")]
    [InlineData("ALERT_WEBHOOK_URL")]
    [InlineData("ALERT_SMTP_URL")]
    [InlineData("ALERT_EMAIL_FROM")]
    [InlineData("ALERT_EMAIL_TO")]
    [InlineData("BACKUP_REMOTE_DEST")]
    [InlineData("API_IMAGE")]
    [InlineData("WEB_IMAGE")]
    public void Values_that_do_not_exist_yet_are_left_empty_in_the_example(string name)
    {
        Assert.Equal(string.Empty, EnvExample()[name]);
    }

    [Fact]
    public void The_example_has_no_real_secrets_and_the_agreed_defaults()
    {
        var env = EnvExample();
        foreach (var name in new[] { "POSTGRES_PASSWORD", "GARAGE_ADMIN_TOKEN", "INITIAL_DEFAULT_PASSWORD", "JWT_SIGNING_KEY" })
            Assert.Equal("cambia-esto", env[name]);
        Assert.Equal("80", env["DISK_ALERT_PERCENT"]);
        Assert.Equal("14", env["BACKUP_KEEP_DAYS"]);
    }

    [Fact]
    public void Secrets_are_required_by_the_compose_file()
    {
        var text = string.Join('\n', Code("docker-compose.yml"));
        foreach (var name in new[] { "POSTGRES_PASSWORD", "GARAGE_RPC_SECRET", "GARAGE_ADMIN_TOKEN", "STORAGE_SECRET_KEY", "JWT_SIGNING_KEY", "TUNNEL_TOKEN", "PUBLIC_DOMAIN" })
            Assert.Contains($"${{{name}:?", text);
    }

    [Theory]
    [InlineData("backup.sh")]
    [InlineData("restore.sh")]
    [InlineData("monitor.sh")]
    public void Scripts_exist_and_fail_loudly(string script)
    {
        var text = string.Join('\n', Lines(script));
        Assert.StartsWith("#!/usr/bin/env bash", text);
        Assert.Contains("set -", text);
    }

    [Fact]
    public void Monitor_fails_loudly_without_an_alert_channel()
    {
        var text = string.Join('\n', Lines("monitor.sh"));
        Assert.Contains("No hay canal de aviso", text);
        Assert.Contains("exit 2", text);
    }
}
