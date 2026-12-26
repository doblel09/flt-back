using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Flt.Application.Notices;
using Flt.Domain.Notices;
using Flt.Infrastructure.Notices;

namespace Flt.IntegrationTests.Notices;

/// <summary>AVI-04, AVI-05 y AVI-07 contra un receptor local de verdad: lo que viaja por HTTP, sin redirecciones ni cookies, con tiempo máximo y sin filtrar la dirección.</summary>
public class OrderNoticeHttpSenderTests : NoticeTestBase
{
    private static HttpWebhookSender SenderFor(string url, int timeoutSeconds = 5)
    {
        var options = new NoticeOptions { WebhookUrl = url, SigningSecret = Secret, RequestTimeoutSeconds = timeoutSeconds };
        return new HttpWebhookSender(HttpWebhookSender.CreateClient(options), options);
    }

    private static WebhookMessage MessageAt(string body, DateTimeOffset now)
    {
        var timestamp = now.ToUnixTimeSeconds();
        return new WebhookMessage(Guid.NewGuid(), body, timestamp, NoticeSignature.Compute(Secret, timestamp, body));
    }

    [Fact]
    public async Task AVI_04_the_request_is_a_post_with_json_the_exact_body_and_the_three_signature_headers()
    {
        await using var receiver = await LocalReceiver.StartAsync();
        var now = DateTimeOffset.UtcNow;
        var message = MessageAt("""{"noticeId":"x","total":1500.50}""", now);

        var result = await SenderFor(receiver.BaseUrl + "/webhook/flt").SendAsync(message, CancellationToken.None);

        Assert.True(result.Success);
        var request = Assert.Single(receiver.Requests);
        Assert.Equal(("POST", "/webhook/flt", message.Body), (request.Method, request.Path, request.Body));
        Assert.StartsWith("application/json", request.Headers["Content-Type"]);
        Assert.Equal(message.Timestamp.ToString(), request.Headers[NoticeSignature.TimestampHeader]);
        Assert.Equal(message.NoticeId.ToString(), request.Headers[NoticeSignature.NoticeIdHeader]);
        Assert.Equal(message.Signature, request.Headers[NoticeSignature.SignatureHeader]);
        // Lo que haría n8n con lo que recibió.
        Assert.True(NoticeSignature.IsValid(Secret, long.Parse(request.Headers[NoticeSignature.TimestampHeader]), request.Body, request.Headers[NoticeSignature.SignatureHeader], now));
        Assert.False(NoticeSignature.IsValid("otro-secreto-de-pruebas-0123456789", long.Parse(request.Headers[NoticeSignature.TimestampHeader]), request.Body, request.Headers[NoticeSignature.SignatureHeader], now));
        Assert.DoesNotContain(request.Headers.Keys, k => k.Equals("Authorization", StringComparison.OrdinalIgnoreCase) || k.Equals("Cookie", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(201)]
    [InlineData(204)]
    public async Task AVI_05_any_2xx_is_success(int status)
    {
        await using var receiver = await LocalReceiver.StartAsync();
        receiver.Respond = c => { c.Response.StatusCode = status; return Task.CompletedTask; };

        var result = await SenderFor(receiver.BaseUrl).SendAsync(MessageAt("{}", DateTimeOffset.UtcNow), CancellationToken.None);

        Assert.True(result.Success);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(404)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task AVI_05_any_other_status_is_a_failure_with_a_short_category(int status)
    {
        await using var receiver = await LocalReceiver.StartAsync();
        receiver.Respond = c => { c.Response.StatusCode = status; return c.Response.WriteAsync("texto interno con datos del servidor"); };

        var result = await SenderFor(receiver.BaseUrl).SendAsync(MessageAt("{}", DateTimeOffset.UtcNow), CancellationToken.None);

        Assert.Equal(new WebhookResult(false, $"HTTP {status}"), result);
    }

    [Fact]
    public async Task AVI_07_a_redirect_is_not_followed_and_counts_as_a_failure()
    {
        await using var receiver = await LocalReceiver.StartAsync();
        receiver.Respond = c =>
        {
            if (c.Request.Path == "/otro-lado") { c.Response.StatusCode = 200; return Task.CompletedTask; }
            c.Response.StatusCode = 302;
            c.Response.Headers.Location = "/otro-lado";
            return Task.CompletedTask;
        };

        var result = await SenderFor(receiver.BaseUrl + "/hook").SendAsync(MessageAt("{}", DateTimeOffset.UtcNow), CancellationToken.None);

        Assert.Equal(new WebhookResult(false, "HTTP 302"), result);
        Assert.Equal("/hook", Assert.Single(receiver.Requests).Path); // solo se llamó a la dirección configurada
    }

    [Fact]
    public async Task AVI_07_cookies_the_server_sets_are_never_sent_back()
    {
        await using var receiver = await LocalReceiver.StartAsync();
        receiver.Respond = c => { c.Response.Headers.SetCookie = "sesion=abc123; Path=/"; c.Response.StatusCode = 200; return Task.CompletedTask; };
        var sender = SenderFor(receiver.BaseUrl);

        await sender.SendAsync(MessageAt("{}", DateTimeOffset.UtcNow), CancellationToken.None);
        await sender.SendAsync(MessageAt("{}", DateTimeOffset.UtcNow), CancellationToken.None);

        Assert.Equal(2, receiver.Requests.Count);
        Assert.All(receiver.Requests, r => Assert.DoesNotContain("Cookie", r.Headers.Keys));
    }

    [Fact]
    public async Task AVI_05_a_receiver_that_takes_too_long_is_a_failure_after_the_timeout_and_never_hangs_the_sender()
    {
        await using var receiver = await LocalReceiver.StartAsync();
        receiver.Respond = async c => { await Task.Delay(TimeSpan.FromSeconds(5), c.RequestAborted); c.Response.StatusCode = 200; };
        var watch = Stopwatch.StartNew();

        var result = await SenderFor(receiver.BaseUrl, timeoutSeconds: 1).SendAsync(MessageAt("{}", DateTimeOffset.UtcNow), CancellationToken.None);

        Assert.Equal(new WebhookResult(false, "Sin respuesta (tiempo agotado)"), result);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0.5, 4);
    }

    [Fact]
    public async Task AVI_05_a_receiver_that_is_down_is_a_failure_that_does_not_show_the_address()
    {
        string url;
        await using (var receiver = await LocalReceiver.StartAsync()) url = receiver.BaseUrl + "/webhook-secreto";

        var result = await SenderFor(url).SendAsync(MessageAt("{}", DateTimeOffset.UtcNow), CancellationToken.None);

        Assert.Equal(new WebhookResult(false, "Sin conexión"), result);
        Assert.DoesNotContain("127.0.0.1", result.Error);
        Assert.DoesNotContain("webhook-secreto", result.Error);
    }

    [Fact]
    public async Task AVI_07_without_an_address_the_sender_makes_no_request()
    {
        var result = await SenderFor("").SendAsync(MessageAt("{}", DateTimeOffset.UtcNow), CancellationToken.None);

        Assert.False(result.Success);
    }

    [Fact]
    public async Task AVI_04_end_to_end_a_completed_chatbot_order_reaches_the_local_receiver_signed_and_the_notice_is_sent()
    {
        await using var receiver = await LocalReceiver.StartAsync();
        using var api = await CreateNotices(configured: false, configure: s =>
        {
            s["Notices:WebhookUrl"] = receiver.BaseUrl + "/webhook/flt";
            s["Notices:SigningSecret"] = Secret;
        });
        var done = await CompleteInstallation(api, await NewKey(api));

        await RunSender(api);

        var request = Assert.Single(receiver.Requests);
        var notice = await NoticeOf(api, done.OrderId);
        Assert.Equal(notice.PayloadJson, request.Body);
        Assert.Equal(notice.Id.ToString(), request.Headers[NoticeSignature.NoticeIdHeader]);
        Assert.True(NoticeSignature.IsValid(Secret, long.Parse(request.Headers[NoticeSignature.TimestampHeader]), request.Body, request.Headers[NoticeSignature.SignatureHeader], api.Factory.Clock.UtcNow));
        Assert.Equal(NoticeStatus.Sent, notice.Status);
    }

    [Fact]
    public async Task AVI_05_end_to_end_a_receiver_that_answers_500_leaves_the_notice_pending_and_the_next_try_sends_the_same_id()
    {
        await using var receiver = await LocalReceiver.StartAsync();
        var first = true;
        receiver.Respond = c => { c.Response.StatusCode = first ? 500 : 200; first = false; return Task.CompletedTask; };
        using var api = await CreateNotices(configured: false, configure: s =>
        {
            s["Notices:WebhookUrl"] = receiver.BaseUrl + "/webhook/flt";
            s["Notices:SigningSecret"] = Secret;
        });
        var done = await CompleteElectronics(api, await NewKey(api));

        await RunSender(api);
        Assert.Equal((NoticeStatus.Pending, "HTTP 500"), ((await NoticeOf(api, done.OrderId)).Status, (await NoticeOf(api, done.OrderId)).LastError));
        api.Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await RunSender(api);

        Assert.Equal(NoticeStatus.Sent, (await NoticeOf(api, done.OrderId)).Status);
        var sent = receiver.Requests.ToArray();
        Assert.Equal(2, sent.Length);
        Assert.Single(sent.Select(r => r.Headers[NoticeSignature.NoticeIdHeader]).Distinct());
        Assert.Single(sent.Select(r => r.Body).Distinct());
    }
}
