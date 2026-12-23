using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Orders;
using Flt.Domain.Orders;
using Flt.IntegrationTests.Invoices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Flt.IntegrationTests.Privacy;

/// <summary>SEG-07 y SEG-08. Hoy es martes 10 de marzo de 2026, 11:00 en Santo Domingo; las horas son las de mañana.</summary>
public class DataErasureTests : InvoiceTestBase
{
    private sealed record Created(Guid Id, string Code, string Email);

    private static async Task<Created> NewOrder(OrdersApi api, string start = "08:00", string email = "ana@correo.com", bool withPhoto = true)
    {
        var photos = withPhoto ? new[] { await UploadPhoto(api.Client) } : Array.Empty<Guid>();
        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client, start), b =>
        {
            b["email"] = email;
            b["photoIds"] = photos;
            b["description"] = "El portero suena raro desde la lluvia";
        }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        return new Created(body.GetProperty("id").GetGuid(), body.GetProperty("trackingCode").GetString()!, email);
    }

    private static async Task Post(OrdersApi api, Guid id, string path, object? body = null)
        => Assert.Equal(HttpStatusCode.OK, (await Send(api, HttpMethod.Post, $"/v1/panel/orders/{id}{path}", body)).StatusCode);

    /// <summary>Una orden cerrada hoy: con foto, nota interna y pago.</summary>
    private static async Task<Created> ClosedOrder(OrdersApi api, string start = "08:00", string email = "ana@correo.com", bool withPhoto = true)
    {
        var order = await NewOrder(api, start, email, withPhoto);
        await Post(api, order.Id, "/appointment/approve");
        await Post(api, order.Id, "/notes", new { text = "El cliente tiene un perro en el patio" });
        await Post(api, order.Id, "/evaluate", new { note = "Falla la fuente" });
        await Post(api, order.Id, "/payments", new { amount = 1420, method = "Cash" });
        await Post(api, order.Id, "/close");
        return order;
    }

    /// <summary>Una orden cancelada hoy: el negocio rechazó la cita.</summary>
    private static async Task<Created> CancelledOrder(OrdersApi api, string start = "10:00", string email = "luis@correo.com")
    {
        var order = await NewOrder(api, start, email);
        await Post(api, order.Id, "/appointment/reject", new { reason = "Ese día no hay técnico" });
        return order;
    }

    private static Task<HttpResponseMessage> Erase(OrdersApi api, Guid id, object? body = null, string? role = "Administrator")
        => api.Client.SendAsync(Request(HttpMethod.Delete, $"/v1/panel/orders/{id}/customer-data", role, body ?? new { identityConfirmed = true }));

    private static async Task<JsonElement> Detail(OrdersApi api, Guid id)
    {
        var response = await Send(api, HttpMethod.Get, $"/v1/panel/orders/{id}", null, "Administrator");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    private static async Task<int> RunDaily(OrdersApi api)
    {
        using var scope = api.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IPrivacyService>().EraseExpiredAsync(CancellationToken.None);
    }

    private static Task<List<Flt.Domain.Files.StoredFile>> StoredFiles(OrdersApi api) => Query(api, db => db.Files.AsNoTracking().ToListAsync());

    private static Task<Customer> CustomerOf(OrdersApi api, Guid orderId)
        => Query(api, async db => await db.Customers.AsNoTracking().SingleAsync(c => c.Id == db.Orders.Single(o => o.Id == orderId).CustomerId));

    private static void AssertErased(JsonElement detail, bool customerToo = true)
    {
        if (customerToo) Assert.Equal("Cliente eliminado", detail.GetProperty("customer").GetProperty("name").GetString());
        Assert.Equal("", detail.GetProperty("address").GetString());
        Assert.Equal("", detail.GetProperty("city").GetString());
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("reference").ValueKind);
        Assert.Equal(0, detail.GetProperty("latitude").GetDouble());
        Assert.Equal(0, detail.GetProperty("longitude").GetDouble());
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("description").ValueKind);
        Assert.Empty(detail.GetProperty("photoUrls").EnumerateArray());
        Assert.Empty(detail.GetProperty("notes").EnumerateArray());
        Assert.NotEqual(JsonValueKind.Null, detail.GetProperty("dataErasedAt").ValueKind);
    }

    // ---- SEG-07 ----

    [Fact]
    public async Task SEG_07_only_the_administrator_can_erase_the_data()
    {
        using var api = await CreateOrders();
        var order = await ClosedOrder(api);

        Assert.Equal(HttpStatusCode.Forbidden, (await Erase(api, order.Id, role: "Technician")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Erase(api, order.Id, role: "Salesperson")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Erase(api, order.Id, role: null)).StatusCode);

        Assert.Equal("Calle Duarte 12, Los Mameyes", (await Detail(api, order.Id)).GetProperty("address").GetString());
        Assert.Single(await StoredFiles(api));
        Assert.Equal(HttpStatusCode.OK, (await Erase(api, order.Id)).StatusCode);
    }

    [Fact]
    public async Task SEG_07_the_administrator_erases_and_the_order_keeps_its_numbers_and_payments()
    {
        using var api = await CreateOrders();
        var order = await ClosedOrder(api);
        var before = await Detail(api, order.Id);
        Assert.Single(before.GetProperty("photoUrls").EnumerateArray());
        Assert.Single(before.GetProperty("notes").EnumerateArray(), n => n.GetProperty("text").GetString() == "El cliente tiene un perro en el patio");

        var response = await Erase(api, order.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Ana", text);
        Assert.DoesNotContain("correo.com", text);
        Assert.DoesNotContain("Duarte", text);
        Assert.Equal(1, JsonDocument.Parse(text).RootElement.GetProperty("ordersErased").GetInt32());

        var detail = await Detail(api, order.Id);
        AssertErased(detail);
        Assert.Equal("0001", detail.GetProperty("number").GetString());
        Assert.Equal("Closed", detail.GetProperty("status").GetString());
        Assert.Equal(1420m, detail.GetProperty("total").GetDecimal());
        var payment = Assert.Single(detail.GetProperty("payments").EnumerateArray());
        Assert.Equal(1420m, payment.GetProperty("amount").GetDecimal());
        Assert.Empty(await StoredFiles(api));
        Assert.Empty(api.Storage.Objects);
        Assert.Equal(0, await Query(api, db => db.OrderNotes.CountAsync()));
        var customer = await CustomerOf(api, order.Id);
        Assert.Equal("Cliente eliminado", customer.Name);
        Assert.Equal("", customer.Phone);
        Assert.DoesNotContain("ana", customer.Email);
    }

    [Fact]
    public async Task SEG_07_the_invoice_its_payments_and_its_customer_copy_are_kept()
    {
        using var api = await CreateOrders();
        var order = await ClosedOrder(api);
        var invoiceId = await NewDraftId(api, new() { ["orderId"] = order.Id, ["lines"] = FiveThousand });
        await Issue(api, invoiceId);
        Assert.Equal(HttpStatusCode.OK, (await Pay(api, invoiceId, 2000m)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Erase(api, order.Id)).StatusCode);

        var invoice = await Get(api, invoiceId);
        Assert.Equal("Ana Pérez", invoice.GetProperty("customerName").GetString());
        Assert.Equal("ana@correo.com", invoice.GetProperty("customerEmail").GetString());
        Assert.Equal(2000m, Money(invoice, "paid"));
        Assert.Equal(1, await Query(api, db => db.Payments.CountAsync(p => p.InvoiceId == invoiceId)));
        Assert.Equal(1, await Query(api, db => db.Payments.CountAsync(p => p.OrderId == order.Id)));
    }

    [Fact]
    public async Task SEG_07_an_open_order_blocks_the_erasure_and_nothing_changes()
    {
        using var api = await CreateOrders();
        var open = await NewOrder(api);

        var response = await Erase(api, open.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("ORDEN_ABIERTA", await Code(response));
        Assert.Equal("No se puede borrar: el cliente tiene una orden abierta.", (await Json(response)).GetProperty("message").GetString());
        Assert.Equal("Calle Duarte 12, Los Mameyes", (await Detail(api, open.Id)).GetProperty("address").GetString());
        Assert.Single(await StoredFiles(api));
        Assert.Empty(await Query(api, db => db.AuditEntries.Where(e => e.Action == "DataErased").ToListAsync()));
    }

    [Fact]
    public async Task SEG_07_a_customer_with_another_open_order_is_not_erased_at_all()
    {
        using var api = await CreateOrders();
        var closed = await ClosedOrder(api, "08:00");
        var open = await NewOrder(api, "10:00");

        var response = await Erase(api, closed.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("ORDEN_ABIERTA", await Code(response));
        Assert.Equal("Calle Duarte 12, Los Mameyes", (await Detail(api, closed.Id)).GetProperty("address").GetString());
        Assert.Equal("Ana Pérez", (await CustomerOf(api, closed.Id)).Name);
        Assert.Equal("Calle Duarte 12, Los Mameyes", (await Detail(api, open.Id)).GetProperty("address").GetString());
    }

    [Fact]
    public async Task SEG_07_it_erases_every_order_of_the_customer()
    {
        using var api = await CreateOrders();
        var first = await ClosedOrder(api, "08:00");
        var second = await ClosedOrder(api, "10:00", withPhoto: false);

        var response = await Erase(api, first.Id);

        Assert.Equal(2, (await Json(response)).GetProperty("ordersErased").GetInt32());
        AssertErased(await Detail(api, first.Id));
        AssertErased(await Detail(api, second.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.GetAsync($"/v1/tracking/{second.Code}")).StatusCode);
    }

    [Fact]
    public async Task SEG_07_the_identity_must_be_confirmed()
    {
        using var api = await CreateOrders();
        var order = await ClosedOrder(api);

        foreach (var body in new object[] { new { }, new { identityConfirmed = false }, new { identityConfirmed = (bool?)null } })
        {
            var response = await Erase(api, order.Id, body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("SOLICITUD_INVALIDA", await Code(response));
            Assert.Equal(["identityConfirmed"], await Fields(response));
        }

        Assert.Equal("Calle Duarte 12, Los Mameyes", (await Detail(api, order.Id)).GetProperty("address").GetString());
    }

    [Fact]
    public async Task SEG_07_an_unknown_order_is_not_found()
    {
        using var api = await CreateOrders();

        var response = await Erase(api, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("ORDEN_NO_ENCONTRADA", await Code(response));
    }

    [Fact]
    public async Task SEG_07_the_history_says_who_did_it_without_keeping_the_erased_data()
    {
        using var api = await CreateOrders();
        var order = await ClosedOrder(api);

        await Erase(api, order.Id);

        var entry = Assert.Single(await Query(api, db => db.AuditEntries.AsNoTracking().Where(e => e.EntityType == "Order" && e.Action == "DataErased").ToListAsync()));
        Assert.Equal(order.Id.ToString(), entry.EntityId);
        Assert.Equal(AdminId, entry.UserId);
        Assert.Null(entry.OldValue);
        Assert.Null(entry.NewValue);
    }

    [Fact]
    public async Task SEG_07_repeating_the_request_changes_nothing()
    {
        using var api = await CreateOrders();
        var order = await ClosedOrder(api);
        var first = await Json(await Erase(api, order.Id));
        api.Factory.Clock.Advance(TimeSpan.FromDays(3));

        var again = await Erase(api, order.Id);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var second = await Json(again);
        Assert.Equal(0, second.GetProperty("ordersErased").GetInt32());
        Assert.Equal(first.GetProperty("erasedAt").GetDateTime(), second.GetProperty("erasedAt").GetDateTime());
        Assert.Single(await Query(api, db => db.AuditEntries.Where(e => e.Action == "DataErased").ToListAsync()));
    }

    [Fact]
    public async Task SEG_07_the_tracking_link_stops_working()
    {
        using var api = await CreateOrders();
        var order = await ClosedOrder(api);
        Assert.Equal(HttpStatusCode.OK, (await api.Client.GetAsync($"/v1/tracking/{order.Code}")).StatusCode);

        await Erase(api, order.Id);

        var response = await api.Client.GetAsync($"/v1/tracking/{order.Code}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("ORDEN_NO_ENCONTRADA", await Code(response));
    }

    [Fact]
    public async Task SEG_07_if_the_storage_fails_nothing_is_erased_and_it_can_be_retried()
    {
        using var api = await CreateOrders();
        var order = await ClosedOrder(api);
        api.Storage.Fails = true;

        var failed = await Erase(api, order.Id);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.Equal("ALMACENAMIENTO_NO_DISPONIBLE", await Code(failed));
        Assert.Equal("Calle Duarte 12, Los Mameyes", (await Detail(api, order.Id)).GetProperty("address").GetString());
        Assert.Single(await StoredFiles(api));

        api.Storage.Fails = false;
        Assert.Equal(HttpStatusCode.OK, (await Erase(api, order.Id)).StatusCode);
        AssertErased(await Detail(api, order.Id));
        Assert.Empty(await StoredFiles(api));
    }

    private static Task<List<Flt.Domain.OutgoingEmail>> EmailsOf(OrdersApi api, Guid orderId)
        => Query(api, db => db.OutgoingEmails.AsNoTracking().Where(e => e.ReferenceType == Flt.Domain.EmailReferenceType.Order && e.ReferenceId == orderId).ToListAsync());

    private static async Task QueueSentEmail(OrdersApi api, Guid orderId, string recipient)
    {
        using var scope = api.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>();
        var email = Flt.Domain.OutgoingEmail.Queue(Flt.Domain.EmailTemplate.OrderReceived, recipient, Flt.Domain.EmailReferenceType.Order, orderId, DateTimeOffset.UtcNow);
        email.MarkSent(DateTimeOffset.UtcNow);
        db.OutgoingEmails.Add(email);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task SEG_07_the_emails_of_the_order_lose_the_address_and_the_pending_ones_are_cancelled()
    {
        using var api = await CreateOrders();
        var order = await ClosedOrder(api, "08:00", "ana@correo.com");
        var other = await CancelledOrder(api, "10:00", "luis@correo.com");
        await QueueSentEmail(api, order.Id, "ana@correo.com");
        var before = await EmailsOf(api, order.Id);
        Assert.Contains(before, e => e.Status == Flt.Domain.EmailStatus.Pending);
        Assert.Contains(before, e => e.Status == Flt.Domain.EmailStatus.Sent);
        var otherBefore = await EmailsOf(api, other.Id);

        Assert.Equal(HttpStatusCode.OK, (await Erase(api, order.Id)).StatusCode);

        var after = await EmailsOf(api, order.Id);
        Assert.Equal(before.Count, after.Count);
        Assert.All(after, e =>
        {
            Assert.DoesNotContain("ana@correo.com", e.Recipient);
            Assert.EndsWith("@datos-borrados.invalid", e.Recipient);
            Assert.NotEqual(Flt.Domain.EmailStatus.Pending, e.Status);
        });
        Assert.Contains(after, e => e.Status == Flt.Domain.EmailStatus.Sent);
        Assert.Equal(otherBefore.Select(e => (e.Recipient, e.Status)), (await EmailsOf(api, other.Id)).Select(e => (e.Recipient, e.Status)));
        Assert.Contains(otherBefore, e => e.Recipient == "luis@correo.com");
    }

    [Fact]
    public async Task SEG_08_the_daily_task_also_clears_the_emails_of_the_order()
    {
        using var api = await CreateOrders();
        var order = await ClosedOrder(api);
        api.Factory.Clock.Advance(TimeSpan.FromDays(60));

        Assert.Equal(1, await RunDaily(api));

        var after = await EmailsOf(api, order.Id);
        Assert.NotEmpty(after);
        Assert.All(after, e =>
        {
            Assert.EndsWith("@datos-borrados.invalid", e.Recipient);
            Assert.NotEqual(Flt.Domain.EmailStatus.Pending, e.Status);
        });
    }

    // ---- SEG-08 ----

    [Fact]
    public async Task SEG_08_at_59_days_nothing_is_erased_and_at_60_a_closed_order_is()
    {
        using var api = await CreateOrders();
        var order = await ClosedOrder(api);
        api.Factory.Clock.Advance(TimeSpan.FromDays(59));

        Assert.Equal(0, await RunDaily(api));
        Assert.Equal("Calle Duarte 12, Los Mameyes", (await Detail(api, order.Id)).GetProperty("address").GetString());
        Assert.Single(await StoredFiles(api));

        api.Factory.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(1, await RunDaily(api));

        var detail = await Detail(api, order.Id);
        AssertErased(detail);
        Assert.Equal("Closed", detail.GetProperty("status").GetString());
        Assert.Equal(1420m, detail.GetProperty("total").GetDecimal());
        Assert.Single(detail.GetProperty("payments").EnumerateArray());
        Assert.Empty(await StoredFiles(api));
        Assert.Empty(api.Storage.Objects);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.GetAsync($"/v1/tracking/{order.Code}")).StatusCode);
        Assert.Equal("Cliente eliminado", (await CustomerOf(api, order.Id)).Name);
    }

    [Fact]
    public async Task SEG_08_a_cancelled_order_counts_from_its_cancellation()
    {
        using var api = await CreateOrders();
        var order = await CancelledOrder(api);
        api.Factory.Clock.Advance(TimeSpan.FromDays(59));
        Assert.Equal(0, await RunDaily(api));
        Assert.Single(await StoredFiles(api));

        api.Factory.Clock.Advance(TimeSpan.FromDays(1));

        Assert.Equal(1, await RunDaily(api));
        var detail = await Detail(api, order.Id);
        AssertErased(detail);
        Assert.Equal("Cancelled", detail.GetProperty("status").GetString());
        Assert.Empty(await StoredFiles(api));
    }

    [Fact]
    public async Task SEG_08_the_sixty_days_count_from_the_close_not_from_the_request()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);
        api.Factory.Clock.Advance(TimeSpan.FromDays(40));
        await Post(api, order.Id, "/appointment/reject", new { reason = "Sin técnico" });
        api.Factory.Clock.Advance(TimeSpan.FromDays(30)); // 70 días desde la solicitud, 30 desde el cierre

        Assert.Equal(0, await RunDaily(api));

        api.Factory.Clock.Advance(TimeSpan.FromDays(30));
        Assert.Equal(1, await RunDaily(api));
    }

    [Fact]
    public async Task SEG_08_an_open_order_is_never_erased_however_old()
    {
        using var api = await CreateOrders();
        var open = await NewOrder(api);
        api.Factory.Clock.Advance(TimeSpan.FromDays(400));

        Assert.Equal(0, await RunDaily(api));

        Assert.Equal("Calle Duarte 12, Los Mameyes", (await Detail(api, open.Id)).GetProperty("address").GetString());
        Assert.Single(await StoredFiles(api));
    }

    [Fact]
    public async Task SEG_08_the_invoice_and_the_payments_stay_and_the_audit_says_the_system_did_it()
    {
        using var api = await CreateOrders();
        var order = await ClosedOrder(api);
        var invoiceId = await NewDraftId(api, new() { ["orderId"] = order.Id, ["lines"] = FiveThousand });
        await Issue(api, invoiceId);
        await Pay(api, invoiceId, 1000m);
        api.Factory.Clock.Advance(TimeSpan.FromDays(60));

        Assert.Equal(1, await RunDaily(api));

        var invoice = await Get(api, invoiceId);
        Assert.Equal("Ana Pérez", invoice.GetProperty("customerName").GetString());
        Assert.Equal("PartiallyPaid", invoice.GetProperty("status").GetString());
        Assert.Equal(1000m, Money(invoice, "paid"));
        Assert.Equal(2, await Query(api, db => db.Payments.CountAsync()));
        var entry = Assert.Single(await Query(api, db => db.AuditEntries.AsNoTracking().Where(e => e.Action == "DataErased").ToListAsync()));
        Assert.Null(entry.UserId);
        Assert.Equal(order.Id.ToString(), entry.EntityId);
    }

    [Fact]
    public async Task SEG_08_running_it_again_does_nothing_and_a_storage_failure_is_retried()
    {
        using var api = await CreateOrders();
        var order = await ClosedOrder(api);
        api.Factory.Clock.Advance(TimeSpan.FromDays(60));
        api.Storage.Fails = true;

        Assert.Equal(0, await RunDaily(api));
        Assert.Equal("Calle Duarte 12, Los Mameyes", (await Detail(api, order.Id)).GetProperty("address").GetString());
        Assert.Single(await StoredFiles(api));

        api.Storage.Fails = false;
        Assert.Equal(1, await RunDaily(api));
        Assert.Equal(0, await RunDaily(api));
        Assert.Single(await Query(api, db => db.AuditEntries.Where(e => e.Action == "DataErased").ToListAsync()));
    }

    [Fact]
    public async Task SEG_08_a_failure_in_one_order_does_not_stop_the_others()
    {
        using var api = await CreateOrders();
        var withPhoto = await ClosedOrder(api, "08:00", "ana@correo.com");
        var withoutPhoto = await ClosedOrder(api, "10:00", "luis@correo.com", withPhoto: false);
        api.Factory.Clock.Advance(TimeSpan.FromDays(60));
        api.Storage.Fails = true;

        Assert.Equal(1, await RunDaily(api));

        Assert.Equal("Calle Duarte 12, Los Mameyes", (await Detail(api, withPhoto.Id)).GetProperty("address").GetString());
        AssertErased(await Detail(api, withoutPhoto.Id));
    }

    [Fact]
    public async Task SEG_08_the_customer_stays_while_another_of_its_orders_is_still_open()
    {
        using var api = await CreateOrders();
        var closed = await ClosedOrder(api, "08:00");
        await NewOrder(api, "10:00", withPhoto: false);
        api.Factory.Clock.Advance(TimeSpan.FromDays(60));

        Assert.Equal(1, await RunDaily(api));

        AssertErased(await Detail(api, closed.Id), customerToo: false);
        Assert.Equal("Ana Pérez", (await CustomerOf(api, closed.Id)).Name);
    }

    [Fact]
    public async Task SEG_08_the_daily_task_is_registered_and_the_tests_can_turn_it_off()
    {
        using var off = await CreateOrders();
        Assert.DoesNotContain(off.Factory.Services.GetServices<IHostedService>(), s => s.GetType().Name == "DataErasureService");

        using var on = await CreateOrders(c => c["Privacy:ErasureEnabled"] = "true");
        Assert.Contains(on.Factory.Services.GetServices<IHostedService>(), s => s.GetType().Name == "DataErasureService");
    }
}
