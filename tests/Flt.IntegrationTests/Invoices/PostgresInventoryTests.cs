using Flt.Application.Catalog;
using Flt.Application.Common;
using Flt.Application.Invoices;
using Flt.Domain;
using Flt.Domain.Catalog;
using Flt.Domain.Invoices;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Flt.IntegrationTests.Invoices;

/// <summary>FAC-08: dos facturas que piden la última unidad al mismo tiempo, contra PostgreSQL real. Necesita Docker.</summary>
[Trait("Category", "Postgres")]
public class PostgresInventoryTests : IAsyncLifetime
{
    private static readonly ProductAccess Everything = new(true, true);
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    private WebApplicationFactory<Program> Start() => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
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

    private static async Task<Guid> Draft(IServiceProvider services, Guid productId, int quantity, string email)
    {
        using var scope = services.CreateScope();
        var draft = await scope.ServiceProvider.GetRequiredService<IInvoiceService>().CreateAsync(new CreateInvoiceRequest(
            nameof(InvoiceType.Electronics), null, "Marta Ruiz", email, "8295550101", [new InvoiceLineRequest(null, quantity, null, productId)], 0m, 0m, false),
            Everything, CancellationToken.None);
        return draft.Id;
    }

    [Fact]
    public async Task FAC_08_two_invoices_asking_for_the_last_units_at_once_never_leave_the_stock_negative()
    {
        using var api = Start();
        Guid productId;
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
            var product = Product.Create(new ProductInput(Area.Electronics, "Televisor de prueba", null, null, null, 9000m, 3, 0, true, null, null, [], ProductUsage.New, null), DateTime.UtcNow);
            db.Products.Add(product);
            await db.SaveChangesAsync();
            productId = product.Id;
        }

        var first = await Draft(api.Services, productId, 2, "uno@correo.com");
        var second = await Draft(api.Services, productId, 2, "dos@correo.com");

        var results = await Task.WhenAll(new[] { first, second }.Select(async id =>
        {
            using var scope = api.Services.CreateScope();
            try
            {
                await scope.ServiceProvider.GetRequiredService<IInvoiceService>().IssueAsync(id, Everything, CancellationToken.None);
                return (string?)null;
            }
            catch (ApiException e)
            {
                return e.Code;
            }
        }));

        Assert.Equal(1, results.Count(r => r is null));
        Assert.Equal("EXISTENCIA_INSUFICIENTE", Assert.Single(results, r => r is not null));
        using var check = api.Services.CreateScope();
        var db2 = check.ServiceProvider.GetRequiredService<FltDbContext>();
        Assert.Equal(1, await db2.Products.Where(p => p.Id == productId).Select(p => p.Stock).SingleAsync());
        Assert.Equal(1, await db2.Invoices.CountAsync(i => i.Status == InvoiceStatus.Issued && i.InventoryDeducted));
        Assert.Equal(1, await db2.Invoices.CountAsync(i => i.Status == InvoiceStatus.Draft && i.Number == null));
    }
}
