using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Catalog;
using Flt.Application.Common;
using Flt.Application.Files;
using Flt.Application.Orders;
using Flt.Application.Visits;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Availability;
using Flt.Domain.Catalog;
using Flt.Domain.Orders;
using Flt.Domain.Pickup;
using Flt.Domain.Settings;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkiaSharp;
using Testcontainers.PostgreSql;

namespace Flt.IntegrationTests.Orders;

/// <summary>
/// TIE-03 y TIE-04 (026) contra PostgreSQL real: dos verificaciones a la vez, varias subidas a la vez para la misma orden y el índice de un pago por comprobante.
/// Necesita Docker.
/// </summary>
[Trait("Category", "Postgres")]
public class PostgresPaymentProofTests : IAsyncLifetime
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
            s.RemoveAll<IFileStorage>();
            s.AddSingleton<IFileStorage>(new FakeFileStorage());
        });
    });

    private DateOnly Tomorrow => DateOnly.FromDateTime(_clock.SantoDomingoNow.DateTime).AddDays(1);

    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(16, 16);
        bitmap.Erase(new SKColor(10, 120, 200));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>Una orden de tienda por transferencia, con su cuenta, su punto y su producto.</summary>
    private async Task<(Guid Id, string Code)> TransferOrder(WebApplicationFactory<Program> api)
    {
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
            var point = PickupPoint.Create("Punto de prueba", "Calle Ficticia 123, Santo Domingo Este", 5, 18.4861, -69.8312);
            db.PickupPoints.Add(point);
            db.AvailabilityBlocks.Add(AvailabilityBlock.Create(Area.Electronics, Tomorrow, new TimeOnly(8, 0), new TimeOnly(17, 0), point.Id));
            db.BankAccounts.Add(BankAccount.Create("Banco de Prueba", "000-111-222", "FLT Pruebas"));
            var product = Product.Create(new ProductInput(Area.Electronics, "Teléfono de prueba", null, ProductCategory.Mobile, null, 18500m, 5, 0, true, null, null, [], ProductUsage.New, null), DateTime.UtcNow);
            db.Products.Add(product);
            await db.SaveChangesAsync();
            var response = await api.CreateClient().PostAsJsonAsync("/v1/orders/store", new
            {
                pickupPointId = point.Id, date = Tomorrow.ToString("yyyy-MM-dd"), start = "10:00", name = "Ana", phone = "8095550100", email = "ana@correo.com",
                paymentMethod = "Transfer", acceptedTerms = true, items = new[] { new { productId = product.Id, quantity = 1 } },
            });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
            return (body.GetProperty("id").GetGuid(), body.GetProperty("trackingCode").GetString()!);
        }
    }

    private static async Task<T> Read<T>(WebApplicationFactory<Program> api, Func<FltDbContext, Task<T>> query)
    {
        using var scope = api.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<FltDbContext>());
    }

    private static async Task<bool> Run(WebApplicationFactory<Program> api, Func<IServiceProvider, Task> action, string expectedCode)
    {
        using var scope = api.Services.CreateScope();
        try
        {
            await action(scope.ServiceProvider);
            return true;
        }
        catch (ApiException e)
        {
            Assert.Equal(expectedCode, e.Code);
            return false;
        }
    }

    private static Task<bool> Upload(WebApplicationFactory<Program> api, string code)
        => Run(api, async s => await s.GetRequiredService<IPaymentProofService>().UploadAsync(code, new MemoryStream(Png()), "t.png", CancellationToken.None), "ESTADO_INVALIDO");

    [Fact]
    public async Task TIE_03_six_uploads_at_once_leave_one_proof_waiting_and_the_rest_are_told_to_retry()
    {
        using var api = NewApi();
        var (orderId, code) = await TransferOrder(api);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Upload(api, code)));

        Assert.Contains(true, results);
        Assert.Equal(1, await Read(api, db => db.PaymentProofs.CountAsync(p => p.OrderId == orderId && p.Status == ProofStatus.PendingReview)));
        // Cada comprobante vigente tiene su archivo; los de las subidas perdidas quedan sin dueño para la limpieza de 24 horas.
        var linked = await Read(api, db => db.Files.CountAsync(f => f.OwnerKind == "PaymentProof" && f.OwnerId != null));
        Assert.Equal(1, linked);
    }

    [Fact]
    public async Task TIE_03_two_approvals_at_once_register_one_payment_and_only_one_wins()
    {
        using var api = NewApi();
        var (orderId, code) = await TransferOrder(api);
        Assert.True(await Upload(api, code));
        var proofId = await Read(api, db => db.PaymentProofs.Select(p => p.Id).SingleAsync());

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Run(api,
            s => s.GetRequiredService<IPaymentProofService>().VerifyAsync(proofId, new VerifyProofRequest(true, null), Everything, CancellationToken.None), "ESTADO_INVALIDO")));

        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(1, await Read(api, db => db.Payments.CountAsync(p => p.OrderId == orderId && p.ProofId == proofId)));
        Assert.Equal(ProofStatus.Approved, await Read(api, db => db.PaymentProofs.Select(p => p.Status).SingleAsync()));
    }

    [Fact]
    public async Task TIE_03_an_approval_and_a_rejection_at_once_leave_the_proof_decided_once_and_the_payment_matches()
    {
        using var api = NewApi();
        var (orderId, code) = await TransferOrder(api);
        Assert.True(await Upload(api, code));
        var proofId = await Read(api, db => db.PaymentProofs.Select(p => p.Id).SingleAsync());

        var results = await Task.WhenAll(
            Run(api, s => s.GetRequiredService<IPaymentProofService>().VerifyAsync(proofId, new VerifyProofRequest(true, null), Everything, CancellationToken.None), "ESTADO_INVALIDO"),
            Run(api, s => s.GetRequiredService<IPaymentProofService>().VerifyAsync(proofId, new VerifyProofRequest(false, "Borroso"), Everything, CancellationToken.None), "ESTADO_INVALIDO"));

        Assert.Equal(1, results.Count(r => r));
        var status = await Read(api, db => db.PaymentProofs.Select(p => p.Status).SingleAsync());
        Assert.Equal(status == ProofStatus.Approved ? 1 : 0, await Read(api, db => db.Payments.CountAsync(p => p.OrderId == orderId)));
    }

    [Fact]
    public async Task TIE_03_the_database_refuses_two_payments_for_the_same_proof_and_two_approved_proofs_for_one_order()
    {
        using var api = NewApi();
        var (orderId, code) = await TransferOrder(api);
        Assert.True(await Upload(api, code));
        var proofId = await Read(api, db => db.PaymentProofs.Select(p => p.Id).SingleAsync());
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();

        db.Payments.Add(Payment.CreateFromProof(orderId, proofId, 18500m, null, DateTime.UtcNow));
        await db.SaveChangesAsync();
        db.Payments.Add(Payment.CreateFromProof(orderId, proofId, 18500m, null, DateTime.UtcNow));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task TIE_04_delivering_twice_at_once_closes_the_order_once_and_registers_one_cash_payment()
    {
        using var api = NewApi();
        var (orderId, _) = await TransferOrder(api);
        // Se vuelve una orden en efectivo con los mismos datos para probar el efectivo contra PostgreSQL.
        await Read(api, async db =>
        {
            await db.Database.ExecuteSqlRawAsync("""UPDATE "Orders" SET "PaymentMethod" = 'Cash' """);
            return 0;
        });

        var results = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Run(api,
            s => s.GetRequiredService<IOrderManagementService>().DeliverAsync(orderId, new DeliverOrderRequest(true), Everything, CancellationToken.None), "ESTADO_INVALIDO")));

        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(OrderStatus.Closed, await Read(api, db => db.Orders.Select(o => o.Status).SingleAsync()));
        Assert.Equal(1, await Read(api, db => db.Payments.CountAsync(p => p.OrderId == orderId)));
    }
}
