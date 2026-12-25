using Flt.Application.Chatbot;
using Flt.Application.Common;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Flt.IntegrationTests.Chatbot;

/// <summary>BOT-10: varias creaciones a la vez no pasan de 2 claves activas. Contra PostgreSQL real; necesita Docker.</summary>
[Trait("Category", "Postgres")]
public class PostgresApiKeyTests : IAsyncLifetime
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
        b.UseSetting("Emails:Dispatch:Enabled", "false");
        b.UseSetting("Web:BaseUrl", "https://www.flt.example");
    });

    [Fact]
    public async Task BOT_10_six_creations_at_the_same_time_leave_at_most_two_active_keys()
    {
        using var api = NewApi();
        _ = api.Server; // arranca y migra

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(async i =>
        {
            using var scope = api.Services.CreateScope();
            try
            {
                await scope.ServiceProvider.GetRequiredService<IApiKeyService>().CreateAsync(new CreateApiKeyRequest($"clave {i}"), Guid.NewGuid(), CancellationToken.None);
                return true;
            }
            catch (ApiException)
            {
                return false;
            }
        }));

        using var check = api.Services.CreateScope();
        var active = await check.ServiceProvider.GetRequiredService<FltDbContext>().ApiKeys.CountAsync(k => k.IsActive);
        Assert.Equal(2, active);
        Assert.Equal(2, results.Count(r => r));
    }
}
