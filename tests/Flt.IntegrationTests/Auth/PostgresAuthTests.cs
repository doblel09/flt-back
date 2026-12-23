using System.Net;
using Flt.Domain;
using Microsoft.AspNetCore.Hosting;
using Flt.IntegrationTests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Flt.Infrastructure.Identity;
using Testcontainers.PostgreSql;

namespace Flt.IntegrationTests.Auth;

/// <summary>
/// Casos de dos personas a la vez, contra PostgreSQL real (AGENTS.md): el mismo código del segundo paso,
/// enviado al mismo tiempo, solo puede abrir una sesión. Necesita Docker.
/// </summary>
[Trait("Category", "Postgres")]
public class PostgresAuthTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    private WebApplicationFactory<Program> NewApi() => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseEnvironment("Testing");
        b.UseSetting("ConnectionStrings:Flt", _postgres.GetConnectionString());
        b.UseSetting("Database:MigrateOnStartup", "true");
        b.UseSetting("InitialUsers:Administrator:Email", ApiFactory.AdministratorEmail);
        b.UseSetting("InitialUsers:Technician:Email", ApiFactory.TechnicianEmail);
        b.UseSetting("InitialUsers:Salesperson:Email", ApiFactory.SalespersonEmail);
        b.UseSetting("InitialUsers:DefaultPassword", ApiFactory.DefaultPassword);
        ApiFactory.UseStorage(b);
        b.UseSetting("Auth:SigningKey", ApiFactory.SigningKey);
        b.UseSetting("Auth:SessionCleanup:Enabled", "false");
        b.UseSetting("Web:BaseUrl", "https://www.flt.example");
        b.UseSetting("Auth:LockoutMaxAttempts", "100"); // la prueba de contraseñas a la vez prueba varias claves y no debe bloquear
    });

    private static AuthClient NewClient(WebApplicationFactory<Program> api)
        => new(api.CreateDefaultClient(new Uri("https://localhost")));

    private static Task<HttpResponseMessage> Login(AuthClient client)
        => client.PostAsync("/v1/auth/login", new { email = ApiFactory.TechnicianEmail, password = ApiFactory.DefaultPassword });

    [Fact]
    public async Task The_same_code_sent_at_the_same_time_opens_exactly_one_session()
    {
        using var api = NewApi();

        // Alta del segundo paso (gasta el intervalo actual).
        var enrolling = NewClient(api);
        await Login(enrolling);
        var enrollment = await AuthClient.Json(await enrolling.PostAsync("/v1/auth/second-step/enrollment"));
        var secret = enrollment.GetProperty("secretKey").GetString()!;
        var enrolledStep = Totp.StepFor(DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.OK, (await enrolling.PostAsync("/v1/auth/second-step/enrollment/confirm",
            new { code = Totp.ComputeCode(secret, enrolledStep) })).StatusCode);

        // Seis personas distintas con la contraseña, todas con el mismo código del intervalo siguiente.
        var clients = Enumerable.Range(0, 6).Select(_ => NewClient(api)).ToList();
        foreach (var client in clients) Assert.Equal(HttpStatusCode.OK, (await Login(client)).StatusCode);
        var code = Totp.ComputeCode(secret, enrolledStep + 1);

        var responses = await Task.WhenAll(clients.Select(c => c.PostAsync("/v1/auth/second-step", new { code })));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK),
            r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Unauthorized, (HttpStatusCode)423 }));
        Assert.Equal(1, clients.Count(c => c.Has(AuthClient.AccessCookie)));
    }

    [Fact]
    public async Task Refreshing_with_the_same_token_at_the_same_time_rotates_it_at_most_once()
    {
        using var api = NewApi();
        var client = NewClient(api);
        await Login(client);
        var secret = (await AuthClient.Json(await client.PostAsync("/v1/auth/second-step/enrollment"))).GetProperty("secretKey").GetString()!;
        await client.PostAsync("/v1/auth/second-step/enrollment/confirm", new { code = Totp.ComputeCode(secret, Totp.StepFor(DateTimeOffset.UtcNow)) });
        var refresh = client.Cookies[AuthClient.RefreshCookie];

        var copies = Enumerable.Range(0, 5).Select(_ =>
        {
            var copy = NewClient(api);
            copy.Cookies[AuthClient.RefreshCookie] = refresh;
            return copy;
        }).ToList();
        var responses = await Task.WhenAll(copies.Select(c => c.PostAsync("/v1/auth/refresh")));

        // A lo sumo una gana la rotación; las demás se tratan como token reemplazado o conflicto.
        Assert.True(responses.Count(r => r.StatusCode == HttpStatusCode.OK) <= 1);
    }

    /// <summary>USR-07 con dos personas a la vez: el mismo enlace, enviado al mismo tiempo, solo guarda una contraseña.</summary>
    [Fact]
    public async Task The_same_password_link_used_at_the_same_time_saves_only_one_password()
    {
        using var api = NewApi();
        string token;
        using (var scope = api.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var technician = (await users.FindByEmailAsync(ApiFactory.TechnicianEmail))!;
            token = await users.GeneratePasswordResetTokenAsync(technician);
        }

        var passwords = Enumerable.Range(0, 6).Select(i => $"Clave-Larga-Segura-{i}{i}!").ToList();
        var responses = await Task.WhenAll(passwords.Select(p =>
            NewClient(api).PutAsync("/v1/auth/password", new { token, newPassword = p, confirmPassword = p })));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.NoContent));
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.NoContent), r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
        // Exactamente una de las contraseñas quedó guardada.
        var winners = 0;
        foreach (var p in passwords)
        {
            var login = await NewClient(api).PostAsync("/v1/auth/login", new { email = ApiFactory.TechnicianEmail, password = p });
            if (login.StatusCode == HttpStatusCode.OK) winners++;
        }
        Assert.Equal(1, winners);
    }
}
