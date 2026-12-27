using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Drafts;

/// <summary>
/// 028.5, lo que el chatbot lee: catálogo, puntos de recogida y días disponibles (BOR-10, BOR-11). Son rutas de lectura: piden la clave pero no
/// una conversación, no aparten nada y nunca traen datos de clientes, órdenes ni citas de otros (BOR-07). Hoy es martes 10 de marzo, 11:00.
/// </summary>
public class BotLookupTests : DraftTestBase
{
    private static Task<HttpResponseMessage> Get(OrdersApi api, string url, string? key, string? conversation = null) => Bot(api, HttpMethod.Get, url, key, null, conversation);

    private static async Task<Guid> NewUsedElectronic(OrdersApi api, string name, decimal price = 9000m, int stock = 2, string condition = "Pantalla con un rayón leve")
    {
        var response = await AsAdministrator(api, HttpMethod.Post, "/v1/panel/products", new Dictionary<string, object?>
        {
            ["area"] = "Electronics", ["name"] = name, ["model"] = "U-2", ["category"] = "Mobile", ["price"] = price, ["stock"] = stock, ["installMinutes"] = 0,
            ["usage"] = "Used", ["condition"] = condition, ["isActive"] = true, ["propertyTypes"] = Array.Empty<string>(), ["photoIds"] = Array.Empty<Guid>(),
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("id").GetGuid();
    }

    private static async Task SetWarranties(OrdersApi api)
    {
        var response = await AsAdministrator(api, HttpMethod.Put, "/v1/panel/warranties", new
        {
            warranties = new object[]
            {
                new { type = "NewEquipment", days = 90, coverage = "defectos de fábrica", exclusions = (string?)null },
                new { type = "Electronics", days = 30, usedDays = 15, coverage = "fallas de fábrica", exclusions = (string?)null },
            },
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static JsonElement ByName(JsonElement list, string name) => list.EnumerateArray().Single(p => p.GetProperty("name").GetString() == name);

    private static string[] NamesOf(JsonElement list) => list.EnumerateArray().Select(p => p.GetProperty("name").GetString()!).Order().ToArray();

    // --- catálogo ------------------------------------------------------------------------------------

    [Fact]
    public async Task BOR_10_the_chatbot_catalog_lists_only_active_products_with_stock_from_both_areas_with_price_warranty_state_and_link()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        await SetWarranties(api);
        var intercom = await NewProduct(api, "Videoportero Kocom", 6500m, stock: 4);
        var phone = await NewElectronic(api, "Teléfono nuevo", 18500m, stock: 3);
        var used = await NewUsedElectronic(api, "Teléfono usado");
        await NewProduct(api, "Equipo inactivo", active: false);
        await NewProduct(api, "Equipo agotado", stock: 0);
        await NewElectronic(api, "Electrónico inactivo", active: false);
        await NewElectronic(api, "Electrónico agotado", stock: 0);

        var response = await Get(api, "/v1/bot/catalog", key);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = await Json(response);
        Assert.Equal(["Teléfono nuevo", "Teléfono usado", "Videoportero Kocom"], NamesOf(list));

        var video = ByName(list, "Videoportero Kocom");
        Assert.Equal(intercom, video.GetProperty("id").GetGuid()); // el id que el chatbot manda en el borrador
        Assert.Equal(("Intercom", "New", 6500m), (video.GetProperty("area").GetString(), video.GetProperty("usage").GetString(), video.GetProperty("price").GetDecimal()));
        Assert.Equal("Garantía", video.GetProperty("warrantyLabel").GetString());
        Assert.Equal("90 días de garantía. Cubre defectos de fábrica.", video.GetProperty("warranty").GetString());
        Assert.Equal($"https://www.flt.example/equipos/{intercom}", video.GetProperty("url").GetString());

        var newPhone = ByName(list, "Teléfono nuevo");
        Assert.Equal(phone, newPhone.GetProperty("id").GetGuid());
        Assert.Equal(("Electronics", "New"), (newPhone.GetProperty("area").GetString(), newPhone.GetProperty("usage").GetString()));
        Assert.Equal("30 días de garantía. Cubre fallas de fábrica.", newPhone.GetProperty("warranty").GetString());
        Assert.Equal($"https://www.flt.example/electronicos/{phone}", newPhone.GetProperty("url").GetString());

        var usedPhone = ByName(list, "Teléfono usado");
        Assert.Equal(used, usedPhone.GetProperty("id").GetGuid());
        Assert.Equal("Used", usedPhone.GetProperty("usage").GetString());
        Assert.Equal("Pantalla con un rayón leve", usedPhone.GetProperty("condition").GetString());
        Assert.Equal("15 días de garantía. Cubre fallas de fábrica.", usedPhone.GetProperty("warranty").GetString());
    }

    [Fact]
    public async Task BOR_10_the_catalog_has_no_exact_stock_no_distance_fee_and_does_not_offer_an_equipment_the_installation_draft_would_reject()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        await NewProduct(api, "Con instalación", stock: 7, installMinutes: 60);
        await NewProduct(api, "Sin minutos de instalación", installMinutes: 0);

        var text = await (await Get(api, "/v1/bot/catalog", key)).Content.ReadAsStringAsync();
        var list = JsonDocument.Parse(text).RootElement;

        Assert.Equal(["Con instalación"], NamesOf(list));
        foreach (var forbidden in new[] { "stock", "distance", "travel", "perKm", "baseFee", "\"available\"", "quantity" })
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BOR_10_the_catalog_filters_by_area_and_by_text_and_an_unknown_area_is_a_400_with_the_field()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        await NewProduct(api, "Videoportero Kocom");
        await NewProduct(api, "Control de acceso", category: "AccessControl");
        await NewElectronic(api, "Teléfono nuevo");

        Assert.Equal(["Control de acceso", "Videoportero Kocom"], NamesOf(await Json(await Get(api, "/v1/bot/catalog?area=intercom", key))));
        Assert.Equal(["Teléfono nuevo"], NamesOf(await Json(await Get(api, "/v1/bot/catalog?area=Electronics", key))));
        Assert.Equal(["Videoportero Kocom"], NamesOf(await Json(await Get(api, "/v1/bot/catalog?q=portero", key))));
        Assert.Empty((await Json(await Get(api, "/v1/bot/catalog?q=no-existe", key))).EnumerateArray());

        foreach (var area in new[] { "repair", "1", "todo" })
        {
            var bad = await Get(api, $"/v1/bot/catalog?area={area}", key);
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Equal("SOLICITUD_INVALIDA", await ErrorCode(bad));
            Assert.Contains("area", await FieldsOf(bad));
        }
    }

    [Fact]
    public async Task BOR_10_a_product_taken_from_the_catalog_is_accepted_by_the_draft()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        await NewProduct(api, "Videoportero Kocom", stock: 3);
        var id = ByName(await Json(await Get(api, "/v1/bot/catalog?area=intercom", key)), "Videoportero Kocom").GetProperty("id").GetGuid();

        var draft = await PostDraft(api, "installation", InstallationDraftBody([Item(id, 2)]), key);

        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);
    }

    // --- puntos de recogida --------------------------------------------------------------------------

    [Fact]
    public async Task BOR_10_the_chatbot_pickup_points_are_the_public_ones_without_private_data()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var active = await NewPoint(api, name: "Punto con horas");
        await NewPoint(api, name: "Punto inactivo", active: false);

        var response = await Get(api, "/v1/bot/pickup-points", key);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = await Json(response);
        var point = Assert.Single(list.EnumerateArray());
        Assert.Equal(active, point.GetProperty("id").GetGuid());
        Assert.Equal("Punto con horas", point.GetProperty("name").GetString());
        Assert.Equal("Calle Ficticia 123, Santo Domingo Este", point.GetProperty("address").GetString());
        Assert.Equal(18.4861, point.GetProperty("latitude").GetDouble());
        var text = list.GetRawText();
        foreach (var forbidden in new[] { "hourlyCapacity", "capacity", "isActive", "bookings" })
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
    }

    // --- días disponibles (BOR-11) -------------------------------------------------------------------

    [Fact]
    public async Task BOR_11_the_intercom_days_are_the_next_14_with_published_hours_and_never_the_hours_themselves()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        await Publish(api.Client, Today.AddDays(3), ("09:00", "12:00"), ("14:00", "16:00"));
        await Publish(api.Client, Today, ("08:00", "10:00")); // hoy ya son las 11:00: ese bloque pasó

        var response = await Get(api, "/v1/bot/available-days?area=intercom", key);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("Intercom", body.GetProperty("area").GetString());
        Assert.Equal([Tomorrow.ToString("yyyy-MM-dd"), Today.AddDays(3).ToString("yyyy-MM-dd")], body.GetProperty("days").EnumerateArray().Select(d => d.GetProperty("date").GetString()!).ToArray());
        Assert.Equal(["miércoles 11 de marzo", "viernes 13 de marzo"], body.GetProperty("days").EnumerateArray().Select(d => d.GetProperty("label").GetString()!).ToArray());
        var text = body.GetRawText();
        foreach (var hour in new[] { "08:00", "09:00", "12:00", "14:00", "slots", "start", "end", "hours" })
            Assert.DoesNotContain(hour, text);
    }

    [Fact]
    public async Task BOR_11_without_published_hours_the_days_list_is_empty_and_a_closed_day_is_not_offered()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        await Publish(api.Client, Tomorrow); // cerrado

        var body = await Json(await Get(api, "/v1/bot/available-days?area=intercom", key));

        Assert.Empty(body.GetProperty("days").EnumerateArray());
    }

    [Fact]
    public async Task BOR_11_the_electronics_days_come_from_the_chosen_point_only_and_a_full_day_is_not_offered()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var withHours = await NewPoint(api, capacity: 1, name: "Con horas");
        var other = await NewPoint(api, publish: false, name: "Sin horas");
        var phone = await NewElectronic(api, stock: 5);
        Assert.Equal(HttpStatusCode.OK, (await AsSalesperson(api, HttpMethod.Put, $"/v1/panel/pickup-points/{withHours}/availability",
            new { date = Tomorrow.ToString("yyyy-MM-dd"), blocks = new[] { new { start = "10:00", end = "11:00" } } })).StatusCode); // una sola hora

        var first = await Json(await Get(api, $"/v1/bot/available-days?area=electronics&pickupPointId={withHours}", key));
        var none = await Json(await Get(api, $"/v1/bot/available-days?area=electronics&pickupPointId={other}", key));
        await PlaceStore(api, withHours, [Item(phone)], "10:00"); // otro cliente toma la única hora
        var full = await Json(await Get(api, $"/v1/bot/available-days?area=electronics&pickupPointId={withHours}", key));

        Assert.Equal([Tomorrow.ToString("yyyy-MM-dd")], first.GetProperty("days").EnumerateArray().Select(d => d.GetProperty("date").GetString()!).ToArray());
        Assert.Equal(withHours, first.GetProperty("pickupPointId").GetGuid());
        Assert.Empty(none.GetProperty("days").EnumerateArray());
        Assert.Empty(full.GetProperty("days").EnumerateArray());
        Assert.DoesNotContain("10:00", first.GetRawText());
    }

    [Theory]
    [InlineData("", "SOLICITUD_INVALIDA", "area")]
    [InlineData("?area=repair", "SOLICITUD_INVALIDA", "area")]
    [InlineData("?area=1", "SOLICITUD_INVALIDA", "area")]
    [InlineData("?area=electronics", "PUNTO_INVALIDO", "pickupPointId")]
    [InlineData("?area=electronics&pickupPointId=no-es-guid", "PUNTO_INVALIDO", "pickupPointId")]
    [InlineData("?area=intercom&pickupPointId=aaaaaaaa-0000-0000-0000-000000000009", "PUNTO_INVALIDO", "pickupPointId")]
    [InlineData("?area=electronics&pickupPointId=aaaaaaaa-0000-0000-0000-000000000009", "PUNTO_NO_ENCONTRADO", "pickupPointId")]
    public async Task BOR_11_a_wrong_area_or_point_is_a_400_with_a_fixed_code_and_the_field(string query, string code, string field)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);

        var response = await Get(api, $"/v1/bot/available-days{query}", key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, await ErrorCode(response));
        Assert.Contains(field, await FieldsOf(response));
        Assert.False(string.IsNullOrWhiteSpace((await Json(response)).GetProperty("message").GetString()));
    }

    [Fact]
    public async Task BOR_11_an_inactive_point_is_not_found_for_the_chatbot()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var inactive = await NewPoint(api, active: false);

        var response = await Get(api, $"/v1/bot/available-days?area=electronics&pickupPointId={inactive}", key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("PUNTO_NO_ENCONTRADO", await ErrorCode(response));
    }

    [Fact]
    public async Task BOR_11_a_day_from_the_list_is_accepted_by_the_draft_and_the_draft_still_holds_nothing()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api);
        var day = (await Json(await Get(api, "/v1/bot/available-days?area=intercom", key))).GetProperty("days")[0].GetProperty("date").GetString()!;
        var pointDay = (await Json(await Get(api, $"/v1/bot/available-days?area=electronics&pickupPointId={point}", key))).GetProperty("days")[0].GetProperty("date").GetString()!;

        var installation = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "a", b => b["requestedDate"] = day), key);
        var electronics = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)], "b", b => b["requestedDate"] = pointDay), key);

        Assert.Equal(day, installation.Body.GetProperty("requestedDate").GetString());
        Assert.Equal(pointDay, electronics.Body.GetProperty("requestedDate").GetString());
        Assert.Equal(0, await Query(api, db => db.SlotHolds.CountAsync()));
        Assert.Empty(await BookingsOf(api));
    }

    // --- seguridad (BOR-07) y límites ----------------------------------------------------------------

    [Theory]
    [InlineData("/v1/bot/catalog")]
    [InlineData("/v1/bot/pickup-points")]
    [InlineData("/v1/bot/available-days?area=intercom")]
    public async Task BOR_07_the_read_routes_need_the_chatbot_key_and_no_other_credential_opens_them(string url)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        await NewPoint(api);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Get(api, url, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get(api, url, "flt_bot_inventada")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.Client.SendAsync(Request(HttpMethod.Get, url, "Administrator"))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Get(api, url, key)).StatusCode); // sin X-Conversation-Id: solo leen
        Assert.Equal(HttpStatusCode.OK, (await Get(api, url, key, "conversacion-lectura")).StatusCode);
    }

    [Fact]
    public async Task BOR_07_the_read_routes_never_return_customer_data_orders_or_appointments_of_others()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, "Teléfono ficticio", stock: 5);
        await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => { b["name"] = "Clienta Secreta Única"; b["email"] = "secreta@correo.com"; b["phone"] = "809 555 7777"; b["address"] = "Calle Secreta 99"; }));
        await PlaceStore(api, point, [Item(phone)], "11:00", b => b["name"] = "Otro Cliente Único");

        foreach (var url in new[] { "/v1/bot/catalog", "/v1/bot/pickup-points", "/v1/bot/available-days?area=intercom", $"/v1/bot/available-days?area=electronics&pickupPointId={point}" })
        {
            var text = await (await Get(api, url, key)).Content.ReadAsStringAsync();
            foreach (var secret in new[] { "Secreta", "secreta@", "7777", "Calle Secreta", "Otro Cliente", "trackingCode", "customer", "appointment" })
                Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task BOR_07_reading_never_holds_an_hour_nor_changes_stock_nor_creates_anything()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var intercom = await NewProduct(api, stock: 5);

        foreach (var url in new[] { "/v1/bot/catalog", "/v1/bot/pickup-points", "/v1/bot/available-days?area=intercom", $"/v1/bot/available-days?area=electronics&pickupPointId={point}" })
            Assert.Equal(HttpStatusCode.OK, (await Get(api, url, key)).StatusCode);

        Assert.Equal(5, await StockOf(api, intercom));
        Assert.Equal(0, await Query(api, db => db.SlotHolds.CountAsync()));
        Assert.Equal(0, await Query(api, db => db.Appointments.CountAsync()));
        Assert.Empty(await BookingsOf(api));
        Assert.Equal((0, 0, 0, 0), await Counts(api));
    }

    [Fact]
    public async Task LIM_01_the_read_routes_count_in_the_chatbot_limit_per_key_and_conversation()
    {
        using var api = await CreateDrafts(s => s["RateLimits:Chatbot:PermitLimit"] = "2");
        var key = await NewKey(api);

        Assert.Equal(HttpStatusCode.OK, (await Get(api, "/v1/bot/catalog", key, "conv-a")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Get(api, "/v1/bot/pickup-points", key, "conv-a")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Get(api, "/v1/bot/available-days?area=intercom", key, "conv-a")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Get(api, "/v1/bot/catalog", key, "conv-b")).StatusCode);
    }

    [Fact]
    public async Task BOR_10_the_public_site_catalog_and_the_pickup_list_keep_working_without_the_key()
    {
        using var api = await CreateDrafts();
        await NewProduct(api);
        await NewPoint(api);

        Assert.Equal(HttpStatusCode.OK, (await api.Client.GetAsync("/v1/products")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.Client.GetAsync("/v1/pickup-points")).StatusCode);
    }
}
