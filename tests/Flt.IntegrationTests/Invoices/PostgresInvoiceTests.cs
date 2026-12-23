using Flt.Application.Catalog;
using Flt.Application.Invoices;
using Flt.Domain.Invoices;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Flt.IntegrationTests.Invoices;

/// <summary>FAC-05: el número de factura contra PostgreSQL real, con ocho facturas emitidas a la vez. Necesita Docker.</summary>
[Trait("Category", "Postgres")]
public class PostgresInvoiceTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    [Fact]
    public async Task FAC_05_eight_invoices_issued_at_once_get_eight_different_consecutive_numbers()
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
        });
        var ids = new List<Guid>();
        for (var i = 0; i < 8; i++)
        {
            using var scope = api.Services.CreateScope();
            var draft = await scope.ServiceProvider.GetRequiredService<IInvoiceService>().CreateAsync(new CreateInvoiceRequest(
                nameof(InvoiceType.Electronics), null, "Marta Ruiz", $"marta{i}@correo.com", "8295550101", [new InvoiceLineRequest("Cable HDMI", 1, 500m)], 0m, 0m, false), new ProductAccess(true, true), CancellationToken.None);
            ids.Add(draft.Id);
        }

        var issued = await Task.WhenAll(ids.Select(async id =>
        {
            using var scope = api.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IInvoiceService>().IssueAsync(id, new ProductAccess(true, true), CancellationToken.None);
        }));

        Assert.Equal(Enumerable.Range(1, 8).Select(n => n.ToString("0000")), issued.Select(i => i.Number).Order());
        using var check = api.Services.CreateScope();
        var numbers = await check.ServiceProvider.GetRequiredService<FltDbContext>().Invoices.Select(i => i.Number).OrderBy(n => n).ToListAsync();
        Assert.Equal(Enumerable.Range(1, 8).Cast<int?>(), numbers);
    }
}
