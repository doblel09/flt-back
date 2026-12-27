using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Catalog;
using Flt.Application.Common;
using Flt.Application.Orders;
using Flt.Application.Visits;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Availability;
using Flt.Domain.Catalog;
using Flt.Domain.Orders;
using Flt.Domain.Pickup;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace Flt.IntegrationTests.Orders;

/// <summary>
/// TIE-05 y el cupo de recogida (025) contra PostgreSQL real: varios clientes a la vez por la última unidad o por el último cupo de una hora,
/// el cambio de hora contra una orden nueva, dos cancelaciones y dos pasadas de la liberación al mismo tiempo. Necesita Docker.
/// </summary>
[Trait("Category", "Postgres")]
public class PostgresStoreOrderTests : IAsyncLifetime
{
    private static readonly ProductAccess Everything = new(true, true);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly TestClock _clock = new();

    public Task InitializeAsync()
    {
        _clock.Set(DateTimeOffset.UtcNow);
        return _postgres.StartAsync();
    }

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
            s.RemoveAll<IClock>();
            s.AddSingleton<IClock>(_clock);
        });
    });

    private DateOnly Tomorrow => DateOnly.FromDateTime(_clock.SantoDomingoNow.DateTime).AddDays(1);

    /// <summary>Un punto con las horas de mañana (08:00 a 17:00) y el cupo dado.</summary>
    private async Task<Guid> SeedPoint(WebApplicationFactory<Program> api, int capacity, string name = "Punto de prueba")
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        var point = PickupPoint.Create(name, "Calle Ficticia 123, Santo Domingo Este", capacity, 18.4861, -69.8312);
        db.PickupPoints.Add(point);
        db.AvailabilityBlocks.Add(AvailabilityBlock.Create(Area.Electronics, Tomorrow, new TimeOnly(8, 0), new TimeOnly(17, 0), point.Id));
        await db.SaveChangesAsync();
        return point.Id;
    }

    private static async Task<Guid> SeedProduct(WebApplicationFactory<Program> api, int stock, string name = "Teléfono de prueba")
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        var product = Product.Create(new ProductInput(Area.Electronics, name, null, ProductCategory.Mobile, null, 18500m, stock, 0, true, null, null, [], ProductUsage.New, null), DateTime.UtcNow);
        db.Products.Add(product);
        await db.SaveChangesAsync();
        return product.Id;
    }

    private Task<HttpResponseMessage> Order(WebApplicationFactory<Program> api, Guid point, Guid product, string email, string start = "10:00", int quantity = 1)
        => api.CreateClient().PostAsJsonAsync("/v1/orders/store", new
        {
            pickupPointId = point, date = Tomorrow.ToString("yyyy-MM-dd"), start, name = "Ana", phone = "8095550100", email, paymentMethod = "Cash",
            acceptedTerms = true, items = new[] { new { productId = product, quantity } },
        });

    private static async Task<JsonElement> Body(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static async Task<int> StockOf(WebApplicationFactory<Program> api, Guid productId)
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FltDbContext>().Products.Where(p => p.Id == productId).Select(p => p.Stock).SingleAsync();
    }

    private static async Task<T> Read<T>(WebApplicationFactory<Program> api, Func<FltDbContext, Task<T>> query)
    {
        using var scope = api.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<FltDbContext>());
    }

    [Fact]
    public async Task TIE_05_six_customers_ask_for_the_last_unit_at_once_one_gets_it_and_the_rest_are_told_it_is_sold_out()
    {
        using var api = NewApi();
        var point = await SeedPoint(api, capacity: 10);
        var product = await SeedProduct(api, stock: 1);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Order(api, point, product, $"cliente{i}@correo.com", $"{8 + i}:00".PadLeft(5, '0'))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        foreach (var lost in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal(HttpStatusCode.Conflict, lost.StatusCode);
            var body = await Body(lost);
            Assert.Equal("EXISTENCIA_INSUFICIENTE", body.GetProperty("code").GetString());
            Assert.Equal(0, body.GetProperty("data").GetProperty("lines")[0].GetProperty("available").GetInt32());
        }

        Assert.Equal(0, await StockOf(api, product));
        Assert.Equal((1, 1, 1), await Read(api, async db => (await db.Orders.CountAsync(), await db.OrderLines.CountAsync(), await db.PickupBookings.CountAsync())));
    }

    [Fact]
    public async Task TIE_05_two_customers_at_different_points_ask_for_the_last_unit_at_once_and_still_only_one_gets_it()
    {
        using var api = NewApi();
        var north = await SeedPoint(api, 5, "Punto Norte");
        var south = await SeedPoint(api, 5, "Punto Sur");
        var product = await SeedProduct(api, stock: 1);

        var responses = await Task.WhenAll(Order(api, north, product, "uno@correo.com"), Order(api, south, product, "dos@correo.com"));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        var lost = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("EXISTENCIA_INSUFICIENTE", (await Body(lost)).GetProperty("code").GetString());
        Assert.Equal(0, await StockOf(api, product));
        Assert.Equal((1, 1), await Read(api, async db => (await db.Orders.CountAsync(), await db.PickupBookings.CountAsync())));
    }

    [Fact]
    public async Task TIE_01_six_customers_ask_for_the_same_hour_with_two_spots_exactly_two_get_it_and_the_rest_are_told_the_hour_is_taken()
    {
        using var api = NewApi();
        var point = await SeedPoint(api, capacity: 2);
        var product = await SeedProduct(api, stock: 20);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Order(api, point, product, $"cliente{i}@correo.com")));

        Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        foreach (var lost in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal(HttpStatusCode.Conflict, lost.StatusCode);
            Assert.Equal("HORA_NO_DISPONIBLE", (await Body(lost)).GetProperty("code").GetString());
        }

        Assert.Equal(18, await StockOf(api, product)); // quien perdió la hora no se llevó existencia
        Assert.Equal((2, 2), await Read(api, async db => (await db.Orders.CountAsync(), await db.PickupBookings.CountAsync(b => b.Status == PickupBookingStatus.Confirmed))));
    }

    [Fact]
    public async Task TIE_01_the_last_spot_of_an_hour_for_a_new_order_and_for_a_hour_change_goes_to_only_one_of_them()
    {
        using var api = NewApi();
        var point = await SeedPoint(api, capacity: 1);
        var product = await SeedProduct(api, stock: 20);
        var existing = await Body(await Order(api, point, product, "ya@correo.com", "09:00")); // otra orden que el vendedor quiere mover a las 10:00
        var orderId = existing.GetProperty("id").GetGuid();

        var change = Task.Run(async () =>
        {
            using var scope = api.Services.CreateScope();
            try
            {
                await scope.ServiceProvider.GetRequiredService<IOrderManagementService>()
                    .ChangePickupAsync(orderId, new ChangePickupRequest(point, Tomorrow.ToString("yyyy-MM-dd"), "10:00"), Everything, CancellationToken.None);
                return true;
            }
            catch (ApiException e) when (e.Code == "HORA_NO_DISPONIBLE")
            {
                return false;
            }
        });
        var fresh = Order(api, point, product, "nuevo@correo.com", "10:00");

        var moved = await change;
        var created = (await fresh).StatusCode == HttpStatusCode.Created;

        Assert.NotEqual(moved, created); // uno solo se queda con la hora de las 10:00
        var confirmedAtTen = await Read(api, db => db.PickupBookings.CountAsync(b => b.Status == PickupBookingStatus.Confirmed && b.StartUtc.Hour == 14));
        Assert.Equal(1, confirmedAtTen);
        Assert.Equal(1, await Read(api, db => db.PickupBookings.CountAsync(b => b.Status == PickupBookingStatus.Confirmed && b.OrderId == orderId)));
    }

    [Fact]
    public async Task TIE_07_a_customer_cancelling_while_the_panel_cancels_gives_the_stock_back_and_frees_the_hour_only_once()
    {
        using var api = NewApi();
        var point = await SeedPoint(api, capacity: 2);
        var product = await SeedProduct(api, stock: 5);
        var created = await Body(await Order(api, point, product, "ana@correo.com", quantity: 2));
        var orderId = created.GetProperty("id").GetGuid();
        var code = created.GetProperty("trackingCode").GetString()!;
        Assert.Equal(3, await StockOf(api, product));

        var results = await Task.WhenAll(
            Run(api, s => s.GetRequiredService<ITrackingService>().CancelAppointmentAsync(code, CancellationToken.None)),
            Run(api, s => s.GetRequiredService<IOrderManagementService>().CancelAsync(orderId, new CancelOrderRequest("Pedido del cliente"), Everything, CancellationToken.None)));

        Assert.Contains(true, results);
        Assert.Equal(5, await StockOf(api, product)); // una sola vez
        Assert.Equal(PickupBookingStatus.Released, Assert.Single(await Read(api, db => db.PickupBookings.ToListAsync())).Status);
        Assert.True(await Read(api, db => db.Orders.Select(o => o.StockRestored).SingleAsync()));
    }

    [Fact]
    public async Task TIE_07_two_passes_of_the_release_at_once_cancel_the_order_once_give_back_the_stock_once_and_send_one_email()
    {
        using var api = NewApi();
        var point = await SeedPoint(api, capacity: 2);
        var product = await SeedProduct(api, stock: 5);
        var created = await Body(await Order(api, point, product, "ana@correo.com", quantity: 2));
        var pickupAt = await Read(api, db => db.Orders.Select(o => o.PickupAtUtc!.Value).SingleAsync());
        _clock.Set(new DateTimeOffset(DateTime.SpecifyKind(pickupAt.AddHours(48), DateTimeKind.Utc)));

        var counts = await Task.WhenAll(Release(api), Release(api), Release(api));

        Assert.Equal(1, counts.Sum());
        Assert.Equal(5, await StockOf(api, product));
        Assert.Equal(OrderStatus.Cancelled, await Read(api, db => db.Orders.Select(o => o.Status).SingleAsync()));
        Assert.Equal(PickupBookingStatus.Released, Assert.Single(await Read(api, db => db.PickupBookings.ToListAsync())).Status);
        Assert.Equal(1, await Read(api, db => db.OutgoingEmails.CountAsync(e => e.Template == EmailTemplate.StoreOrderReleased)));
        Assert.Equal(created.GetProperty("id").GetGuid(), await Read(api, db => db.OutgoingEmails.Where(e => e.Template == EmailTemplate.StoreOrderReleased).Select(e => e.ReferenceId).SingleAsync()));
    }

    [Fact]
    public async Task The_store_columns_and_the_new_keys_work_on_the_real_database_an_order_keeps_its_point_and_its_booking()
    {
        using var api = NewApi();
        var point = await SeedPoint(api, capacity: 1);
        var product = await SeedProduct(api, stock: 3);
        var created = await Body(await Order(api, point, product, "ana@correo.com"));

        var (order, booking) = await Read(api, async db => (await db.Orders.AsNoTracking().SingleAsync(), await db.PickupBookings.AsNoTracking().SingleAsync()));

        Assert.Equal((OrderType.Store, point), (order.Type, order.PickupPointId));
        Assert.Equal(((Guid?)order.Id, point, order.PickupAtUtc), (booking.OrderId, booking.PickupPointId, (DateTime?)booking.StartUtc));
        Assert.Equal(created.GetProperty("id").GetGuid(), order.Id);
    }

    private static async Task<int> Release(WebApplicationFactory<Program> api)
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IStoreOrderService>().ReleaseDueAsync(CancellationToken.None);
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
