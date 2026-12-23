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

/// <summary>CIT-05: varios clientes que piden la misma hora a la vez, contra PostgreSQL real (AGENTS.md). Necesita Docker.</summary>
[Trait("Category", "Postgres")]
public class PostgresAgendaTests : IAsyncLifetime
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
        b.UseSetting("RateLimits:Public:PermitLimit", "100000");
        b.ConfigureServices(s =>
        {
            s.RemoveAll<ITravelTimeProvider>();
            s.AddSingleton<ITravelTimeProvider>(new FakeTravelTimeProvider { Seconds = 35 * 60 });
        });
    });

    /// <summary>Tarifas con punto de partida y mañana publicado de 8:00 a 12:00, con el reloj real.</summary>
    private static async Task<DateOnly> Seed(WebApplicationFactory<Program> api)
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        var rates = await db.ServiceRates.SingleAsync();
        rates.Update(1000, 50, 15, 15, 18.5, -69.85);
        var tomorrow = DateOnly.FromDateTime(scope.ServiceProvider.GetRequiredService<IClock>().SantoDomingoNow.DateTime).AddDays(1);
        db.AvailabilityBlocks.Add(AvailabilityBlock.Create(Area.Intercom, tomorrow, new TimeOnly(8, 0), new TimeOnly(12, 0)));
        await db.SaveChangesAsync();
        return tomorrow;
    }

    private static Task<HttpResponseMessage> Hold(HttpClient client, DateOnly day, string start)
        => client.PostAsJsonAsync("/v1/visits/holds", new { latitude = 18.4861, longitude = -69.8312, date = day.ToString("yyyy-MM-dd"), start });

    [Fact]
    public async Task CIT_05_eight_clients_asking_for_the_same_hour_at_once_get_it_once_and_the_rest_get_other_hours()
    {
        using var api = NewApi();
        var day = await Seed(api);
        var clients = Enumerable.Range(0, 8).Select(_ => api.CreateClient()).ToList();

        var responses = await Task.WhenAll(clients.Select(c => Hold(c, day, "08:00")));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        using var scope = api.Services.CreateScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<FltDbContext>().SlotHolds.CountAsync());
    }

    [Fact]
    public async Task CIT_05_two_overlapping_hours_asked_at_once_leave_only_one_hold()
    {
        using var api = NewApi();
        var day = await Seed(api);

        var responses = await Task.WhenAll(Hold(api.CreateClient(), day, "08:00"), Hold(api.CreateClient(), day, "08:30"),
            Hold(api.CreateClient(), day, "09:00"), Hold(api.CreateClient(), day, "09:30"));

        // 8:00–9:00 y 8:30–9:30 se pisan; 9:00 y 9:30 no dejan el viaje de 50 minutos tras 8:00: solo una gana.
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
    }

    [Fact]
    public async Task CIT_05_the_loser_gets_the_remaining_hours_in_the_answer()
    {
        using var api = NewApi();
        var day = await Seed(api);
        Assert.Equal(HttpStatusCode.OK, (await Hold(api.CreateClient(), day, "08:00")).StatusCode);

        var second = await Hold(api.CreateClient(), day, "08:00");

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var days = (await second.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("data").GetProperty("days");
        Assert.NotEmpty(days.EnumerateArray().Single(d => d.GetProperty("date").GetString() == day.ToString("yyyy-MM-dd")).GetProperty("slots").EnumerateArray());
    }
}
