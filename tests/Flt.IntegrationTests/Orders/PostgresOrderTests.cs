using System.Net;
using System.Net.Http.Json;
using Flt.Application.Visits;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace Flt.IntegrationTests.Orders;

/// <summary>El consecutivo de las órdenes contra PostgreSQL real: ocho clientes a la vez, ocho números distintos. Necesita Docker.</summary>
[Trait("Category", "Postgres")]
public class PostgresOrderTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    [Fact]
    public async Task Eight_orders_sent_at_once_get_eight_different_consecutive_numbers()
    {
        using var api = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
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
            b.UseSetting("RateLimits:Orders:PermitLimit", "100000");
            // Sin medición no hace falta apartar hora: así la prueba solo mide el consecutivo (TAR-06).
            b.ConfigureServices(s =>
            {
                s.RemoveAll<ITravelTimeProvider>();
                s.AddSingleton<ITravelTimeProvider>(new FakeTravelTimeProvider { Fails = true });
            });
        });
        var brand = Guid.Empty;
        var seed = api.CreateClient();
        brand = (await seed.GetFromJsonAsync<List<BrandItem>>("/v1/brands"))!.First().Id;

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => api.CreateClient().PostAsJsonAsync("/v1/repairs", new
        {
            brandId = brand, symptoms = new[] { "NoRing" }, propertyType = "House", address = "Calle 1", city = "Santo Domingo Este",
            latitude = 18.4861, longitude = -69.8312, name = "Ana", phone = "8095550100", email = $"cliente{i}@correo.com", paymentMethod = "Cash", acceptedTerms = true,
        })));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        using var scope = api.Services.CreateScope();
        var numbers = await scope.ServiceProvider.GetRequiredService<FltDbContext>().Orders.Select(o => o.Number).OrderBy(n => n).ToListAsync();
        Assert.Equal(Enumerable.Range(1, 8), numbers);
    }

    private sealed record BrandItem(Guid Id, string Name);
}
