using System.Net;
using System.Text.Json;
using Flt.Domain.Notices;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Notices;

/// <summary>AVI-01, AVI-02 y AVI-03: cuándo nace el aviso y qué lleva.</summary>
public class OrderNoticeCreationTests : NoticeTestBase
{
    // --- AVI-01 --------------------------------------------------------------------------------------------

    [Fact]
    public async Task AVI_01_completing_a_repair_leaves_one_pending_notice_created_with_the_order()
    {
        using var api = await CreateNotices();
        var key = await NewKey(api);

        var done = await CompleteRepair(api, key);

        var notice = Assert.Single(await AllNotices(api));
        Assert.Equal((done.OrderId, done.DraftId, NoticeStatus.Pending, 0), (notice.OrderId, notice.DraftId, notice.Status, notice.Attempts));
        Assert.Null(notice.SentAtUtc);
        Assert.Equal(api.Factory.Clock.UtcNow.UtcDateTime, notice.NextAttemptAtUtc); // lista para salir ya
        Assert.Equal(notice.Id, JsonDocument.Parse(notice.PayloadJson).RootElement.GetProperty("noticeId").GetGuid());
    }

    [Fact]
    public async Task AVI_01_an_installation_and_an_electronics_order_also_leave_their_notice()
    {
        using var api = await CreateNotices();
        var key = await NewKey(api);

        var installation = await CompleteInstallation(api, key, "i-1");
        var electronics = await CompleteElectronics(api, key, "e-1");

        var notices = await AllNotices(api);
        Assert.Equal(2, notices.Count);
        Assert.Equal(new[] { installation.OrderId, electronics.OrderId }.Order(), notices.Select(n => n.OrderId).Order());
        Assert.Equal(2, notices.Select(n => n.Id).Distinct().Count());
    }

    [Fact]
    public async Task AVI_01_completing_the_same_draft_twice_gives_the_same_order_and_still_one_notice()
    {
        using var api = await CreateNotices();
        var key = await NewKey(api);
        var done = await CompleteElectronics(api, key);
        var first = await NoticeOf(api, done.OrderId);

        var again = await CompleteLink(api, done.Code, CompleteStoreBody());

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(done.OrderId, (await Json(again)).GetProperty("orderId").GetGuid());
        var notice = Assert.Single(await AllNotices(api));
        Assert.Equal(first.Id, notice.Id);
    }

    [Fact]
    public async Task AVI_01_a_completion_that_creates_no_order_creates_no_notice()
    {
        using var api = await CreateNotices();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client)), key);
        api.Travel.Meters = 15100; // fuera de cobertura

        var response = await CompleteLink(api, draft.Code, CompleteBody(null));

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await AllNotices(api));
    }

    [Fact]
    public async Task AVI_01_a_draft_completed_before_notices_existed_does_not_get_one_when_the_customer_opens_the_link_again()
    {
        using var api = await CreateNotices();
        var key = await NewKey(api);
        var done = await CompleteElectronics(api, key);
        await Query(api, async db =>
        {
            await db.OrderNotices.ExecuteDeleteAsync(); // como una orden del chatbot de antes de 028.6
            return 0;
        });

        var again = await CompleteLink(api, done.Code, CompleteStoreBody());

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Empty(await AllNotices(api));
    }

    // --- AVI-02 --------------------------------------------------------------------------------------------

    [Fact]
    public async Task AVI_02_web_orders_leave_no_notice_and_the_notice_status_of_one_is_404()
    {
        using var api = await CreateNotices();
        await PlaceWebOrder(api);

        Assert.Empty(await AllNotices(api));
        var orderId = await Query(api, db => db.Orders.Select(o => o.Id).SingleAsync());
        var response = await GetNotice(api, orderId);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("AVISO_NO_ENCONTRADO", await ErrorCode(response));
    }

    [Fact]
    public async Task AVI_02_approving_changing_the_status_or_cancelling_a_chatbot_order_creates_no_other_notice_and_changes_nothing()
    {
        using var api = await CreateNotices();
        var key = await NewKey(api);
        var installation = await CompleteInstallation(api, key, "i-1");
        var electronics = await CompleteElectronics(api, key, "e-1");
        var before = await AllNotices(api);

        Assert.Equal(HttpStatusCode.OK, (await api.Client.SendAsync(Request(HttpMethod.Post, $"/v1/panel/orders/{installation.OrderId}/appointment/approve", "Technician", new { }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.Client.SendAsync(Request(HttpMethod.Post, $"/v1/panel/orders/{electronics.OrderId}/cancel", "Salesperson", new { reason = "El cliente ya no lo quiere" }))).StatusCode);

        var after = await AllNotices(api);
        Assert.Equal(before.Select(n => (n.Id, n.Status, n.Attempts, n.PayloadJson)), after.Select(n => (n.Id, n.Status, n.Attempts, n.PayloadJson)));
    }

    [Fact]
    public async Task AVI_02_a_web_order_next_to_a_chatbot_order_still_leaves_only_the_chatbot_notice()
    {
        using var api = await CreateNotices();
        var key = await NewKey(api);
        await PlaceWebOrder(api, "10:00");

        var done = await CompleteElectronics(api, key);

        Assert.Equal(done.OrderId, Assert.Single(await AllNotices(api)).OrderId);
    }

    // --- AVI-03 --------------------------------------------------------------------------------------------

    private static readonly string[] AllowedFields = ["noticeId", "event", "draftId", "orderNumber", "trackingCode", "type", "channel", "appointment", "total", "createdAt"];

    [Fact]
    public async Task AVI_03_the_notice_of_an_installation_carries_only_the_allowed_fields_with_the_santo_domingo_appointment()
    {
        using var api = await CreateNotices();
        var key = await NewKey(api);

        var done = await CompleteInstallation(api, key, start: "09:00");

        var notice = await NoticeOf(api, done.OrderId);
        var order = await OrderOf(api, done.OrderId);
        using var document = JsonDocument.Parse(notice.PayloadJson);
        var root = document.RootElement;
        Assert.Equal(AllowedFields, root.EnumerateObject().Select(p => p.Name).ToArray()); // la lista blanca completa, en su orden
        Assert.Equal((notice.Id, "order.completed", done.DraftId), (root.GetProperty("noticeId").GetGuid(), root.GetProperty("event").GetString(), root.GetProperty("draftId").GetGuid()));
        Assert.Equal((done.Number, done.TrackingCode, "Installation", "Chatbot"), (root.GetProperty("orderNumber").GetString(), root.GetProperty("trackingCode").GetString(), root.GetProperty("type").GetString(), root.GetProperty("channel").GetString()));
        Assert.Equal(Tomorrow.ToString("yyyy-MM-dd"), root.GetProperty("appointment").GetProperty("date").GetString());
        Assert.Equal("09:00", root.GetProperty("appointment").GetProperty("time").GetString());
        Assert.Equal(order.Total, root.GetProperty("total").GetDecimal());
        Assert.Equal(order.CreatedAtUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), root.GetProperty("createdAt").GetString());
    }

    [Fact]
    public async Task AVI_03_electronics_use_the_pickup_hour_as_the_appointment_and_repairs_say_repair()
    {
        using var api = await CreateNotices();
        var key = await NewKey(api);

        var electronics = await CompleteElectronics(api, key, "e-1");
        var repair = await CompleteRepair(api, key, "r-1");

        using var store = JsonDocument.Parse((await NoticeOf(api, electronics.OrderId)).PayloadJson);
        Assert.Equal("Electronics", store.RootElement.GetProperty("type").GetString());
        Assert.Equal((Tomorrow.ToString("yyyy-MM-dd"), "10:00"), (store.RootElement.GetProperty("appointment").GetProperty("date").GetString(), store.RootElement.GetProperty("appointment").GetProperty("time").GetString()));
        using var visit = JsonDocument.Parse((await NoticeOf(api, repair.OrderId)).PayloadJson);
        Assert.Equal("Repair", visit.RootElement.GetProperty("type").GetString());
        Assert.Equal("08:00", visit.RootElement.GetProperty("appointment").GetProperty("time").GetString());
    }

    [Fact]
    public async Task AVI_03_nothing_personal_is_in_the_stored_notice_the_status_answer_or_the_draft_notice_row()
    {
        using var api = await CreateNotices();
        var key = await NewKey(api);
        var done = await CompleteInstallation(api, key);

        var notice = await NoticeOf(api, done.OrderId);
        var status = await (await GetNotice(api, done.OrderId)).Content.ReadAsStringAsync();

        // Sin los identificadores y el código de seguimiento (que son al azar y podrían parecerse a cualquier cifra), no queda nada del cliente.
        foreach (var text in new[] { notice.PayloadJson, status, notice.LastError ?? "" }.Select(t => System.Text.RegularExpressions.Regex.Replace(t, "[0-9a-fA-F]{8}-[0-9a-fA-F-]{27}", "").Replace(done.TrackingCode, "")))
            foreach (var personal in new[] { "Ana Pérez", "Pérez", "809 555 0100", "8095550100", "ana@correo.com", "@", "Calle Duarte", "Los Mameyes", "Casa azul", "phone", "email", "address", "\"name\"", Conversation })
                Assert.DoesNotContain(personal, text, StringComparison.OrdinalIgnoreCase);
    }
}