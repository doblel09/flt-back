using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Drafts;

/// <summary>
/// 028.8: INM-01 a INM-06, INM-08 e INM-09. El chatbot manda el tipo de inmueble en el borrador de reparación o de instalación;
/// el enlace lo devuelve y, al completar, vale lo que mande el cliente. Productos y clientes ficticios.
/// </summary>
public class PropertyTypeTests : DraftTestBase
{
    private static string? PropertyOf(JsonElement opened)
        => opened.TryGetProperty("propertyType", out var value) && value.ValueKind != JsonValueKind.Null ? value.GetString() : null;

    // --- INM-01 e INM-02 -------------------------------------------------------------------------

    [Theory]
    [InlineData("House")]
    [InlineData("Apartment")]
    [InlineData("Building")]
    public async Task INM_01_a_repair_draft_accepts_each_property_type_and_the_link_returns_it(string type)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["propertyType"] = type), key);

        var opened = await Json(await OpenLink(api, draft.Code));

        Assert.Equal(type, PropertyOf(opened));
    }

    [Theory]
    [InlineData("House")]
    [InlineData("Apartment")]
    [InlineData("Building")]
    public async Task INM_01_an_installation_draft_accepts_each_property_type_and_the_link_returns_it(string type)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom, 1)], "i1", b => b["propertyType"] = type), key);

        var opened = await Json(await OpenLink(api, draft.Code));

        Assert.Equal(type, PropertyOf(opened));
    }

    [Theory]
    [InlineData("house")]
    [InlineData("APARTMENT")]
    public async Task INM_01_the_type_is_accepted_without_regard_to_case_and_stored_in_its_canonical_form(string type)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["propertyType"] = type), key);

        var opened = await Json(await OpenLink(api, draft.Code));

        Assert.Equal(type.Equals("house", StringComparison.OrdinalIgnoreCase) ? "House" : "Apartment", PropertyOf(opened));
    }

    [Theory]
    [InlineData("Castle")]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("99")]
    public async Task INM_01_an_invalid_type_answers_400_with_the_field_and_creates_nothing(string type)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);

        var repair = await PostDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["propertyType"] = type), key);
        var installation = await PostDraft(api, "installation", InstallationDraftBody([Item(intercom, 1)], "i1", b => b["propertyType"] = type), key);

        foreach (var response in new[] { repair, installation })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("SOLICITUD_INVALIDA", await ErrorCode(response));
            Assert.Equal(["propertyType"], await FieldsOf(response));
        }

        Assert.Equal(0, await DraftCount(api));
    }

    [Fact]
    public async Task INM_01_an_electronics_draft_rejects_the_type_like_any_other_field_it_does_not_declare()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api);

        var response = await PostDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)], "e1", b => b["propertyType"] = "House"), key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("BORRADOR_CAMPO_NO_PERMITIDO", await ErrorCode(response));
        Assert.Equal(["propertyType"], await FieldsOf(response));
        Assert.Equal(0, await DraftCount(api));
    }

    // --- INM-03 e INM-04 ------------------------------------------------------------------------

    [Fact]
    public async Task INM_03_a_building_draft_with_a_count_returns_both_on_the_link()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => { b["propertyType"] = "Building"; b["apartmentCount"] = 24; }), key);

        var opened = await Json(await OpenLink(api, draft.Code));

        Assert.Equal("Building", PropertyOf(opened));
        Assert.Equal(24, opened.GetProperty("repair").GetProperty("apartmentCount").GetInt32());
    }

    [Fact]
    public async Task INM_04_a_draft_without_a_type_returns_null_and_completes_as_before()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var repair = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client)), key);
        var installation = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom, 1)], "i1"), key);

        var openedRepair = await Json(await OpenLink(api, repair.Code));
        var openedInstallation = await Json(await OpenLink(api, installation.Code));
        var completed = await CompleteLink(api, repair.Code, CompleteBody(await HoldTomorrow(api), b => b["propertyType"] = "Apartment"));

        Assert.True(openedRepair.TryGetProperty("propertyType", out var r));
        Assert.Equal(JsonValueKind.Null, r.ValueKind);
        Assert.True(openedInstallation.TryGetProperty("propertyType", out var i));
        Assert.Equal(JsonValueKind.Null, i.ValueKind);
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        Assert.Equal("Apartment", (await Query(api, db => db.RepairRequests.SingleAsync())).PropertyType.ToString());
    }

    [Fact]
    public async Task INM_04_an_electronics_link_has_no_type()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api);
        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)], "e1"), key);

        var opened = await Json(await OpenLink(api, draft.Code));

        Assert.True(opened.TryGetProperty("propertyType", out var value));
        Assert.Equal(JsonValueKind.Null, value.ValueKind);
    }

    // --- INM-05 ---------------------------------------------------------------------------------

    [Fact]
    public async Task INM_05_the_customer_choice_wins_and_the_count_is_dropped_when_it_is_no_longer_a_building()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => { b["propertyType"] = "Building"; b["apartmentCount"] = 24; }), key);

        var completed = await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api), b => b["propertyType"] = "House"));

        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        var repair = await Query(api, db => db.RepairRequests.SingleAsync());
        Assert.Equal("House", repair.PropertyType.ToString());
        Assert.Null(repair.ApartmentCount);
    }

    [Fact]
    public async Task INM_05_a_house_from_the_chat_can_become_a_building_with_a_count_when_completing()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["propertyType"] = "House"), key);

        var completed = await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api), b => { b["propertyType"] = "Building"; b["apartmentCount"] = 12; }));

        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        var repair = await Query(api, db => db.RepairRequests.SingleAsync());
        Assert.Equal("Building", repair.PropertyType.ToString());
        Assert.Equal(12, repair.ApartmentCount);
    }

    [Fact]
    public async Task INM_05_the_count_with_a_type_other_than_building_when_completing_still_answers_400()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => { b["propertyType"] = "Building"; b["apartmentCount"] = 24; }), key);

        var wrong = await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api), b => { b["propertyType"] = "Apartment"; b["apartmentCount"] = 24; }));

        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(["apartmentCount"], await FieldsOf(wrong));
    }

    [Fact]
    public async Task INM_05_an_installation_draft_completes_with_the_customer_type_whatever_the_chat_sent()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 5);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom, 1)], "i1", b => b["propertyType"] = "Building"), key);

        var completed = await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api, [Item(intercom, 1)]), b => b["propertyType"] = "House"));

        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
    }

    // --- INM-06 ---------------------------------------------------------------------------------

    [Fact]
    public async Task INM_06_the_same_key_with_another_type_returns_the_same_draft_unchanged()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var brand = await KocomId(api.Client);
        var first = await CreateDraft(api, "repair", RepairDraftBody(brand, "k1", b => b["propertyType"] = "House"), key);

        var again = await CreateDraft(api, "repair", RepairDraftBody(brand, "k1", b => b["propertyType"] = "Building"), key);

        Assert.Equal(first.Id, again.Id);
        Assert.Equal(first.Link, again.Link);
        Assert.Equal(1, await DraftCount(api));
        Assert.Equal("House", PropertyOf(await Json(await OpenLink(api, first.Code))));
    }

    [Fact]
    public async Task INM_06_the_same_key_for_an_installation_with_another_type_returns_the_same_draft_unchanged()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var first = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom, 1)], "i1", b => b["propertyType"] = "Apartment"), key);

        var again = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom, 1)], "i1", b => b["propertyType"] = "House"), key);

        Assert.Equal(first.Id, again.Id);
        Assert.Equal("Apartment", PropertyOf(await Json(await OpenLink(api, first.Code))));
    }

    // --- INM-08 ---------------------------------------------------------------------------------

    [Fact]
    public async Task INM_08_the_contract_describes_the_property_type_in_the_repair_and_installation_drafts_and_not_in_electronics()
    {
        using var api = await CreateDrafts();

        var document = JsonDocument.Parse(await (await api.Client.GetAsync("/openapi/bot.json")).Content.ReadAsStringAsync()).RootElement;

        foreach (var route in new[] { "/v1/bot/drafts/repair", "/v1/bot/drafts/installation" })
        {
            var post = document.GetProperty("paths").GetProperty(route).GetProperty("post");
            Assert.Contains("propertyType", post.GetProperty("requestBody").GetRawText());
            var description = post.GetProperty("description").GetString()!;
            Assert.Contains("propertyType", description);
            Assert.Contains("Building", description);
        }

        var electronics = document.GetProperty("paths").GetProperty("/v1/bot/drafts/electronics").GetProperty("post");
        Assert.DoesNotContain("propertyType", electronics.GetRawText());
    }

    // --- INM-09 ---------------------------------------------------------------------------------

    [Fact]
    public async Task INM_09_a_draft_stored_before_the_change_returns_a_null_type_and_completes_as_before()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client)), key);
        // El contenido de un borrador anterior no trae la propiedad: se quita del JSON guardado.
        var legacy = System.Text.Json.Nodes.JsonNode.Parse((await DraftOf(api, draft.Id)).ContentJson)!.AsObject();
        legacy.Remove("propertyType");
        using (var scope = api.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>();
            await db.Database.ExecuteSqlRawAsync("UPDATE \"OrderDrafts\" SET \"ContentJson\" = {0} WHERE \"Id\" = {1}", legacy.ToJsonString(), draft.Id);
        }

        Assert.DoesNotContain("propertyType", (await DraftOf(api, draft.Id)).ContentJson);

        var opened = await Json(await OpenLink(api, draft.Code));
        var completed = await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api), b => b["propertyType"] = "House"));

        Assert.Null(PropertyOf(opened));
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
    }
}
