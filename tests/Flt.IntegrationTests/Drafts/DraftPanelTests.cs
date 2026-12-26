using System.Net;
using Flt.Domain.Drafts;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Drafts;

/// <summary>BOR-12 y BOR-06: el administrador ve y anula los borradores del chatbot.</summary>
public class DraftPanelTests : DraftTestBase
{
    private static Task<HttpResponseMessage> As(OrdersApi api, string? role, HttpMethod method, string url)
        => api.Client.SendAsync(Request(method, url, role));

    [Fact]
    public async Task BOR_12_the_administrator_lists_the_open_drafts_without_personal_data_the_link_or_the_full_conversation()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, "Videoportero Kocom");
        var brand = await KocomId(api.Client);
        var install = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom, 2)], "i1", b => b["requestedDate"] = Tomorrow.ToString("yyyy-MM-dd")), key);
        var repair = await CreateDraft(api, "repair", RepairDraftBody(brand, "r1"), key);

        var response = await AsAdministrator(api, HttpMethod.Get, "/v1/panel/drafts");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = (await Json(response)).EnumerateArray().ToArray();
        Assert.Equal(2, list.Length);
        var row = list.Single(d => d.GetProperty("id").GetGuid() == install.Id);
        Assert.Equal(("Installation", "Open"), (row.GetProperty("type").GetString(), row.GetProperty("status").GetString()));
        Assert.Contains("2 × Videoportero Kocom", row.GetProperty("summary").GetString());
        // Solo la referencia de la conversación (no su identificador), abreviada.
        Assert.Matches("^[A-Za-z0-9_-]{8}…$", row.GetProperty("conversation").GetString());
        Assert.DoesNotContain("conversa", row.GetProperty("conversation").GetString());
        Assert.Equal(api.Factory.Clock.UtcNow.UtcDateTime.AddHours(24), row.GetProperty("expiresAt").GetDateTime().ToUniversalTime());
        Assert.Equal(Tomorrow.ToString("yyyy-MM-dd"), row.GetProperty("requestedDate").GetString());
        Assert.Contains("Reparación: Kocom KS-100", list.Single(d => d.GetProperty("id").GetGuid() == repair.Id).GetProperty("summary").GetString());

        var text = (await response.Content.ReadAsStringAsync()).ToLowerInvariant();
        foreach (var forbidden in new[] { install.Code.ToLowerInvariant(), repair.Code.ToLowerInvariant(), "completar", "tokenhash", "contentjson", Conversation.ToLowerInvariant(), "idempotency", "phone", "email" })
            Assert.DoesNotContain(forbidden, text);
    }

    [Fact]
    public async Task BOR_12_the_list_also_shows_expired_and_revoked_drafts_until_they_are_purged_and_never_the_completed_ones()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 50);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, stock: 50);
        var expired = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "a"), key);
        var revoked = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "b"), key);
        var done = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)], "c"), key);
        await AsAdministrator(api, HttpMethod.Delete, $"/v1/panel/drafts/{revoked.Id}");
        await CompleteLink(api, done.Code, CompleteStoreBody());
        AdvanceClock(api, TimeSpan.FromHours(25));
        var fresh = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "d"), key);

        var list = (await Json(await AsAdministrator(api, HttpMethod.Get, "/v1/panel/drafts"))).EnumerateArray().ToDictionary(d => d.GetProperty("id").GetGuid(), d => d.GetProperty("status").GetString());

        Assert.Equal("Open", list[fresh.Id]);
        Assert.Equal("Expired", list[expired.Id]); // vencido aunque la tarea de fondo todavía no lo marcó
        Assert.Equal("Revoked", list[revoked.Id]);
        Assert.DoesNotContain(done.Id, list.Keys);

        AdvanceClock(api, TimeSpan.FromDays(5));
        await Purge(api);
        var after = (await Json(await AsAdministrator(api, HttpMethod.Get, "/v1/panel/drafts"))).EnumerateArray().Select(d => d.GetProperty("id").GetGuid()).ToArray();
        Assert.DoesNotContain(expired.Id, after);
    }

    [Fact]
    public async Task BOR_12_an_empty_list_is_an_empty_array()
    {
        using var api = await CreateDrafts();

        var response = await AsAdministrator(api, HttpMethod.Get, "/v1/panel/drafts");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, (await Json(response)).GetArrayLength());
    }

    [Fact]
    public async Task BOR_12_revoking_a_draft_kills_its_link_with_the_same_notice_as_an_expired_one_and_it_cannot_be_completed()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, stock: 5);
        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)]), key);
        Assert.Equal(HttpStatusCode.OK, (await OpenLink(api, draft.Code)).StatusCode);

        var revoke = await AsAdministrator(api, HttpMethod.Delete, $"/v1/panel/drafts/{draft.Id}");

        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        var opened = await OpenLink(api, draft.Code);
        Assert.Equal(HttpStatusCode.NotFound, opened.StatusCode);
        Assert.Equal("ENLACE_NO_VALIDO", await Code(opened));
        var completed = await CompleteLink(api, draft.Code, CompleteStoreBody());
        Assert.Equal(HttpStatusCode.NotFound, completed.StatusCode);
        Assert.Equal(0, await Query(api, db => db.Orders.CountAsync()));
        Assert.Equal(5, await StockOf(api, phone));
        Assert.Equal(DraftStatus.Revoked, (await DraftOf(api, draft.Id)).Status);
    }

    [Fact]
    public async Task BOR_12_revoking_twice_gives_204_both_times_and_leaves_one_line_in_the_history_without_the_code()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)]), key);

        var first = await AsAdministrator(api, HttpMethod.Delete, $"/v1/panel/drafts/{draft.Id}");
        var second = await AsAdministrator(api, HttpMethod.Delete, $"/v1/panel/drafts/{draft.Id}");

        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (first.StatusCode, second.StatusCode));
        var lines = await Query(api, db => db.AuditEntries.AsNoTracking().Where(a => a.EntityType == "OrderDraft").ToListAsync());
        var line = Assert.Single(lines);
        Assert.Equal(("Revoked", draft.Id.ToString(), AdminId), (line.Action, line.EntityId, line.UserId));
        Assert.DoesNotContain(draft.Code, string.Join('|', line.OldValue, line.NewValue, line.EntityId));
    }

    [Fact]
    public async Task BOR_12_revoking_an_unknown_draft_is_a_404_with_a_fixed_code()
    {
        using var api = await CreateDrafts();

        var response = await AsAdministrator(api, HttpMethod.Delete, $"/v1/panel/drafts/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("BORRADOR_NO_ENCONTRADO", await Code(response));
    }

    [Fact]
    public async Task BOR_12_revoking_a_completed_or_expired_draft_changes_nothing_and_leaves_no_history()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, stock: 5);
        var done = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)], "a"), key);
        await CompleteLink(api, done.Code, CompleteStoreBody());
        var late = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)], "b"), key);
        AdvanceClock(api, TimeSpan.FromHours(25));

        Assert.Equal(HttpStatusCode.NoContent, (await AsAdministrator(api, HttpMethod.Delete, $"/v1/panel/drafts/{done.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await AsAdministrator(api, HttpMethod.Delete, $"/v1/panel/drafts/{late.Id}")).StatusCode);

        Assert.Equal(DraftStatus.Completed, (await DraftOf(api, done.Id)).Status);
        Assert.Equal(DraftStatus.Open, (await DraftOf(api, late.Id)).Status);
        Assert.Equal(0, await Query(api, db => db.AuditEntries.CountAsync(a => a.EntityType == "OrderDraft")));
    }

    [Fact]
    public async Task BOR_06_the_administrator_revokes_all_the_open_drafts_at_once_and_their_links_stop_opening()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 50);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, stock: 50);
        var one = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "a"), key);
        var two = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "b"), key, "otra");
        var done = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)], "c"), key);
        await CompleteLink(api, done.Code, CompleteStoreBody());

        var response = await AsAdministrator(api, HttpMethod.Post, "/v1/panel/drafts/revoke-open");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, (await Json(response)).GetProperty("revoked").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await OpenLink(api, one.Code)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await OpenLink(api, two.Code)).StatusCode);
        Assert.Equal(DraftStatus.Completed, (await DraftOf(api, done.Id)).Status); // la orden ya existe: no se toca
        Assert.Equal(2, await Query(api, db => db.AuditEntries.CountAsync(a => a.EntityType == "OrderDraft" && a.Action == "Revoked")));
        Assert.Equal(0, (await Json(await AsAdministrator(api, HttpMethod.Post, "/v1/panel/drafts/revoke-open"))).GetProperty("revoked").GetInt32());
    }

    [Theory]
    [InlineData("Technician")]
    [InlineData("Salesperson")]
    [InlineData(null)]
    public async Task BOR_12_only_the_administrator_can_see_or_revoke_drafts(string? role)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)]), key);
        var denied = role is null ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;

        Assert.Equal(denied, (await As(api, role, HttpMethod.Get, "/v1/panel/drafts")).StatusCode);
        Assert.Equal(denied, (await As(api, role, HttpMethod.Delete, $"/v1/panel/drafts/{draft.Id}")).StatusCode);
        Assert.Equal(denied, (await As(api, role, HttpMethod.Post, "/v1/panel/drafts/revoke-open")).StatusCode);
        Assert.Equal(DraftStatus.Open, (await DraftOf(api, draft.Id)).Status);
    }

    [Fact]
    public async Task BOR_12_the_chatbot_key_cannot_use_the_panel_routes_of_drafts()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)]), key);

        foreach (var (method, url) in new[]
                 {
                     (HttpMethod.Get, "/v1/panel/drafts"), (HttpMethod.Delete, $"/v1/panel/drafts/{draft.Id}"), (HttpMethod.Post, "/v1/panel/drafts/revoke-open"),
                 })
            Assert.Equal(HttpStatusCode.Unauthorized, (await Bot(api, method, url, key)).StatusCode);

        Assert.Equal(DraftStatus.Open, (await DraftOf(api, draft.Id)).Status);
    }
}
