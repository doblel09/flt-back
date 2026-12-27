using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Orders;
using Flt.IntegrationTests.Orders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Appointments;

/// <summary>CIT-07, CIT-08, CIT-09, REP-04 y REP-05. Hoy es martes 10 a las 11:00; la cita de mañana es el miércoles 11 a las 8:00.</summary>
public class AppointmentManagementTests : OrdersTestBase
{
    private sealed record Created(Guid Id, string Code);

    private static async Task<Created> NewOrder(OrdersApi api, string start = "08:00", Action<Dictionary<string, object?>>? change = null)
    {
        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client, start), change));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        return new Created(body.GetProperty("id").GetGuid(), body.GetProperty("trackingCode").GetString()!);
    }

    private static Task<HttpResponseMessage> Panel(OrdersApi api, HttpMethod method, string path, object? body = null, string role = "Technician")
        => api.Client.SendAsync(Request(method, $"/v1/panel/orders{path}", role, body ?? (method == HttpMethod.Post ? new { } : null)));

    private static Task<HttpResponseMessage> Track(OrdersApi api, HttpMethod method, string code, string path = "", object? body = null)
        => api.Client.SendAsync(Request(method, $"/v1/tracking/{code}{path}", null, body));

    private static async Task<JsonElement> Tracking(OrdersApi api, Created order) => await Json(await Track(api, HttpMethod.Get, order.Code));

    private static async Task<string[]> Hours(OrdersApi api, DateOnly day)
    {
        var response = await api.Client.PostAsJsonAsync("/v1/visits/slots", new { latitude = 18.4861, longitude = -69.8312 });
        var days = (await Json(response)).GetProperty("days").EnumerateArray();
        return days.Single(d => d.GetProperty("date").GetString() == day.ToString("yyyy-MM-dd")).GetProperty("slots").EnumerateArray().Select(s => s.GetProperty("start").GetString()!).ToArray();
    }

    private static Task<int> Emails(OrdersApi api, EmailTemplate template)
        => Query(api, db => db.Database.SqlQuery<int>($"SELECT COUNT(*) AS \"Value\" FROM \"OutgoingEmails\" WHERE \"Template\" = {template.ToString()}").SingleAsync());

    // ---- CIT-07 ----

    [Fact]
    public async Task CIT_07_the_technician_approves_and_the_customer_is_told()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);

        var response = await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/approve");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await Json(response);
        Assert.Equal("Approved", detail.GetProperty("appointment").GetProperty("status").GetString());
        Assert.Equal("Confirmed", detail.GetProperty("status").GetString());
        Assert.Equal("Approved", (await Tracking(api, order)).GetProperty("appointment").GetProperty("status").GetString());
        Assert.Equal(1, await Emails(api, EmailTemplate.AppointmentUpdated));
    }

    [Fact]
    public async Task CIT_07_only_the_area_users_can_answer_and_only_a_pending_appointment()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);

        Assert.Equal(HttpStatusCode.Forbidden, (await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/approve", role: "Salesperson")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.Client.PostAsJsonAsync($"/v1/panel/orders/{order.Id}/appointment/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/approve", role: "Administrator")).StatusCode);

        var again = await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/approve");
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("ESTADO_INVALIDO", (await Json(again)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await Panel(api, HttpMethod.Post, $"/{Guid.NewGuid()}/appointment/approve")).StatusCode);
    }

    [Fact]
    public async Task CIT_07_rejecting_without_a_reason_fails_and_the_appointment_stays_pending()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);

        foreach (var reason in new object?[] { null, "", "   ", new string('x', 301) })
        {
            var response = await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/reject", new { reason });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(["reason"], await Fields(response));
        }

        Assert.Equal("Pending", (await Tracking(api, order)).GetProperty("appointment").GetProperty("status").GetString());
        Assert.Equal(0, await Emails(api, EmailTemplate.AppointmentUpdated));
    }

    [Fact]
    public async Task CIT_07_rejecting_with_a_reason_frees_the_hour_and_tells_the_customer()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);
        Assert.DoesNotContain("08:00", await Hours(api, Tomorrow));

        var response = await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/reject", new { reason = "Ese día no hay técnico en tu zona." });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await Json(response);
        Assert.Equal("Rejected", detail.GetProperty("appointment").GetProperty("status").GetString());
        Assert.Equal("Ese día no hay técnico en tu zona.", detail.GetProperty("appointment").GetProperty("reason").GetString());
        Assert.Equal("Cancelled", detail.GetProperty("status").GetString());
        Assert.Contains("08:00", await Hours(api, Tomorrow));
        Assert.Equal(1, await Emails(api, EmailTemplate.AppointmentUpdated));
    }

    [Fact]
    public async Task CIT_07_an_order_without_appointment_cannot_be_approved()
    {
        using var api = await CreateOrders();
        api.Travel.Fails = true;
        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), null));
        var id = (await Json(response)).GetProperty("id").GetGuid();

        var approve = await Panel(api, HttpMethod.Post, $"/{id}/appointment/approve");

        Assert.Equal(HttpStatusCode.Conflict, approve.StatusCode);
        Assert.Equal("SIN_CITA", (await Json(approve)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task CIT_07_the_email_says_what_happened_with_the_appointment()
    {
        using var api = await CreateOrders();
        await Publish(api.Client, Tomorrow.AddDays(1), ("08:00", "17:00"));
        var approved = await NewOrder(api, "08:00");
        var rejected = await NewOrder(api, "11:00", b => b["email"] = "dos@correo.com");
        var proposed = await NewOrder(api, "14:00", b => b["email"] = "tres@correo.com");
        await Panel(api, HttpMethod.Post, $"/{approved.Id}/appointment/approve");
        await Panel(api, HttpMethod.Post, $"/{rejected.Id}/appointment/reject", new { reason = "Ese día no hay técnico en tu zona." });
        await Panel(api, HttpMethod.Post, $"/{proposed.Id}/appointment/propose", new { date = Tomorrow.AddDays(1).ToString("yyyy-MM-dd"), start = "10:00" });

        using var scope = api.Factory.Services.CreateScope();
        var renderer = new Flt.Emails.BlazorEmailRenderer(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var provider = scope.ServiceProvider.GetServices<Flt.Application.Emails.IEmailModelProvider>().Single(p => p.Template == EmailTemplate.AppointmentUpdated);
        var queued = await scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>().OutgoingEmails.Where(e => e.Template == EmailTemplate.AppointmentUpdated).ToListAsync();
        async Task<Flt.Application.Emails.RenderedEmail> Mail(Created order) => await renderer.RenderAsync(await provider.BuildAsync(queued.Single(e => e.ReferenceId == order.Id)));

        var a = await Mail(approved);
        Assert.Equal("Tu cita está aprobada", a.Subject);
        Assert.Contains("Miércoles 11, 8:00 a. m.", a.Text);
        var r = await Mail(rejected);
        Assert.Equal("No podemos atender tu cita", r.Subject);
        Assert.Contains("Motivo: Ese día no hay técnico en tu zona.", r.Text);
        var p = await Mail(proposed);
        Assert.Equal("Te proponemos otra hora", p.Subject);
        Assert.Contains("Hora que pediste: Miércoles 11, 2:00 p. m.", p.Text);
        Assert.Contains("Hora propuesta: Jueves 12, 10:00 a. m.", p.Text);
        Assert.Contains($"/mi-orden/{proposed.Code}", p.Html);
    }

    // ---- CIT-08 ----

    [Fact]
    public async Task CIT_08_proposing_moves_the_appointment_holds_the_new_hour_and_frees_the_old_one()
    {
        using var api = await CreateOrders();
        await Publish(api.Client, Tomorrow.AddDays(1), ("08:00", "17:00"));
        var order = await NewOrder(api);

        var response = await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/propose", new { date = Tomorrow.AddDays(1).ToString("yyyy-MM-dd"), start = "14:00" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var appointment = (await Json(response)).GetProperty("appointment");
        Assert.Equal(("Proposed", "2026-03-12", "14:00", "2026-03-11", "08:00"), (appointment.GetProperty("status").GetString(), appointment.GetProperty("date").GetString(),
            appointment.GetProperty("start").GetString(), appointment.GetProperty("requestedDate").GetString(), appointment.GetProperty("requestedStart").GetString()));
        Assert.Equal("Pending", (await Json(response)).GetProperty("status").GetString());
        Assert.Contains("08:00", await Hours(api, Tomorrow));
        Assert.DoesNotContain("14:00", await Hours(api, Tomorrow.AddDays(1)));
        Assert.Equal(1, await Emails(api, EmailTemplate.AppointmentUpdated));

        var seen = (await Tracking(api, order)).GetProperty("appointment");
        Assert.Equal(("Proposed", "14:00", "08:00"), (seen.GetProperty("status").GetString(), seen.GetProperty("start").GetString(), seen.GetProperty("requestedStart").GetString()));
        Assert.Equal(DateTimeKind.Utc, seen.GetProperty("expiresAt").GetDateTime().Kind);
    }

    [Fact]
    public async Task CIT_08_the_proposed_hour_must_be_one_the_agenda_offers()
    {
        using var api = await CreateOrders();
        await NewOrder(api, "08:00");
        var other = await NewOrder(api, "11:00");

        foreach (var (date, start) in new[] { (Tomorrow, "08:00"), (Tomorrow, "11:00"), (Tomorrow, "20:00"), (Tomorrow.AddDays(3), "09:00") })
        {
            var response = await Panel(api, HttpMethod.Post, $"/{other.Id}/appointment/propose", new { date = date.ToString("yyyy-MM-dd"), start });
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("HORA_NO_DISPONIBLE", (await Json(response)).GetProperty("code").GetString());
        }

        var invalid = await Panel(api, HttpMethod.Post, $"/{other.Id}/appointment/propose", new { date = "mañana", start = "9" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("Pending", (await Tracking(api, other)).GetProperty("appointment").GetProperty("status").GetString());
    }

    [Fact]
    public async Task CIT_08_the_customer_accepts_the_proposed_hour_from_their_link()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);
        await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/propose", new { date = Tomorrow.ToString("yyyy-MM-dd"), start = "14:00" });

        var response = await Track(api, HttpMethod.Post, order.Code, "/response", new { accept = true });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("Approved", body.GetProperty("appointment").GetProperty("status").GetString());
        Assert.Equal("14:00", body.GetProperty("appointment").GetProperty("start").GetString());
        Assert.Equal("Confirmed", body.GetProperty("status").GetString());
        Assert.Equal("Confirmed", (await Json(await Panel(api, HttpMethod.Get, $"/{order.Id}"))).GetProperty("status").GetString());
    }

    [Fact]
    public async Task CIT_08_the_customer_declines_and_the_proposed_hour_is_freed()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);
        await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/propose", new { date = Tomorrow.ToString("yyyy-MM-dd"), start = "14:00" });
        Assert.DoesNotContain("14:00", await Hours(api, Tomorrow));

        var response = await Track(api, HttpMethod.Post, order.Code, "/response", new { accept = false });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Cancelled", (await Json(response)).GetProperty("appointment").GetProperty("status").GetString());
        Assert.Contains("14:00", await Hours(api, Tomorrow));
        Assert.Contains("08:00", await Hours(api, Tomorrow));
    }

    [Fact]
    public async Task CIT_08_after_24_hours_without_an_answer_the_hour_is_freed_and_it_can_no_longer_be_accepted()
    {
        using var api = await CreateOrders();
        await Publish(api.Client, Tomorrow.AddDays(2), ("08:00", "17:00"));
        var order = await NewOrder(api);
        await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/propose", new { date = Tomorrow.AddDays(2).ToString("yyyy-MM-dd"), start = "14:00" });

        api.Factory.Clock.Advance(TimeSpan.FromHours(23));
        Assert.DoesNotContain("14:00", await Hours(api, Tomorrow.AddDays(2)));
        Assert.Equal("Proposed", (await Tracking(api, order)).GetProperty("appointment").GetProperty("status").GetString());

        api.Factory.Clock.Advance(TimeSpan.FromHours(1).Add(TimeSpan.FromMinutes(1)));
        Assert.Contains("14:00", await Hours(api, Tomorrow.AddDays(2)));
        Assert.Equal("Expired", (await Tracking(api, order)).GetProperty("appointment").GetProperty("status").GetString());
        var late = await Track(api, HttpMethod.Post, order.Code, "/response", new { accept = true });
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal("PROPUESTA_VENCIDA", (await Json(late)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task CIT_08_answering_without_a_proposal_or_with_a_wrong_link_fails()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);

        var none = await Track(api, HttpMethod.Post, order.Code, "/response", new { accept = true });
        Assert.Equal(HttpStatusCode.Conflict, none.StatusCode);
        Assert.Equal("SIN_PROPUESTA", (await Json(none)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Track(api, HttpMethod.Post, order.Code, "/response", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Track(api, HttpMethod.Post, "otro", "/response", new { accept = true })).StatusCode);
    }

    // ---- CIT-09 ----

    [Fact]
    public async Task CIT_09_the_customer_cancels_exactly_6_hours_before_and_the_hour_is_freed()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);
        Assert.True((await Tracking(api, order)).GetProperty("canCancel").GetBoolean());
        api.Factory.Clock.Advance(TimeSpan.FromHours(15)); // la cita es en 21 h

        var response = await Track(api, HttpMethod.Delete, order.Code, "/appointment");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("Cancelled", body.GetProperty("appointment").GetProperty("status").GetString());
        Assert.Equal("Cancelled", body.GetProperty("status").GetString());
        Assert.False(body.GetProperty("canCancel").GetBoolean());
    }

    [Fact]
    public async Task CIT_09_with_5_hours_and_59_minutes_it_is_rejected_and_WhatsApp_is_shown()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);
        api.Factory.Clock.Advance(TimeSpan.FromHours(15).Add(TimeSpan.FromMinutes(1)));

        var seen = await Tracking(api, order);
        Assert.False(seen.GetProperty("canCancel").GetBoolean());
        var response = await Track(api, HttpMethod.Delete, order.Code, "/appointment");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await Json(response);
        Assert.Equal("CANCELACION_FUERA_DE_PLAZO", error.GetProperty("code").GetString());
        Assert.True(error.GetProperty("data").TryGetProperty("whatsApp", out _));
        Assert.Equal("Pending", (await Tracking(api, order)).GetProperty("appointment").GetProperty("status").GetString());
    }

    [Fact]
    public async Task CIT_09_a_cancelled_appointment_cannot_be_cancelled_again()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);
        Assert.Equal(HttpStatusCode.OK, (await Track(api, HttpMethod.Delete, order.Code, "/appointment")).StatusCode);

        var again = await Track(api, HttpMethod.Delete, order.Code, "/appointment");

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Track(api, HttpMethod.Delete, "otro", "/appointment")).StatusCode);
    }

    // ---- REP-04 y REP-05 ----

    [Fact]
    public async Task REP_04_the_visit_is_marked_evaluated_with_an_internal_note_that_the_customer_never_sees()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);
        Assert.Equal(HttpStatusCode.Conflict, (await Panel(api, HttpMethod.Post, $"/{order.Id}/evaluate", new { note = "x" })).StatusCode);
        await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/approve");

        var response = await Panel(api, HttpMethod.Post, $"/{order.Id}/evaluate", new { note = "Falla la fuente; hay que cambiarla." });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await Json(response);
        Assert.Equal("Evaluated", detail.GetProperty("status").GetString());
        Assert.Equal("Falla la fuente; hay que cambiarla.", detail.GetProperty("notes")[0].GetProperty("text").GetString());
        var text = await (await Track(api, HttpMethod.Get, order.Code)).Content.ReadAsStringAsync();
        Assert.DoesNotContain("fuente", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("notes", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Evaluated", JsonDocument.Parse(text).RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task REP_04_the_application_never_asks_for_a_repair_price()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);
        await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/approve");

        var detail = await Json(await Panel(api, HttpMethod.Post, $"/{order.Id}/evaluate", new { note = "Todo revisado.", price = 9000, repairPrice = 9000 }));

        Assert.Equal("Evaluated", detail.GetProperty("status").GetString());
        Assert.Equal(1420m, detail.GetProperty("total").GetDecimal()); // solo el cobro de la visita
        Assert.DoesNotContain("price", detail.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task REP_04_notes_can_be_added_at_any_time_and_are_validated()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);

        var first = await Json(await Panel(api, HttpMethod.Post, $"/{order.Id}/notes", new { text = "  Llamé al cliente.  " }));
        Assert.Equal("Llamé al cliente.", first.GetProperty("notes")[0].GetProperty("text").GetString());
        Assert.Equal("Equipo", first.GetProperty("notes")[0].GetProperty("author").GetString());
        foreach (var text in new object?[] { null, " ", new string('x', 1001) })
            Assert.Equal(HttpStatusCode.BadRequest, (await Panel(api, HttpMethod.Post, $"/{order.Id}/notes", new { text })).StatusCode);
    }

    [Fact]
    public async Task REP_05_a_repair_without_a_registered_payment_cannot_be_closed_and_stays_evaluated()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);
        await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/approve");
        await Panel(api, HttpMethod.Post, $"/{order.Id}/evaluate", new { });

        var response = await Panel(api, HttpMethod.Post, $"/{order.Id}/close");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("PAGO_REQUERIDO", (await Json(response)).GetProperty("code").GetString());
        Assert.Equal("Evaluated", (await Json(await Panel(api, HttpMethod.Get, $"/{order.Id}"))).GetProperty("status").GetString());
    }

    [Fact]
    public async Task REP_05_with_the_cash_registered_the_order_closes()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);
        Assert.Equal(HttpStatusCode.Conflict, (await Panel(api, HttpMethod.Post, $"/{order.Id}/payments", new { amount = 1420 })).StatusCode); // aún sin confirmar
        await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/approve");
        await Panel(api, HttpMethod.Post, $"/{order.Id}/evaluate", new { });

        var paid = await Json(await Panel(api, HttpMethod.Post, $"/{order.Id}/payments", new { amount = 1420, method = "Cash" }));
        Assert.Equal(1420m, paid.GetProperty("payments")[0].GetProperty("amount").GetDecimal());
        var closed = await Panel(api, HttpMethod.Post, $"/{order.Id}/close");

        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        Assert.Equal("Closed", (await Json(closed)).GetProperty("status").GetString());
        Assert.Equal("Closed", (await Tracking(api, order)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task REP_05_a_payment_needs_a_valid_amount_and_for_now_only_cash()
    {
        using var api = await CreateOrders();
        var order = await NewOrder(api);
        await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/approve");

        foreach (var body in new object[] { new { }, new { amount = 0 }, new { amount = -5 }, new { amount = 10.555m }, new { amount = 1420, method = "Transfer" }, new { amount = 1420, method = "Card" } })
            Assert.Equal(HttpStatusCode.BadRequest, (await Panel(api, HttpMethod.Post, $"/{order.Id}/payments", body)).StatusCode);
        Assert.Empty((await Json(await Panel(api, HttpMethod.Get, $"/{order.Id}"))).GetProperty("payments").EnumerateArray());
    }

    // ---- panel ----

    [Fact]
    public async Task The_panel_lists_orders_newest_first_with_a_status_filter()
    {
        using var api = await CreateOrders();
        var first = await NewOrder(api, "08:00");
        var second = await NewOrder(api, "11:00", b => b["email"] = "jose@correo.com");
        await Panel(api, HttpMethod.Post, $"/{first.Id}/appointment/approve");

        var all = (await Json(await Panel(api, HttpMethod.Get, ""))).EnumerateArray().ToArray();
        Assert.Equal(["0002", "0001"], all.Select(o => o.GetProperty("number").GetString()));
        Assert.Equal(("Ana Pérez", "Repair", 1420m), (all[0].GetProperty("customer").GetString(), all[0].GetProperty("type").GetString(), all[0].GetProperty("total").GetDecimal()));

        var pending = (await Json(await Panel(api, HttpMethod.Get, "?status=Pending"))).EnumerateArray().ToArray();
        Assert.Equal([second.Id], pending.Select(o => o.GetProperty("id").GetGuid()));
        Assert.Equal(HttpStatusCode.BadRequest, (await Panel(api, HttpMethod.Get, "?status=Nada")).StatusCode);
        // 025 (decisión 7): el vendedor ya entra a la lista, pero solo ve las órdenes de tienda: ninguna de estas reparaciones.
        var salesperson = await Panel(api, HttpMethod.Get, "", role: "Salesperson");
        Assert.Equal(HttpStatusCode.OK, salesperson.StatusCode);
        Assert.Empty((await Json(salesperson)).EnumerateArray());
    }

    [Fact]
    public async Task The_panel_detail_shows_the_customer_the_charge_and_the_photos()
    {
        using var api = await CreateOrders();
        var photo = await UploadPhoto(api.Client);
        var order = await NewOrder(api, change: b => b["photoIds"] = new[] { photo });

        var detail = await Json(await Panel(api, HttpMethod.Get, $"/{order.Id}"));

        Assert.Equal(("0001", "Pending", "Kocom", "KS-100"), (detail.GetProperty("number").GetString(), detail.GetProperty("status").GetString(), detail.GetProperty("brand").GetString(), detail.GetProperty("model").GetString()));
        Assert.Equal(["NoRing", "NoAudio"], detail.GetProperty("symptoms").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(("Ana Pérez", "8095550100", "ana@correo.com"), (detail.GetProperty("customer").GetProperty("name").GetString(), detail.GetProperty("customer").GetProperty("phone").GetString(), detail.GetProperty("customer").GetProperty("email").GetString()));
        Assert.Equal((1000m, 420m, 1420m), (detail.GetProperty("baseFee").GetDecimal(), detail.GetProperty("distanceFee").GetDecimal(), detail.GetProperty("total").GetDecimal()));
        Assert.Equal(1, detail.GetProperty("photoUrls").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await Panel(api, HttpMethod.Get, $"/{Guid.NewGuid()}")).StatusCode);
    }
}
