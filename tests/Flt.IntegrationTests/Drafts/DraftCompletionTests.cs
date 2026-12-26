using System.Net;
using Flt.Domain;
using Flt.Domain.Drafts;
using Flt.Domain.Files;
using Flt.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Drafts;

/// <summary>BOR-04, BOR-05 y BOR-06: el cliente abre su enlace y lo completa; ahí nace la orden con las reglas de siempre.</summary>
public class DraftCompletionTests : DraftTestBase
{
    // --- abrir el enlace -----------------------------------------------------------------------------------

    [Fact]
    public async Task BOR_04_opening_the_link_shows_the_summary_without_personal_data_and_without_the_visit_price()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var brand = await KocomId(api.Client);
        var photo = await UploadBotPhoto(api, key);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(brand, change: b =>
        {
            b["fileIds"] = new[] { photo };
            b["requestedDate"] = Tomorrow.ToString("yyyy-MM-dd");
        }), key);

        var response = await OpenLink(api, draft.Code);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("Repair", body.GetProperty("type").GetString());
        Assert.Equal(Tomorrow.ToString("yyyy-MM-dd"), body.GetProperty("requestedDate").GetString());
        Assert.Equal("Kocom", body.GetProperty("repair").GetProperty("brandName").GetString());
        Assert.Equal("KS-100", body.GetProperty("repair").GetProperty("model").GetString());
        Assert.Equal(new[] { "NoRing", "NoAudio" }, body.GetProperty("repair").GetProperty("symptoms").EnumerateArray().Select(s => s.GetString()!).ToArray());
        Assert.Equal(1, body.GetProperty("repair").GetProperty("photoCount").GetInt32());
        Assert.True(body.TryGetProperty("expiresAt", out _));
        var text = body.GetRawText().ToLowerInvariant();
        foreach (var forbidden in new[] { "fee", "total", "price", "tarifa", "phone", "email", "address", "tokenhash", "conversation", "apikey", Conversation })
            Assert.DoesNotContain(forbidden.ToLowerInvariant(), text);
    }

    [Fact]
    public async Task BOR_04_an_installation_summary_shows_the_equipment_with_its_prices_and_an_electronics_one_the_pickup_point()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, "Videoportero Kocom", 6500m);
        var point = await NewPoint(api, name: "Punto Centro");
        var phone = await NewElectronic(api, "Teléfono X", 18500m);
        var install = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom, 2)]), key);
        var store = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)], "e1"), key);

        var first = await Json(await OpenLink(api, install.Code));
        var second = await Json(await OpenLink(api, store.Code));

        var line = first.GetProperty("lines")[0];
        Assert.Equal(("Videoportero Kocom", 2, 6500m), (line.GetProperty("name").GetString(), line.GetProperty("quantity").GetInt32(), line.GetProperty("unitPrice").GetDecimal()));
        Assert.DoesNotContain("distance", first.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Punto Centro", second.GetProperty("pickupPoint").GetProperty("name").GetString());
        Assert.Equal("Teléfono X", second.GetProperty("lines")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task BOR_06_the_link_is_never_cached_never_sent_as_referer_and_never_indexed()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)]), key);

        foreach (var response in new[] { await OpenLink(api, draft.Code), await OpenLink(api, "inexistente"), await CompleteLink(api, "inexistente", CompleteBody(null)) })
        {
            Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
            Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
            Assert.Contains("noindex", response.Headers.GetValues("X-Robots-Tag").Single());
        }
    }

    [Fact]
    public async Task BOR_06_an_expired_used_revoked_unknown_or_altered_link_gives_the_same_notice_without_content()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 50);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, stock: 50);
        var expired = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "expired"), key);
        var used = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)], "used"), key);
        var revoked = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "revoked"), key);
        var open = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "open"), key, "otra-conversacion");
        Assert.Equal(HttpStatusCode.OK, (await CompleteLink(api, used.Code, CompleteStoreBody())).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await AsAdministrator(api, HttpMethod.Delete, $"/v1/panel/drafts/{revoked.Id}")).StatusCode);
        var altered = open.Code[..^1] + (open.Code[^1] == 'a' ? 'b' : 'a');
        var inMiddle = open.Code[..20] + (open.Code[20] == 'a' ? 'b' : 'a') + open.Code[21..];
        AdvanceClock(api, TimeSpan.FromHours(24)); // vencen el primero y el último

        var notices = new List<(HttpStatusCode Status, string Body)>();
        foreach (var code in new[] { expired.Code, used.Code, revoked.Code, "no-existe", altered, inMiddle, new string('x', 43), new string('x', 500), "%20", open.Code })
        {
            var response = await OpenLink(api, code);
            notices.Add((response.StatusCode, await response.Content.ReadAsStringAsync()));
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{code[..Math.Min(8, code.Length)]}: {notices[^1].Body}");
        }

        Assert.All(notices, n => Assert.Equal(HttpStatusCode.NotFound, n.Status));
        Assert.Single(notices.Select(n => n.Body).Distinct()); // exactamente el mismo aviso, sin nada que distinga un caso de otro
        var notice = await Json(await OpenLink(api, expired.Code));
        Assert.Equal("ENLACE_NO_VALIDO", notice.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(notice.GetProperty("message").GetString()));
        Assert.False(notice.TryGetProperty("data", out var data) && data.ValueKind != System.Text.Json.JsonValueKind.Null);
    }

    [Fact]
    public async Task BOR_06_an_expired_link_cannot_be_completed_and_creates_nothing()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, stock: 3);
        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)]), key);
        AdvanceClock(api, TimeSpan.FromHours(24));

        var response = await CompleteLink(api, draft.Code, CompleteStoreBody());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("ENLACE_NO_VALIDO", await Code(response));
        Assert.Equal(0, await Query(api, db => db.Orders.CountAsync()));
        Assert.Equal(3, await StockOf(api, phone));
    }

    [Fact]
    public async Task BOR_06_opening_the_link_has_a_limit_per_visitor()
    {
        using var api = await CreateDrafts(s => s["RateLimits:DraftLinks:PermitLimit"] = "3");

        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.NotFound, (await OpenLink(api, $"intento-{i}", "198.51.100.20")).StatusCode);
        var blocked = await OpenLink(api, "intento-4", "198.51.100.20");

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal("DEMASIADAS_SOLICITUDES", await Code(blocked));
        Assert.Equal(HttpStatusCode.NotFound, (await OpenLink(api, "intento-5", "198.51.100.21")).StatusCode); // otro visitante
    }

    // --- reparación -----------------------------------------------------------------------------------------

    [Fact]
    public async Task BOR_04_completing_a_repair_under_15_km_creates_a_pending_chatbot_order_with_the_evaluation_charge()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var brand = await KocomId(api.Client);
        var photo = await UploadBotPhoto(api, key);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(brand, change: b => b["fileIds"] = new[] { photo }), key);

        var response = await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("0001", body.GetProperty("number").GetString());
        Assert.Equal("Pending", body.GetProperty("status").GetString());
        Assert.Equal(1420m, body.GetProperty("total").GetDecimal()); // 1000 + 8.4 km × 50, calculado en el servidor
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("trackingCode").GetString()));

        var order = await Query(api, db => db.Orders.AsNoTracking().SingleAsync());
        Assert.Equal((OrderType.Repair, OrderStatus.Pending, OrderChannel.Chatbot), (order.Type, order.Status, order.Channel)); // BOR-05
        Assert.Equal("1", order.TermsVersion);
        Assert.True(order.TermsAcceptedAtUtc > DateTime.MinValue);
        Assert.Equal(draft.Id, order.DraftId);
        var repair = await Query(api, db => db.RepairRequests.AsNoTracking().SingleAsync());
        Assert.Equal(("Kocom", "KS-100", PropertyType.House), (repair.BrandName, repair.Model, repair.PropertyType));
        Assert.Equal("NoRing,NoAudio", repair.Symptoms);
        Assert.Equal(1, await Query(api, db => db.Appointments.CountAsync()));

        // Las fotos del borrador pasan a la orden.
        Assert.Equal(0, await FileCount(api, "OrderDraft", draft.Id));
        Assert.Equal(1, await FileCount(api, "Order", order.Id));
        var stored = await DraftOf(api, draft.Id);
        Assert.Equal((DraftStatus.Completed, order.Id), (stored.Status, stored.OrderId));
    }

    [Fact]
    public async Task BOR_05_the_customer_gets_the_two_emails_of_every_new_order_and_the_link_stops_opening()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client)), key);

        Assert.Equal(HttpStatusCode.OK, (await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api)))).StatusCode);

        Assert.Equal(["ana@correo.com"], await EmailRecipients(api, EmailTemplate.OrderReceived));
        Assert.Equal([ApiFactory_Technician], await EmailRecipients(api, EmailTemplate.NewOrder));
        Assert.Equal(HttpStatusCode.NotFound, (await OpenLink(api, draft.Code)).StatusCode); // BOR-05: deja de abrirse
    }

    private const string ApiFactory_Technician = Flt.IntegrationTests.Support.ApiFactory.TechnicianEmail;

    [Fact]
    public async Task BOR_04_completing_a_repair_over_15_km_creates_no_order_offers_whatsapp_and_keeps_the_draft_open_with_its_photos()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var photo = await UploadBotPhoto(api, key);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["fileIds"] = new[] { photo }), key);
        api.Travel.Meters = 15100;

        var response = await CompleteLink(api, draft.Code, CompleteBody(null));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("FUERA_DE_COBERTURA", body.GetProperty("code").GetString());
        Assert.Equal(15, body.GetProperty("data").GetProperty("coverageKm").GetInt32());
        Assert.Equal(0, await Query(api, db => db.Orders.CountAsync()));
        Assert.Equal(DraftStatus.Open, (await DraftOf(api, draft.Id)).Status);
        Assert.Equal(1, await FileCount(api, "OrderDraft", draft.Id)); // la foto sigue siendo del borrador
        Assert.Equal(HttpStatusCode.OK, (await OpenLink(api, draft.Code)).StatusCode);
    }

    [Fact]
    public async Task BOR_05_without_accepting_the_terms_or_with_bad_data_the_answer_is_400_and_the_draft_stays_open()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var photo = await UploadBotPhoto(api, key);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["fileIds"] = new[] { photo }), key);
        var hold = await HoldTomorrow(api);

        var noTerms = await CompleteLink(api, draft.Code, CompleteBody(hold, b => b["acceptedTerms"] = false));
        var bad = await CompleteLink(api, draft.Code, CompleteBody(hold, b => { b["phone"] = "123"; b["name"] = ""; }));

        Assert.Equal(HttpStatusCode.BadRequest, noTerms.StatusCode);
        Assert.Contains("acceptedTerms", await Fields(noTerms));
        Assert.Equal(["name", "phone"], (await Fields(bad)).Order().ToArray());
        Assert.Equal(0, await Query(api, db => db.Orders.CountAsync()));
        Assert.Equal(DraftStatus.Open, (await DraftOf(api, draft.Id)).Status);
        Assert.Equal(1, await FileCount(api, "OrderDraft", draft.Id));
        Assert.Equal(1, await Query(api, db => db.SlotHolds.CountAsync()));
    }

    [Fact]
    public async Task BOR_05_the_customer_can_try_again_after_fixing_a_mistake_and_the_photos_still_reach_the_order()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var photo = await UploadBotPhoto(api, key);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["fileIds"] = new[] { photo }), key);
        var hold = await HoldTomorrow(api);
        Assert.Equal(HttpStatusCode.BadRequest, (await CompleteLink(api, draft.Code, CompleteBody(hold, b => b["acceptedTerms"] = false))).StatusCode);

        var second = await CompleteLink(api, draft.Code, CompleteBody(hold));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var order = await Query(api, db => db.Orders.AsNoTracking().SingleAsync());
        Assert.Equal(1, await FileCount(api, "Order", order.Id));
    }

    [Fact]
    public async Task BOR_02_the_total_comes_from_the_server_whatever_the_chatbot_wrote_inside_the_items()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, price: 6500m, stock: 5);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([new { productId = intercom, quantity = 2, price = 1, discount = 99 }]), key);

        var response = await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api, [Item(intercom, 2)])));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(13000m, (await Json(response)).GetProperty("total").GetDecimal());
    }

    // --- instalación -----------------------------------------------------------------------------------------

    [Fact]
    public async Task BOR_04_completing_an_installation_creates_the_chatbot_order_takes_the_stock_and_confirms_the_hour()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 5);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom, 2)]), key);

        var response = await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api, [Item(intercom, 2)])));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var order = await Query(api, db => db.Orders.AsNoTracking().SingleAsync());
        Assert.Equal((OrderType.Equipment, OrderChannel.Chatbot, OrderStatus.Pending), (order.Type, order.Channel, order.Status));
        Assert.Equal(13000m, order.Total); // sin tarifa de distancia (EQU-06)
        Assert.Equal(draft.Id, order.DraftId);
        Assert.Equal(3, await StockOf(api, intercom));
        Assert.Equal(1, await Query(api, db => db.Appointments.CountAsync()));
        Assert.Equal(DraftStatus.Completed, (await DraftOf(api, draft.Id)).Status);
    }

    [Fact]
    public async Task BOR_04_an_installation_out_of_the_coverage_creates_nothing_and_keeps_the_stock()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 5);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)]), key);
        api.Travel.Meters = 15100;

        var response = await CompleteLink(api, draft.Code, CompleteBody(null));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("FUERA_DE_COBERTURA", await Code(response));
        Assert.Equal(0, await Query(api, db => db.Orders.CountAsync()));
        Assert.Equal(5, await StockOf(api, intercom));
        Assert.Equal(DraftStatus.Open, (await DraftOf(api, draft.Id)).Status);
    }

    [Fact]
    public async Task BOR_04_an_installation_with_a_taken_hour_creates_nothing_and_offers_other_hours()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 5, installMinutes: 60);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom, 2)]), key);
        var tooShort = await HoldTomorrow(api); // una hora de 60 minutos no alcanza para 2 equipos

        var response = await CompleteLink(api, draft.Code, CompleteBody(tooShort));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("HORA_NO_DISPONIBLE", body.GetProperty("code").GetString());
        Assert.True(body.GetProperty("data").TryGetProperty("days", out _));
        Assert.Equal(0, await Query(api, db => db.Orders.CountAsync()));
        Assert.Equal(5, await StockOf(api, intercom));
        Assert.Equal(DraftStatus.Open, (await DraftOf(api, draft.Id)).Status);
    }

    [Fact]
    public async Task BOR_04_an_installation_whose_stock_ran_out_after_the_draft_is_told_so_and_creates_nothing()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 1);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)]), key);
        await PlaceOrder(api, [Item(intercom)], "08:00"); // otra persona se lleva la última unidad por la web

        var response = await CompleteLink(api, draft.Code, CompleteBody(await HoldFor(api.Client, [Item(intercom)], "11:00")));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("EXISTENCIA_INSUFICIENTE", await Code(response));
        Assert.Equal(1, await Query(api, db => db.Orders.CountAsync()));
        Assert.Equal(DraftStatus.Open, (await DraftOf(api, draft.Id)).Status);
    }

    // --- electrónicos -----------------------------------------------------------------------------------------

    [Fact]
    public async Task BOR_04_completing_electronics_creates_the_chatbot_store_order_with_the_pickup_and_takes_the_stock()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, price: 18500m, stock: 3);
        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone, 2)]), key);

        var response = await CompleteLink(api, draft.Code, CompleteStoreBody("10:00"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(37000m, (await Json(response)).GetProperty("total").GetDecimal());
        var order = await Query(api, db => db.Orders.AsNoTracking().SingleAsync());
        Assert.Equal((OrderType.Store, OrderChannel.Chatbot, point, PickupUtc), (order.Type, order.Channel, order.PickupPointId, order.PickupAtUtc));
        Assert.Equal("1", order.TermsVersion);
        Assert.Equal(1, await StockOf(api, phone));
        Assert.Single(await BookingsOf(api, order.Id));
    }

    [Fact]
    public async Task BOR_04_electronics_whose_last_unit_was_sold_get_the_sold_out_notice_and_no_order()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, stock: 1);
        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)]), key);
        await PlaceStore(api, point, [Item(phone)], "11:00"); // la web vende la última unidad

        var response = await CompleteLink(api, draft.Code, CompleteStoreBody("10:00"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("EXISTENCIA_INSUFICIENTE", await Code(response));
        Assert.Contains("agotado", (await Json(response)).GetProperty("message").GetString());
        Assert.Equal(1, await Query(api, db => db.Orders.CountAsync()));
        Assert.Equal(DraftStatus.Open, (await DraftOf(api, draft.Id)).Status);
    }

    [Fact]
    public async Task BOR_04_electronics_with_a_taken_pickup_hour_creates_no_order_and_the_customer_can_choose_another()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api, capacity: 1);
        var phone = await NewElectronic(api, stock: 5);
        await PlaceStore(api, point, [Item(phone)], "10:00");
        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)]), key);

        var taken = await CompleteLink(api, draft.Code, CompleteStoreBody("10:00"));
        var other = await CompleteLink(api, draft.Code, CompleteStoreBody("11:00"));

        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal("HORA_NO_DISPONIBLE", await Code(taken));
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.Equal(2, await Query(api, db => db.Orders.CountAsync()));
    }

    // --- un segundo envío --------------------------------------------------------------------------------------

    [Fact]
    public async Task BOR_05_a_second_submit_returns_the_same_order_and_creates_nothing_else()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, stock: 5);
        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone, 2)]), key);

        var first = await Json(await CompleteLink(api, draft.Code, CompleteStoreBody("10:00")));
        var second = await CompleteLink(api, draft.Code, CompleteStoreBody("10:00"));
        var third = await CompleteLink(api, draft.Code, CompleteStoreBody("14:00", b => b["name"] = "Otra Persona"));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        foreach (var again in new[] { await Json(second), await Json(third) })
        {
            Assert.Equal(first.GetProperty("orderId").GetGuid(), again.GetProperty("orderId").GetGuid());
            Assert.Equal(first.GetProperty("number").GetString(), again.GetProperty("number").GetString());
            Assert.Equal(first.GetProperty("trackingCode").GetString(), again.GetProperty("trackingCode").GetString());
        }

        Assert.Equal(1, await Query(api, db => db.Orders.CountAsync()));
        Assert.Equal(1, await Query(api, db => db.Customers.CountAsync()));
        Assert.Equal(3, await StockOf(api, phone)); // bajó una sola vez
        Assert.Single(await BookingsOf(api));
        Assert.Equal(2, (await EmailRecipients(api, EmailTemplate.NewOrder)).Length + (await EmailRecipients(api, EmailTemplate.OrderReceived)).Length);
    }

    [Fact]
    public async Task BOR_05_if_the_draft_was_not_marked_after_creating_the_order_the_resend_marks_it_and_returns_that_order()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, stock: 5);
        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)]), key);
        var first = await Json(await CompleteLink(api, draft.Code, CompleteStoreBody("10:00")));
        // Se cayó el proceso justo antes de marcar el borrador: la orden existe y el borrador sigue abierto.
        await Query(api, db => db.OrderDrafts.ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DraftStatus.Open).SetProperty(d => d.OrderId, (Guid?)null).SetProperty(d => d.CompletedAtUtc, (DateTime?)null)));

        var again = await Json(await CompleteLink(api, draft.Code, CompleteStoreBody("10:00")));

        Assert.Equal(first.GetProperty("orderId").GetGuid(), again.GetProperty("orderId").GetGuid());
        Assert.Equal(1, await Query(api, db => db.Orders.CountAsync()));
        Assert.Equal(DraftStatus.Completed, (await DraftOf(api, draft.Id)).Status);
    }

    [Fact]
    public async Task BOR_05_a_draft_gives_a_single_order_even_if_the_database_is_asked_for_two()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, stock: 5);
        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)]), key);
        await CompleteLink(api, draft.Code, CompleteStoreBody("10:00"));

        // La llave única de Orders.DraftId es la última defensa contra una orden doble.
        var existing = await Query(api, db => db.Orders.AsNoTracking().SingleAsync());
        var twin = Order.CreateStore(Guid.NewGuid(), 99, OrderChannel.Chatbot, existing.CustomerId, point, PickupUtc, 1m, PaymentMethod.Cash, "1", "otro-codigo", DateTime.UtcNow);
        twin.AttachToDraft(draft.Id);

        await Assert.ThrowsAsync<DbUpdateException>(() => Query(api, async db =>
        {
            db.Orders.Add(twin);
            return await db.SaveChangesAsync();
        }));
    }

    [Fact]
    public async Task BOR_05_an_order_made_on_the_web_is_never_a_chatbot_order_even_with_the_old_header()
    {
        using var api = await CreateDrafts();
        var hold = await HoldTomorrow(api);

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), hold), forgedChatbotHeader: "n8n");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(OrderChannel.Web, (await Query(api, db => db.Orders.AsNoTracking().SingleAsync())).Channel);
    }

    [Fact]
    public async Task BOR_09_the_draft_is_only_linked_to_its_order_and_holds_no_customer_data()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, stock: 5);
        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)]), key);
        await CompleteLink(api, draft.Code, CompleteStoreBody("10:00", b => { b["name"] = "Ana Pérez Única"; b["email"] = "unica@correo.com"; }));

        var stored = await DraftOf(api, draft.Id);
        var order = await Query(api, db => db.Orders.AsNoTracking().SingleAsync());

        Assert.Equal(order.Id, stored.OrderId);
        Assert.DoesNotContain("Ana", stored.ContentJson);
        var row = string.Join('|', stored.ContentJson, stored.ConversationId, stored.IdempotencyKey, stored.TokenHash);
        Assert.DoesNotContain("unica@correo.com", row);
        Assert.DoesNotContain("8095550100", row);
    }
}
