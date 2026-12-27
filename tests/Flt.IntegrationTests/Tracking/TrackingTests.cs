using System.Net;
using System.Text.Json;
using Flt.Application.Emails;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.IntegrationTests.Orders;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flt.IntegrationTests.Tracking;

public class TrackingTests : OrdersTestBase
{
    private static async Task<string> CreateOrder(OrdersApi api, Action<Dictionary<string, object?>>? change = null, string start = "08:00")
    {
        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client, start), change));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("trackingCode").GetString()!;
    }

    [Fact]
    public async Task SEG_01_the_private_link_shows_the_order_without_a_session()
    {
        using var api = await CreateOrders();
        var code = await CreateOrder(api);

        var response = await api.Client.GetAsync($"/v1/tracking/{code}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var body = await Json(response);
        Assert.Equal("0001", body.GetProperty("number").GetString());
        Assert.Equal("Pending", body.GetProperty("status").GetString());
        Assert.Equal("Evaluación de intercomunicador", body.GetProperty("service").GetString());
        Assert.Equal("Kocom", body.GetProperty("brand").GetString());
        Assert.Equal("Calle Duarte 12, Los Mameyes", body.GetProperty("address").GetString());
        Assert.Equal("Santo Domingo Este", body.GetProperty("city").GetString());
        Assert.Equal(1420m, body.GetProperty("total").GetDecimal());
        Assert.Equal("Cash", body.GetProperty("paymentMethod").GetString());
        var appointment = body.GetProperty("appointment");
        Assert.Equal(("2026-03-11", "08:00", "09:00", "Pending"), (appointment.GetProperty("date").GetString(), appointment.GetProperty("start").GetString(), appointment.GetProperty("end").GetString(), appointment.GetProperty("status").GetString()));
        Assert.Equal(DateTimeKind.Utc, body.GetProperty("createdAt").GetDateTime().Kind);
    }

    [Fact]
    public async Task SEG_01_it_never_shows_internal_data_or_the_customers_private_details()
    {
        using var api = await CreateOrders();
        var code = await CreateOrder(api);

        var text = await (await api.Client.GetAsync($"/v1/tracking/{code}")).Content.ReadAsStringAsync();

        foreach (var forbidden in new[] { "phone", "email", "ana@correo.com", "8095550100", "latitude", "longitude", "18.4861", "note", "nota", "customer", "trackingCode", "internal", "ownerId", "termsAcceptedAt", "Ana Pérez" })
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
        var keys = JsonDocument.Parse(text).RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.Equal(["number", "status", "service", "brand", "address", "city", "total", "paymentMethod", "createdAt", "appointment", "canCancel", "whatsApp", "type", "lines", "distanceKm", "distanceFee", "pickup", "transferAccounts", "proof"], keys);
    }

    [Fact]
    public async Task SEG_01_a_code_that_does_not_exist_is_not_found_and_gives_no_hints()
    {
        using var api = await CreateOrders();
        await CreateOrder(api);

        foreach (var wrong in new[] { "no-existe", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "0001", "1", new string('x', 300) })
        {
            var response = await api.Client.GetAsync($"/v1/tracking/{wrong}");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            var body = await Json(response);
            Assert.Equal("ORDEN_NO_ENCONTRADA", body.GetProperty("code").GetString());
            Assert.DoesNotContain("0001", body.GetProperty("message").GetString());
        }
    }

    [Fact]
    public async Task SEG_01_the_link_cannot_be_guessed_from_the_order_number_or_from_another_order()
    {
        using var api = await CreateOrders();
        var first = await CreateOrder(api);
        var second = await CreateOrder(api, b => b["email"] = "otra@correo.com", "10:00");

        Assert.NotEqual(first, second);
        Assert.True(first.Length >= 32);
        Assert.Equal("0002", (await Json(await api.Client.GetAsync($"/v1/tracking/{second}"))).GetProperty("number").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.GetAsync("/v1/tracking/1")).StatusCode);
    }

    [Fact]
    public async Task SEG_01_the_appointment_status_follows_the_agenda()
    {
        using var api = await CreateOrders();
        var code = await CreateOrder(api);
        using (var scope = api.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>();
            (await db.Appointments.SingleAsync()).Approve();
            await db.SaveChangesAsync();
        }

        var body = await Json(await api.Client.GetAsync($"/v1/tracking/{code}"));

        Assert.Equal("Approved", body.GetProperty("appointment").GetProperty("status").GetString());
    }

    [Fact]
    public async Task SEG_01_an_order_without_appointment_or_charge_shows_none()
    {
        using var api = await CreateOrders();
        api.Travel.Fails = true;
        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), null));
        var code = (await Json(response)).GetProperty("trackingCode").GetString();

        var body = await Json(await api.Client.GetAsync($"/v1/tracking/{code}"));

        Assert.Equal(JsonValueKind.Null, body.GetProperty("appointment").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("total").ValueKind);
    }

    [Fact]
    public async Task SEG_02_if_the_emails_cannot_be_queued_the_order_is_kept()
    {
        var travel = new FakeTravelTimeProvider { Seconds = 35 * 60 };
        using var factory = new ApiFactory(configureServices: s =>
        {
            s.RemoveAll<Flt.Application.Visits.ITravelTimeProvider>();
            s.AddSingleton<Flt.Application.Visits.ITravelTimeProvider>(travel);
            s.RemoveAll<IEmailQueue>();
            s.AddScoped<IEmailQueue, ThrowingQueue>();
        });
        var client = factory.CreateClient();
        await SetRates(client);
        await Publish(client, Tomorrow, ("08:00", "17:00"));

        var response = await PostRepair(client, Body(await KocomId(client), await HoldId(client)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>();
        Assert.Equal(1, await db.Orders.CountAsync());
        Assert.Equal(1, await db.Appointments.CountAsync());
    }

    [Fact]
    public async Task SEG_02_if_the_provider_fails_when_sending_the_order_stays_and_the_email_is_retried_later()
    {
        var sender = new FakeEmailSender();
        sender.FailNext(1, EmailFailureReason.ProviderUnavailable);
        using var api = await CreateOrders();
        var code = await CreateOrder(api);
        using var scope = api.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>();
        var queued = await db.OutgoingEmails.Where(e => e.Template == EmailTemplate.OrderReceived).SingleAsync();
        Assert.Equal(EmailStatus.Pending, queued.Status);

        // Una vuelta del despachador con el proveedor caído: el correo sigue pendiente, con su próximo intento, y la orden se ve.
        var dispatcher = new EmailDispatcher(
            scope.ServiceProvider.GetRequiredService<IOutgoingEmailStore>(), scope.ServiceProvider.GetServices<IEmailModelProvider>(),
            new Flt.Emails.BlazorEmailRenderer(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance), sender, api.Factory.Clock,
            scope.ServiceProvider.GetRequiredService<EmailOptions>(), Microsoft.Extensions.Logging.Abstractions.NullLogger<EmailDispatcher>.Instance);
        await dispatcher.RunOnceAsync();

        db.ChangeTracker.Clear();
        var after = await db.OutgoingEmails.AsNoTracking().SingleAsync(e => e.Id == queued.Id);
        Assert.Equal(EmailStatus.Pending, after.Status);
        Assert.True(after.NextAttemptAt > api.Factory.Clock.UtcNow);
        Assert.Equal(HttpStatusCode.OK, (await api.Client.GetAsync($"/v1/tracking/{code}")).StatusCode);

        // Más tarde, con el proveedor de vuelta, el mismo correo sale.
        api.Factory.Clock.Advance(TimeSpan.FromHours(1));
        await dispatcher.RunOnceAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(EmailStatus.Sent, (await db.OutgoingEmails.AsNoTracking().SingleAsync(e => e.Id == queued.Id)).Status);
        Assert.Contains(sender.Sent, m => m.Recipient == "ana@correo.com" && m.Email.Subject == "Recibimos tu solicitud");
    }

    private sealed class ThrowingQueue : IEmailQueue
    {
        public Task<Guid> EnqueueAsync(EmailTemplate template, string recipient, EmailReferenceType referenceType, Guid referenceId, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("La cola de correos no responde.");
    }
}
