using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Common;
using Flt.Application.Orders;
using Flt.Application.Visits;
using Flt.Domain;
using Flt.Domain.Availability;
using Flt.Domain.Catalog;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace Flt.IntegrationTests.Orders;

/// <summary>EQU-05: dos órdenes que piden la última unidad al mismo tiempo, y dos cancelaciones a la vez, contra PostgreSQL real. Necesita Docker.</summary>
[Trait("Category", "Postgres")]
public class PostgresEquipmentOrderTests : IAsyncLifetime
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
        b.UseSetting("RateLimits:Public:PermitLimit", "100000");
        b.UseSetting("RateLimits:Orders:PermitLimit", "100000");
        b.ConfigureServices(s =>
        {
            s.RemoveAll<ITravelTimeProvider>();
            s.AddSingleton<ITravelTimeProvider>(new FakeTravelTimeProvider { Seconds = 35 * 60 });
        });
    });

    /// <summary>Tarifas con punto de partida, mañana de 8:00 a 17:00 y un videoportero de 60 minutos con la existencia dada.</summary>
    private static async Task<(DateOnly Day, Guid ProductId)> Seed(WebApplicationFactory<Program> api, int stock)
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        (await db.ServiceRates.SingleAsync()).Update(1000, 50, 15, 15, 18.5, -69.85);
        var tomorrow = DateOnly.FromDateTime(scope.ServiceProvider.GetRequiredService<IClock>().SantoDomingoNow.DateTime).AddDays(1);
        db.AvailabilityBlocks.Add(AvailabilityBlock.Create(Area.Intercom, tomorrow, new TimeOnly(8, 0), new TimeOnly(17, 0)));
        var product = Product.Create(new ProductInput(Area.Intercom, "Videoportero de prueba", null, ProductCategory.VideoIntercom, null, 6500m, stock, 60, true, null, null, [], null, null), DateTime.UtcNow);
        db.Products.Add(product);
        await db.SaveChangesAsync();
        return (tomorrow, product.Id);
    }

    private static async Task<Guid> HoldAt(WebApplicationFactory<Program> api, DateOnly day, string start, Guid productId, int quantity)
    {
        var response = await api.CreateClient().PostAsJsonAsync("/v1/visits/holds", new
        {
            latitude = 18.4861, longitude = -69.8312, date = day.ToString("yyyy-MM-dd"), start, items = new[] { new { productId, quantity } },
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> Order(WebApplicationFactory<Program> api, Guid holdId, Guid productId, int quantity, string email)
        => api.CreateClient().PostAsJsonAsync("/v1/orders/equipment", new
        {
            address = "Calle 1", city = "Santo Domingo Este", latitude = 18.4861, longitude = -69.8312, holdId, name = "Ana", phone = "8095550100", email,
            paymentMethod = "Cash", acceptedTerms = true, items = new[] { new { productId, quantity } },
        });

    private static async Task<int> StockOf(WebApplicationFactory<Program> api, Guid productId)
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FltDbContext>().Products.Where(p => p.Id == productId).Select(p => p.Stock).SingleAsync();
    }

    [Fact]
    public async Task EQU_05_two_orders_asking_for_the_last_unit_at_once_one_wins_and_the_other_is_told_the_stock_ran_out()
    {
        using var api = NewApi();
        var (day, productId) = await Seed(api, stock: 1);
        var first = await HoldAt(api, day, "08:00", productId, 1);
        var second = await HoldAt(api, day, "11:00", productId, 1);

        var responses = await Task.WhenAll(Order(api, first, productId, 1, "uno@correo.com"), Order(api, second, productId, 1, "dos@correo.com"));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        var lost = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var body = JsonDocument.Parse(await lost.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("EXISTENCIA_INSUFICIENTE", body.GetProperty("code").GetString());
        Assert.Equal(0, body.GetProperty("data").GetProperty("lines")[0].GetProperty("available").GetInt32());
        Assert.Equal(0, await StockOf(api, productId));
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        Assert.Equal(1, await db.Orders.CountAsync());
        Assert.Equal(1, await db.OrderLines.CountAsync());
        Assert.Equal(1, await db.Appointments.CountAsync());
        Assert.Equal(1, await db.SlotHolds.CountAsync()); // la hora de quien perdió sigue apartada para que elija otra
    }

    [Fact]
    public async Task EQU_05_a_customer_cancelling_while_the_panel_rejects_gives_the_stock_back_only_once()
    {
        using var api = NewApi();
        var (day, productId) = await Seed(api, stock: 3);
        var hold = await HoldAt(api, day, "08:00", productId, 2);
        var created = JsonDocument.Parse(await (await Order(api, hold, productId, 2, "ana@correo.com")).Content.ReadAsStringAsync()).RootElement;
        var orderId = created.GetProperty("id").GetGuid();
        var code = created.GetProperty("trackingCode").GetString()!;
        Assert.Equal(1, await StockOf(api, productId));

        var results = await Task.WhenAll(
            Run(api, s => s.GetRequiredService<ITrackingService>().CancelAppointmentAsync(code, CancellationToken.None)),
            Run(api, s => s.GetRequiredService<IOrderManagementService>().RejectAsync(orderId, new RejectAppointmentRequest("Sin cobertura"), new Flt.Application.Catalog.ProductAccess(true, true), CancellationToken.None)));

        Assert.Contains(true, results);
        Assert.Equal(3, await StockOf(api, productId));
        using var scope = api.Services.CreateScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<FltDbContext>().Orders.Select(o => o.StockRestored).SingleAsync());
    }

    private static async Task<bool> Run(WebApplicationFactory<Program> api, Func<IServiceProvider, Task> action)
    {
        using var scope = api.Services.CreateScope();
        try
        {
            await action(scope.ServiceProvider);
            return true;
        }
        catch (ApiException)
        {
            return false;
        }
    }
}
