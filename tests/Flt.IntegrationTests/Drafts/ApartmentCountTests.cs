using System.Net;
using System.Text.Json;
using Flt.Application.Emails;
using Flt.Domain;
using Flt.Emails;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Drafts;

/// <summary>
/// 028.7: CAP-04 (la capacidad llega al chatbot y al contrato), CAP-05 y CAP-06 (la cantidad de apartamentos en la reparación, por la web y por el borrador),
/// CAP-07 (se ve en la orden del panel, en el enlace y en los correos) y CAP-08 (lo anterior no cambia). Productos y clientes ficticios.
/// </summary>
public class ApartmentCountTests : DraftTestBase
{
    private static async Task<(RenderedEmail Customer, RenderedEmail Technician)> RenderMails(OrdersApi api)
    {
        using var scope = api.Factory.Services.CreateScope();
        var queued = await scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>().OutgoingEmails.ToListAsync();
        var providers = scope.ServiceProvider.GetServices<IEmailModelProvider>().ToDictionary(p => p.Template);
        var renderer = new BlazorEmailRenderer(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var customer = await renderer.RenderAsync(await providers[EmailTemplate.OrderReceived].BuildAsync(queued.Single(e => e.Template == EmailTemplate.OrderReceived)));
        var technician = await renderer.RenderAsync(await providers[EmailTemplate.NewOrder].BuildAsync(queued.Single(e => e.Template == EmailTemplate.NewOrder)));
        return (customer, technician);
    }

    private static async Task<JsonElement> PanelDetail(OrdersApi api, Guid orderId)
    {
        var response = await AsAdministrator(api, HttpMethod.Get, $"/v1/panel/orders/{orderId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    private static async Task<Guid> NewCentral(OrdersApi api, string name, object? capacity, string category = "AudioIntercom")
    {
        var response = await AsAdministrator(api, HttpMethod.Post, "/v1/panel/products", new Dictionary<string, object?>
        {
            ["area"] = "Intercom", ["name"] = name, ["model"] = "C-1", ["category"] = category, ["price"] = 9000m, ["stock"] = 3, ["installMinutes"] = 90,
            ["isActive"] = true, ["propertyTypes"] = Array.Empty<string>(), ["photoIds"] = Array.Empty<Guid>(), ["apartmentCapacity"] = capacity,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("id").GetGuid();
    }

    // --- CAP-04: el chatbot recibe la capacidad -----------------------------------------------------

    [Fact]
    public async Task CAP_04_the_bot_catalog_has_the_capacity_only_on_the_products_that_have_it()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        await NewCentral(api, "Central de 40", 40);
        await NewCentral(api, "Teléfono de pasillo", null);
        await NewElectronic(api, "Teléfono nuevo");

        var list = await Json(await Bot(api, HttpMethod.Get, "/v1/bot/catalog", key));

        var byName = list.EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!);
        Assert.Equal(40, byName["Central de 40"].GetProperty("apartmentCapacity").GetInt32());
        Assert.False(byName["Teléfono de pasillo"].TryGetProperty("apartmentCapacity", out _));
        Assert.False(byName["Teléfono nuevo"].TryGetProperty("apartmentCapacity", out _));
    }

    [Fact]
    public async Task CAP_04_the_contract_describes_the_capacity_of_the_catalog_and_the_count_of_the_repair_draft()
    {
        using var api = await CreateDrafts();

        var document = JsonDocument.Parse(await (await api.Client.GetAsync("/openapi/bot.json")).Content.ReadAsStringAsync()).RootElement;

        var text = document.GetRawText();
        Assert.Contains("apartmentCapacity", text);
        var catalog = document.GetProperty("paths").GetProperty("/v1/bot/catalog").GetProperty("get");
        Assert.Contains("apartmentCapacity", catalog.GetRawText());
        Assert.Contains("solo viene en las centrales", catalog.GetProperty("description").GetString());
        var repair = document.GetProperty("paths").GetProperty("/v1/bot/drafts/repair").GetProperty("post");
        Assert.Contains("apartmentCount", repair.GetProperty("requestBody").GetRawText());
        Assert.Contains("apartmentCount", repair.GetProperty("description").GetString());
    }

    // --- CAP-05 y CAP-06: la solicitud web ---------------------------------------------------------

    [Theory]
    [InlineData(1)]
    [InlineData(24)]
    [InlineData(999)]
    public async Task CAP_05_a_building_repair_from_the_web_keeps_the_count_and_shows_it_in_the_panel(int count)
    {
        using var api = await CreateDrafts();

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => { b["propertyType"] = "Building"; b["apartmentCount"] = count; }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(count, (await Query(api, db => db.RepairRequests.SingleAsync())).ApartmentCount);
        var detail = await PanelDetail(api, (await Json(response)).GetProperty("id").GetGuid());
        Assert.Equal(count, detail.GetProperty("apartmentCount").GetInt32());
    }

    [Fact]
    public async Task CAP_06_a_building_repair_without_a_count_is_created_anyway()
    {
        using var api = await CreateDrafts();

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => b["propertyType"] = "Building"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null((await Query(api, db => db.RepairRequests.SingleAsync())).ApartmentCount);
        var detail = await PanelDetail(api, (await Json(response)).GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("apartmentCount").ValueKind);
        Assert.Equal("Building", detail.GetProperty("propertyType").GetString());
    }

    [Theory]
    [InlineData("House")]
    [InlineData("Apartment")]
    public async Task CAP_05_a_house_or_an_apartment_with_a_count_answers_400_and_creates_nothing(string propertyType)
    {
        using var api = await CreateDrafts();

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => { b["propertyType"] = propertyType; b["apartmentCount"] = 10; }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["apartmentCount"], await Fields(response));
        Assert.Equal(0, await Query(api, db => db.Orders.CountAsync()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    [InlineData(1000)]
    [InlineData(9999)]
    public async Task CAP_05_a_building_with_zero_negative_or_above_999_answers_400(int count)
    {
        using var api = await CreateDrafts();

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => { b["propertyType"] = "Building"; b["apartmentCount"] = count; }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["apartmentCount"], await Fields(response));
        Assert.Equal(0, await Query(api, db => db.Orders.CountAsync()));
    }

    [Fact]
    public async Task CAP_08_an_ordinary_repair_keeps_working_and_has_no_count()
    {
        using var api = await CreateDrafts();

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null((await Query(api, db => db.RepairRequests.SingleAsync())).ApartmentCount);
        var (customer, technician) = await RenderMails(api);
        Assert.DoesNotContain("Apartamentos del edificio", customer.Html + customer.Text + technician.Html + technician.Text);
    }

    // --- CAP-07: los correos ------------------------------------------------------------------------

    [Fact]
    public async Task CAP_07_both_order_emails_show_the_apartments_only_when_there_is_a_count()
    {
        using var api = await CreateDrafts();
        await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => { b["propertyType"] = "Building"; b["apartmentCount"] = 24; }));

        var (customer, technician) = await RenderMails(api);

        foreach (var mail in new[] { customer, technician })
        {
            Assert.Contains("Apartamentos del edificio", mail.Html);
            Assert.Contains("Apartamentos del edificio: 24", mail.Text);
        }
    }

    [Fact]
    public async Task CAP_07_a_building_order_without_a_count_has_no_apartments_row_in_the_emails()
    {
        using var api = await CreateDrafts();
        await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => b["propertyType"] = "Building"));

        var (customer, technician) = await RenderMails(api);

        Assert.DoesNotContain("Apartamentos del edificio", customer.Html + customer.Text + technician.Html + technician.Text);
    }

    // --- CAP-05, CAP-06 y CAP-07: el borrador del chatbot -----------------------------------------

    [Fact]
    public async Task CAP_05_the_chatbot_draft_keeps_the_count_the_link_shows_it_and_completing_it_passes_it_to_the_order()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["apartmentCount"] = 24), key);

        var opened = await Json(await OpenLink(api, draft.Code));
        var completed = await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api), b => { b["propertyType"] = "Building"; b["apartmentCount"] = 24; }));

        Assert.Equal(24, opened.GetProperty("repair").GetProperty("apartmentCount").GetInt32());
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        var detail = await PanelDetail(api, (await Json(completed)).GetProperty("orderId").GetGuid());
        Assert.Equal(24, detail.GetProperty("apartmentCount").GetInt32());
        Assert.Equal("Chatbot", detail.GetProperty("channel").GetString());
        var (customer, _) = await RenderMails(api);
        Assert.Contains("Apartamentos del edificio: 24", customer.Text);
    }

    [Fact]
    public async Task CAP_07_the_customer_can_change_the_count_the_chat_sent_when_completing()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["apartmentCount"] = 24), key);

        var completed = await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api), b => { b["propertyType"] = "Building"; b["apartmentCount"] = 30; }));

        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        Assert.Equal(30, (await Query(api, db => db.RepairRequests.SingleAsync())).ApartmentCount);
    }

    [Fact]
    public async Task CAP_06_the_customer_can_leave_the_count_empty_when_completing_and_the_order_is_created()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["apartmentCount"] = 24), key);

        var completed = await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api), b => b["propertyType"] = "Building"));

        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        Assert.Null((await Query(api, db => db.RepairRequests.SingleAsync())).ApartmentCount);
    }

    [Fact]
    public async Task CAP_05_completing_a_house_with_a_count_answers_400_and_the_link_stays_usable()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["apartmentCount"] = 24), key);

        var wrong = await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api), b => b["apartmentCount"] = 24));
        var right = await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api, start: "10:00")));

        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(["apartmentCount"], await FieldsOf(wrong));
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Null((await Query(api, db => db.RepairRequests.SingleAsync())).ApartmentCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1000)]
    [InlineData(9999)]
    public async Task CAP_05_a_draft_with_a_count_below_1_or_above_999_answers_400_and_is_not_created(int count)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);

        var response = await PostDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["apartmentCount"] = count), key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["apartmentCount"], await FieldsOf(response));
        Assert.Equal(0, await DraftCount(api));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(999)]
    public async Task CAP_05_a_draft_accepts_the_limits_1_and_999(int count)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);

        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["apartmentCount"] = count), key);

        Assert.Equal(count, (await Json(await OpenLink(api, draft.Code))).GetProperty("repair").GetProperty("apartmentCount").GetInt32());
    }

    [Fact]
    public async Task CAP_06_a_draft_without_a_count_shows_no_count_on_the_link_and_installation_drafts_do_not_take_one()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var repair = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client)), key);

        var opened = await Json(await OpenLink(api, repair.Code));
        var installation = await PostDraft(api, "installation", InstallationDraftBody([Item(intercom, 1)], "i1", b => b["apartmentCount"] = 10), key);

        Assert.Equal(JsonValueKind.Null, opened.GetProperty("repair").GetProperty("apartmentCount").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, installation.StatusCode);
        Assert.Equal("BORRADOR_CAMPO_NO_PERMITIDO", await ErrorCode(installation));
    }
}
