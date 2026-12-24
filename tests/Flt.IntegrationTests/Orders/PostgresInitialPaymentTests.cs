using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Common;
using Flt.Application.Orders;
using Flt.Application.Visits;
using Flt.Domain;
using Flt.Domain.Availability;
using Flt.Domain.Catalog;
using Flt.Domain.Orders;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace Flt.IntegrationTests.Orders;

/// <summary>EQU-06, EQU-07: dos pagos iniciales a la vez y dos pagos del resto que juntos pasan del saldo, contra PostgreSQL real. Necesita Docker.</summary>
[Trait("Category", "Postgres")]
public class PostgresInitialPaymentTests : IAsyncLifetime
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

    /// <summary>Una compra aprobada de dos videoporteros de RD$6,500 más la distancia (RD$13,000 sin tarifa por distancia).</summary>
    private static async Task<Guid> ApprovedOrder(WebApplicationFactory<Program> api)
    {
        Guid productId;
        DateOnly tomorrow;
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
            (await db.ServiceRates.SingleAsync()).Update(1000, 50, 15, 15, 18.5, -69.85);
            tomorrow = DateOnly.FromDateTime(scope.ServiceProvider.GetRequiredService<IClock>().SantoDomingoNow.DateTime).AddDays(1);
            db.AvailabilityBlocks.Add(AvailabilityBlock.Create(Area.Intercom, tomorrow, new TimeOnly(8, 0), new TimeOnly(17, 0)));
            var product = Product.Create(new ProductInput(Area.Intercom, "Videoportero de prueba", null, ProductCategory.VideoIntercom, null, 6500m, 5, 60, true, null, null, [], null, null), DateTime.UtcNow);
            db.Products.Add(product);
            await db.SaveChangesAsync();
            productId = product.Id;
        }

        var client = api.CreateClient();
        var hold = await client.PostAsJsonAsync("/v1/visits/holds", new
        {
            latitude = 18.4861, longitude = -69.8312, date = tomorrow.ToString("yyyy-MM-dd"), start = "08:00", items = new[] { new { productId, quantity = 2 } },
        });
        Assert.Equal(HttpStatusCode.OK, hold.StatusCode);
        var holdId = JsonDocument.Parse(await hold.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();
        var created = await client.PostAsJsonAsync("/v1/orders/equipment", new
        {
            address = "Calle 1", city = "Santo Domingo Este", latitude = 18.4861, longitude = -69.8312, holdId, name = "Ana", phone = "8095550100", email = "ana@correo.com",
            paymentMethod = "Cash", acceptedTerms = true, items = new[] { new { productId, quantity = 2 } },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();
        using var approve = api.Services.CreateScope();
        await approve.ServiceProvider.GetRequiredService<IOrderManagementService>().ApproveAsync(id, new Flt.Application.Catalog.ProductAccess(true, true), CancellationToken.None);
        return id;
    }

    private static async Task<ApiException?> Run(WebApplicationFactory<Program> api, Func<IOrderManagementService, Task> action)
    {
        using var scope = api.Services.CreateScope();
        try
        {
            await action(scope.ServiceProvider.GetRequiredService<IOrderManagementService>());
            return null;
        }
        catch (ApiException e)
        {
            return e;
        }
    }

    [Fact]
    public async Task EQU_06_two_initial_payments_at_once_register_only_one_with_one_invoice()
    {
        using var api = NewApi();
        var id = await ApprovedOrder(api);

        var results = await Task.WhenAll(
            Run(api, s => s.RegisterInitialPaymentAsync(id, new RegisterInitialPaymentRequest(5000m, "Cash"), new Flt.Application.Catalog.ProductAccess(true, true), CancellationToken.None)),
            Run(api, s => s.RegisterInitialPaymentAsync(id, new RegisterInitialPaymentRequest(6000m, "Cash"), new Flt.Application.Catalog.ProductAccess(true, true), CancellationToken.None)));

        Assert.Equal(1, results.Count(r => r is null));
        var lost = Assert.Single(results, r => r is not null)!;
        Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (lost.Status, lost.Code));
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        Assert.Equal(1, await db.Payments.CountAsync());
        Assert.Equal(1, await db.Invoices.CountAsync());
        var order = await db.Orders.SingleAsync();
        Assert.Equal((await db.Payments.SingleAsync()).Amount, order.InitialPaymentAmount);
        Assert.Equal((await db.Invoices.SingleAsync()).Id, order.InvoiceId);
    }

    [Fact]
    public async Task EQU_07_two_payments_of_the_rest_that_together_pass_the_balance_never_pass_it()
    {
        using var api = NewApi();
        var id = await ApprovedOrder(api);
        Assert.Null(await Run(api, s => s.RegisterInitialPaymentAsync(id, new RegisterInitialPaymentRequest(1000m, "Cash"), new Flt.Application.Catalog.ProductAccess(true, true), CancellationToken.None))); // saldo de 12,000

        var results = await Task.WhenAll(
            Run(api, s => s.RegisterPaymentAsync(id, new RegisterPaymentRequest(7000m, "Cash"), new Flt.Application.Catalog.ProductAccess(true, true), CancellationToken.None)),
            Run(api, s => s.RegisterPaymentAsync(id, new RegisterPaymentRequest(7000m, "Cash"), new Flt.Application.Catalog.ProductAccess(true, true), CancellationToken.None)));

        Assert.Equal(1, results.Count(r => r is null));
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        var invoice = await db.Invoices.SingleAsync();
        Assert.Equal((8000m, 5000m), (invoice.PaidAmount, invoice.Balance));
        Assert.Equal(8000m, (await db.Payments.ToListAsync()).Sum(p => p.Amount));
    }
}
