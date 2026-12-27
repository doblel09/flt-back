using System.Net;
using System.Net.Http.Json;
using Flt.Application.Common;
using Flt.Application.Visits;
using Flt.Domain;
using Flt.Domain.Availability;
using Flt.Domain.Settings;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace Flt.IntegrationTests.Agenda;

/// <summary>028.95 (APD-01): el candado del conteo por dirección con peticiones simultáneas, contra PostgreSQL real. Necesita Docker.</summary>
[Trait("Category", "Postgres")]
public class PostgresHoldAddressLimitTests : IAsyncLifetime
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
        b.UseSetting("Auth:SecureCookies", "false");
        b.UseSetting("Web:BaseUrl", "https://www.flt.example");
        b.UseSetting("RateLimits:Public:PermitLimit", "100000");
        b.ConfigureServices(s =>
        {
            s.AddSingleton<IStartupFilter, TestRemoteAddressFilter>();
            s.RemoveAll<ITravelTimeProvider>();
            s.AddSingleton<ITravelTimeProvider>(new FakeTravelTimeProvider { Seconds = 35 * 60 });
        });
    });

    /// <summary>Tarifas con punto de partida y 11 días publicados (de mañana en adelante) de 8:00 a 10:00.</summary>
    private static async Task<DateOnly> Seed(WebApplicationFactory<Program> api)
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        var rates = await db.ServiceRates.SingleAsync();
        rates.Update(1000, 50, 15, 15, 18.5, -69.85);
        var tomorrow = DateOnly.FromDateTime(scope.ServiceProvider.GetRequiredService<IClock>().SantoDomingoNow.DateTime).AddDays(1);
        for (var i = 0; i < 11; i++)
            db.AvailabilityBlocks.Add(AvailabilityBlock.Create(Area.Intercom, tomorrow.AddDays(i), new TimeOnly(8, 0), new TimeOnly(10, 0)));
        await db.SaveChangesAsync();
        return tomorrow;
    }

    private static Task<HttpResponseMessage> HoldFrom(HttpClient client, string address, DateOnly day)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/visits/holds")
        {
            Content = JsonContent.Create(new { latitude = 18.4861, longitude = -69.8312, date = day.ToString("yyyy-MM-dd"), start = "08:00" }),
        };
        request.Headers.Add(TestRemoteAddressFilter.Header, address);
        return client.SendAsync(request);
    }

    [Fact]
    public async Task APD_01_eight_simultaneous_holds_from_one_address_leave_exactly_six_and_two_429()
    {
        using var api = NewApi();
        var first = await Seed(api);

        // 8 peticiones a la vez, sin cookie (un cliente nuevo cada una), de la misma dirección y de días distintos del mismo área.
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => HoldFrom(api.CreateClient(), "203.0.113.5", first.AddDays(i))));

        Assert.Equal(6, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        var refused = responses.Where(r => r.StatusCode == HttpStatusCode.TooManyRequests).ToList();
        Assert.Equal(2, refused.Count);
        foreach (var r in refused)
            Assert.Equal("APARTADOS_DIRECCION_MAXIMOS", (await r.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("code").GetString());
        using (var scope = api.Services.CreateScope())
            Assert.Equal(6, await scope.ServiceProvider.GetRequiredService<FltDbContext>().SlotHolds.CountAsync());

        // El tope de 2 por sesión sigue valiendo: un visitante con cookie, desde otra dirección, no pasa del segundo.
        var visitor = api.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await HoldFrom(visitor, "203.0.113.6", first.AddDays(8))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await HoldFrom(visitor, "203.0.113.6", first.AddDays(9))).StatusCode);
        var third = await HoldFrom(visitor, "203.0.113.6", first.AddDays(10));
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Equal("APARTADOS_MAXIMOS", (await third.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("code").GetString());
    }
}
