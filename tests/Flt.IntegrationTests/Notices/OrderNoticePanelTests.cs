using System.Net;
using System.Text.Json;
using Flt.Application.Notices;

namespace Flt.IntegrationTests.Notices;

/// <summary>AVI-08: el administrador ve el estado del aviso de una orden del chatbot, sin la dirección, el secreto ni el error.</summary>
public class OrderNoticePanelTests : NoticeTestBase
{
    private static async Task<JsonElement> Status(OrdersApi api, Guid orderId)
    {
        var response = await GetNotice(api, orderId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    [Fact]
    public async Task AVI_08_the_administrator_sees_pending_then_sent_with_the_attempts_and_the_times()
    {
        var receiver = new FakeReceiver { Respond = _ => new WebhookResult(false, "HTTP 500") };
        using var api = await CreateNotices(receiver);
        var done = await CompleteElectronics(api, await NewKey(api));

        var pending = await Status(api, done.OrderId);
        Assert.Equal(["status", "attempts", "lastAttemptAt", "sentAt"], pending.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(("Pending", 0, JsonValueKind.Null, JsonValueKind.Null), (pending.GetProperty("status").GetString(), pending.GetProperty("attempts").GetInt32(), pending.GetProperty("lastAttemptAt").ValueKind, pending.GetProperty("sentAt").ValueKind));

        await RunSender(api);
        var retrying = await Status(api, done.OrderId);
        Assert.Equal(("Pending", 1), (retrying.GetProperty("status").GetString(), retrying.GetProperty("attempts").GetInt32()));
        Assert.Equal(api.Factory.Clock.UtcNow.UtcDateTime, retrying.GetProperty("lastAttemptAt").GetDateTime().ToUniversalTime());
        Assert.Equal(JsonValueKind.Null, retrying.GetProperty("sentAt").ValueKind);

        receiver.Respond = _ => new WebhookResult(true, null);
        api.Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await RunSender(api);
        var sent = await Status(api, done.OrderId);
        Assert.Equal(("Sent", 2), (sent.GetProperty("status").GetString(), sent.GetProperty("attempts").GetInt32()));
        Assert.Equal(api.Factory.Clock.UtcNow.UtcDateTime, sent.GetProperty("sentAt").GetDateTime().ToUniversalTime());
    }

    [Fact]
    public async Task AVI_08_the_administrator_sees_failed_after_the_time_runs_out()
    {
        var receiver = new FakeReceiver { Respond = _ => new WebhookResult(false, "HTTP 500") };
        using var api = await CreateNotices(receiver, configure: s => s["Notices:MaxRetryHours"] = "1");
        var done = await CompleteElectronics(api, await NewKey(api));

        for (var i = 0; i < 40 && (await Status(api, done.OrderId)).GetProperty("status").GetString() == "Pending"; i++)
        {
            api.Factory.Clock.Set(new DateTimeOffset((await NoticeOf(api, done.OrderId)).NextAttemptAtUtc, TimeSpan.Zero));
            await RunSender(api);
        }

        Assert.Equal("Failed", (await Status(api, done.OrderId)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task AVI_07_AVI_08_without_an_address_a_pending_notice_shows_not_configured_calculated_by_the_server()
    {
        using var api = await CreateNotices(configured: false);
        var done = await CompleteElectronics(api, await NewKey(api));

        var status = await Status(api, done.OrderId);

        Assert.Equal(("NotConfigured", 0), (status.GetProperty("status").GetString(), status.GetProperty("attempts").GetInt32()));
        Assert.Equal("Pending", (await NoticeOf(api, done.OrderId)).Status.ToString()); // en la base sigue pendiente: es un cálculo al consultar
    }

    [Fact]
    public async Task AVI_08_the_answer_never_has_the_address_the_secret_or_the_raw_error()
    {
        var receiver = new FakeReceiver { Respond = _ => new WebhookResult(false, "HTTP 500") };
        using var api = await CreateNotices(receiver);
        var done = await CompleteElectronics(api, await NewKey(api));
        await RunSender(api);

        var body = await (await GetNotice(api, done.OrderId)).Content.ReadAsStringAsync();

        foreach (var forbidden in new[] { WebhookUrl, "n8n.example.test", "flt-orden-secreta", Secret, "HTTP 500", "lastError", "error", "payload", "url", "secret", "signature" })
            Assert.DoesNotContain(forbidden, body, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Technician")]
    [InlineData("Salesperson")]
    public async Task AVI_08_the_technician_and_the_salesperson_get_403(string role)
    {
        using var api = await CreateNotices();
        var done = await CompleteElectronics(api, await NewKey(api));

        var response = await GetNotice(api, done.OrderId, role);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("status", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AVI_08_a_visitor_gets_401_and_the_chatbot_key_does_not_open_it()
    {
        using var api = await CreateNotices();
        var key = await NewKey(api);
        var done = await CompleteElectronics(api, key);

        var visitor = await GetNotice(api, done.OrderId, role: null);
        var bot = await Bot(api, HttpMethod.Get, $"/v1/panel/orders/{done.OrderId}/notice", key);

        Assert.Equal(HttpStatusCode.Unauthorized, visitor.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, bot.StatusCode);
    }

    [Fact]
    public async Task AVI_08_an_order_that_does_not_exist_is_404_with_the_fixed_code()
    {
        using var api = await CreateNotices();

        var response = await GetNotice(api, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("AVISO_NO_ENCONTRADO", await ErrorCode(response));
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.SendAsync(Request(HttpMethod.Get, "/v1/panel/orders/no-es-un-id/notice", "Administrator"))).StatusCode);
    }

    [Fact]
    public async Task AVI_08_the_route_uses_the_panel_rate_limit_per_account()
    {
        using var api = await CreateNotices(configure: s => s["RateLimits:Panel:PermitLimit"] = "2");
        var account = Guid.NewGuid(); // una cuenta propia: las de preparar la prueba ya gastaron las suyas

        async Task<HttpStatusCode> Ask()
        {
            var request = Request(HttpMethod.Get, $"/v1/panel/orders/{Guid.NewGuid()}/notice", "Administrator");
            request.Headers.Remove(Support.TestAuthHandler.UserHeader);
            request.Headers.Add(Support.TestAuthHandler.UserHeader, account.ToString());
            return (await api.Client.SendAsync(request)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.NotFound, await Ask());
        Assert.Equal(HttpStatusCode.NotFound, await Ask());
        Assert.Equal(HttpStatusCode.TooManyRequests, await Ask());
    }
}
