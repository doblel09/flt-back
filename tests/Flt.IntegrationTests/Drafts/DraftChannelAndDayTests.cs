using System.Net;
using System.Net.Http.Json;
using Flt.Application.Emails;
using Flt.Domain;
using Flt.Emails;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Drafts;

/// <summary>
/// 028.5: BOR-09 (el canal «Chatbot» o «Web» en el panel y en el correo de la orden, nunca en el seguimiento del cliente) y BOR-11 desde el enlace
/// (el día que eligió el chatbot llega al cliente, las horas siguen saliendo con su dirección y apartar una dura 10 minutos).
/// </summary>
public class DraftChannelAndDayTests : DraftTestBase
{
    private static async Task<RenderedEmail> RenderCustomerMail(OrdersApi api)
    {
        using var scope = api.Factory.Services.CreateScope();
        var queued = await scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>().OutgoingEmails.ToListAsync();
        var providers = scope.ServiceProvider.GetServices<IEmailModelProvider>().ToDictionary(p => p.Template);
        var renderer = new BlazorEmailRenderer(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        return await renderer.RenderAsync(await providers[EmailTemplate.OrderReceived].BuildAsync(queued.Single(e => e.Template == EmailTemplate.OrderReceived)));
    }

    // --- BOR-09 --------------------------------------------------------------------------------------

    [Fact]
    public async Task BOR_09_the_panel_list_and_detail_show_the_channel_of_each_order()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client)), key);
        var chatbot = await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api)));
        Assert.Equal(HttpStatusCode.OK, chatbot.StatusCode);
        var chatbotOrder = (await Json(chatbot)).GetProperty("orderId").GetGuid();
        var web = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client, "10:00"), b => b["name"] = "Pedro Web"));
        Assert.Equal(HttpStatusCode.Created, web.StatusCode);
        var webOrder = (await Json(web)).GetProperty("id").GetGuid();

        var list = await Json(await AsAdministrator(api, HttpMethod.Get, "/v1/panel/orders"));

        var channels = list.EnumerateArray().ToDictionary(o => o.GetProperty("id").GetGuid(), o => o.GetProperty("channel").GetString());
        Assert.Equal("Chatbot", channels[chatbotOrder]);
        Assert.Equal("Web", channels[webOrder]);
        Assert.Equal("Chatbot", (await Json(await AsAdministrator(api, HttpMethod.Get, $"/v1/panel/orders/{chatbotOrder}"))).GetProperty("channel").GetString());
        Assert.Equal("Web", (await Json(await AsAdministrator(api, HttpMethod.Get, $"/v1/panel/orders/{webOrder}"))).GetProperty("channel").GetString());
    }

    [Fact]
    public async Task BOR_09_an_electronics_or_equipment_order_from_a_draft_also_shows_the_chatbot_channel()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, stock: 5);
        var intercom = await NewProduct(api, stock: 5);
        var electronics = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)], "e"), key);
        var installation = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "i"), key);
        Assert.Equal(HttpStatusCode.OK, (await CompleteLink(api, electronics.Code, CompleteStoreBody())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await CompleteLink(api, installation.Code, CompleteBody(await HoldTomorrow(api, [Item(intercom)])))).StatusCode);

        var list = await Json(await AsAdministrator(api, HttpMethod.Get, "/v1/panel/orders"));

        Assert.Equal(2, list.GetArrayLength());
        Assert.All(list.EnumerateArray(), o => Assert.Equal("Chatbot", o.GetProperty("channel").GetString()));
    }

    [Fact]
    public async Task BOR_09_the_customer_tracking_does_not_show_the_channel()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client)), key);
        var completed = await Json(await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api))));

        var tracking = await api.Client.GetAsync($"/v1/tracking/{completed.GetProperty("trackingCode").GetString()}");

        Assert.Equal(HttpStatusCode.OK, tracking.StatusCode);
        var text = await tracking.Content.ReadAsStringAsync();
        Assert.DoesNotContain("channel", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Chatbot", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BOR_09_the_order_received_email_has_a_channel_row_saying_Chatbot_for_a_draft_order()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client)), key);
        Assert.Equal(HttpStatusCode.OK, (await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api)))).StatusCode);

        var mail = await RenderCustomerMail(api);

        Assert.Contains("Canal: Chatbot", mail.Text);
        Assert.Contains(">Canal<", mail.Html);
        Assert.Contains(">Chatbot<", mail.Html);
        Assert.DoesNotContain(">Web<", mail.Html);
    }

    [Fact]
    public async Task BOR_09_the_order_received_email_of_a_web_repair_and_a_web_store_order_says_Web()
    {
        using var web = await CreateDrafts();
        await PostRepair(web.Client, Body(await KocomId(web.Client), await HoldId(web.Client)));
        var repair = await RenderCustomerMail(web);

        using var store = await CreateDrafts();
        var point = await NewPoint(store);
        await PostStore(store.Client, StoreBody(point, [Item(await NewElectronic(store))]));
        var shop = await RenderCustomerMail(store);

        foreach (var mail in new[] { repair, shop })
        {
            Assert.Contains("Canal: Web", mail.Text);
            Assert.Contains(">Canal<", mail.Html);
            Assert.Contains(">Web<", mail.Html);
            Assert.DoesNotContain("Chatbot", mail.Text);
        }
    }

    [Fact]
    public async Task BOR_09_the_email_of_an_electronics_draft_order_says_Chatbot_too()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(await NewElectronic(api))]), key);
        Assert.Equal(HttpStatusCode.OK, (await CompleteLink(api, draft.Code, CompleteStoreBody())).StatusCode);

        var mail = await RenderCustomerMail(api);

        Assert.Contains("Canal: Chatbot", mail.Text);
        Assert.Contains(">Chatbot<", mail.Html);
    }

    // --- BOR-11 desde el enlace ----------------------------------------------------------------------

    [Fact]
    public async Task BOR_11_the_link_carries_the_day_of_the_chat_the_hours_come_with_the_real_address_and_choosing_one_holds_it_for_10_minutes()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], change: b => b["requestedDate"] = Tomorrow.ToString("yyyy-MM-dd")), key);

        var summary = await Json(await OpenLink(api, draft.Code));
        var hours = await SlotsOn(api.Client, Tomorrow); // las horas se calculan con la dirección real (viaje incluido)
        var hold = await api.Client.PostAsJsonAsync("/v1/visits/holds", new { latitude = 18.4861, longitude = -69.8312, date = Tomorrow.ToString("yyyy-MM-dd"), start = hours[0], items = new[] { Item(intercom) } });

        Assert.Equal(Tomorrow.ToString("yyyy-MM-dd"), summary.GetProperty("requestedDate").GetString());
        Assert.NotEmpty(hours);
        Assert.Equal(HttpStatusCode.OK, hold.StatusCode);
        var held = await Query(api, db => db.SlotHolds.AsNoTracking().SingleAsync());
        Assert.Equal(TimeSpan.FromMinutes(10), held.ExpiresAtUtc - api.Factory.Clock.UtcNow.UtcDateTime);
    }

    [Fact]
    public async Task BOR_11_a_day_the_chat_offered_can_run_out_of_hours_before_the_customer_opens_the_link_and_the_link_still_opens()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        await Publish(api.Client, Tomorrow, ("08:00", "09:00")); // una sola hora ese día
        var intercom = await NewProduct(api);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], change: b => b["requestedDate"] = Tomorrow.ToString("yyyy-MM-dd")), key);
        // Otro cliente se queda con la única hora.
        Assert.Equal(HttpStatusCode.Created, (await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client)))).StatusCode);

        var summary = await OpenLink(api, draft.Code);
        var slots = await Json(await PostSlots(api.Client));
        var late = await api.Client.PostAsJsonAsync("/v1/visits/holds", new { latitude = 18.4861, longitude = -69.8312, date = Tomorrow.ToString("yyyy-MM-dd"), start = "08:00", items = new[] { Item(intercom) } });

        Assert.Equal(HttpStatusCode.OK, summary.StatusCode); // el aviso «ya no tiene horas» lo muestra la pantalla; el enlace sigue sirviendo
        Assert.Equal(Tomorrow.ToString("yyyy-MM-dd"), (await Json(summary)).GetProperty("requestedDate").GetString());
        Assert.Empty(DaySlots(slots, Tomorrow));
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal("HORA_NO_DISPONIBLE", await ErrorCode(late));
    }

    [Fact]
    public async Task BOR_11_a_draft_without_a_day_opens_without_one_and_creating_or_opening_it_holds_nothing()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(await NewProduct(api))]), key);

        var summary = await Json(await OpenLink(api, draft.Code));

        Assert.Equal(JsonValueKindNull, summary.GetProperty("requestedDate").ValueKind);
        Assert.Null(draft.Body.GetProperty("requestedDate").GetString());
        Assert.Equal(0, await Query(api, db => db.SlotHolds.CountAsync()));
        Assert.Equal(0, await Query(api, db => db.Appointments.CountAsync()));
        Assert.NotEmpty(await SlotsOn(api.Client, Tomorrow)); // el calendario normal sigue igual
    }

    private const System.Text.Json.JsonValueKind JsonValueKindNull = System.Text.Json.JsonValueKind.Null;

    [Fact]
    public async Task BOR_11_an_electronics_draft_with_a_day_gets_the_pickup_hours_of_its_point_from_the_public_route()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(await NewElectronic(api))], change: b => b["requestedDate"] = Tomorrow.ToString("yyyy-MM-dd")), key);

        var summary = await Json(await OpenLink(api, draft.Code));
        var hours = await Json(await api.Client.GetAsync($"/v1/pickup-points/{point}/hours"));

        Assert.Equal(Tomorrow.ToString("yyyy-MM-dd"), summary.GetProperty("requestedDate").GetString());
        Assert.Equal(point, summary.GetProperty("pickupPoint").GetProperty("id").GetGuid());
        var day = hours.GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == Tomorrow.ToString("yyyy-MM-dd"));
        Assert.NotEmpty(day.GetProperty("slots").EnumerateArray());
    }
}
