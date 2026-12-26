using System.Net;
using Flt.Application.Notices;
using Flt.Domain.Notices;
using Flt.IntegrationTests.Passwords;
using Microsoft.Extensions.Logging;

namespace Flt.IntegrationTests.Notices;

/// <summary>AVI-04 a AVI-07: el envío firmado, los reintentos y lo que pasa sin dirección. El receptor es un servicio falso: nunca n8n ni WhatsApp.</summary>
public class OrderNoticeSendingTests : NoticeTestBase
{
    private static DateTime Now(OrdersApi api) => api.Factory.Clock.UtcNow.UtcDateTime;

    // --- AVI-04 --------------------------------------------------------------------------------------------

    [Fact]
    public async Task AVI_04_the_notice_is_sent_with_the_exact_stored_body_and_a_signature_that_checks_with_the_secret_and_the_time()
    {
        var receiver = new FakeReceiver();
        using var api = await CreateNotices(receiver);
        var done = await CompleteInstallation(api, await NewKey(api));

        var attempted = await RunSender(api);

        Assert.Equal(1, attempted);
        var message = Assert.Single(receiver.Received);
        var notice = await NoticeOf(api, done.OrderId);
        Assert.Equal((notice.Id, notice.PayloadJson), (message.NoticeId, message.Body)); // el cuerpo firmado es el enviado, sin cambios
        Assert.Equal(api.Factory.Clock.UtcNow.ToUnixTimeSeconds(), message.Timestamp);
        Assert.True(NoticeSignature.IsValid(Secret, message.Timestamp, message.Body, message.Signature, api.Factory.Clock.UtcNow));
        Assert.False(NoticeSignature.IsValid("otro-secreto-de-pruebas-0123456789", message.Timestamp, message.Body, message.Signature, api.Factory.Clock.UtcNow));
        Assert.False(NoticeSignature.IsValid(Secret, message.Timestamp, message.Body + " ", message.Signature, api.Factory.Clock.UtcNow));
        Assert.False(NoticeSignature.IsValid(Secret, message.Timestamp, message.Body, message.Signature, api.Factory.Clock.UtcNow.AddMinutes(6))); // n8n rechaza lo viejo
        Assert.Equal((NoticeStatus.Sent, 1, null), (notice.Status, notice.Attempts, notice.LastError));
        Assert.Equal(Now(api), notice.SentAtUtc);
    }

    [Fact]
    public async Task AVI_04_completing_the_order_never_calls_the_receiver_the_background_task_does()
    {
        var receiver = new FakeReceiver { Respond = _ => throw new InvalidOperationException("n8n no debe estar en el camino de la orden") };
        using var api = await CreateNotices(receiver);

        var done = await CompleteElectronics(api, await NewKey(api));

        Assert.Empty(receiver.Received);
        Assert.NotEqual(Guid.Empty, done.OrderId);
    }

    [Fact]
    public async Task AVI_04_a_sent_notice_is_not_sent_again()
    {
        var receiver = new FakeReceiver();
        using var api = await CreateNotices(receiver);
        await CompleteElectronics(api, await NewKey(api));
        await RunSender(api);

        api.Factory.Clock.Advance(TimeSpan.FromHours(1));
        var again = await RunSender(api);

        Assert.Equal(0, again);
        Assert.Single(receiver.Received);
    }

    [Fact]
    public async Task AVI_06_a_second_sender_running_while_the_first_is_sending_does_not_send_the_same_notice_again()
    {
        var receiver = new FakeReceiver();
        var nested = -1;
        using var api = await CreateNotices(receiver);
        await CompleteElectronics(api, await NewKey(api));
        receiver.Respond = _ =>
        {
            receiver.Respond = _ => new WebhookResult(true, null);
            nested = Task.Run(() => RunSender(api)).GetAwaiter().GetResult(); // otra instancia de la API, a la mitad del primer envío
            return new WebhookResult(true, null);
        };

        var first = await RunSender(api);

        Assert.Equal((1, 0), (first, nested));
        Assert.Single(receiver.Received);
    }

    [Fact]
    public async Task AVI_04_two_pending_notices_are_both_sent_in_one_round_each_with_its_own_id()
    {
        var receiver = new FakeReceiver();
        using var api = await CreateNotices(receiver);
        var key = await NewKey(api);
        await CompleteElectronics(api, key, "e-1");
        await CompleteInstallation(api, key, "i-1");

        Assert.Equal(2, await RunSender(api));

        Assert.Equal(2, receiver.Received.Select(m => m.NoticeId).Distinct().Count());
        Assert.All(await AllNotices(api), n => Assert.Equal(NoticeStatus.Sent, n.Status));
    }

    // --- AVI-05 y AVI-06 -----------------------------------------------------------------------------------

    [Fact]
    public async Task AVI_05_a_failing_receiver_is_retried_with_a_growing_wait_and_the_order_was_already_there()
    {
        var receiver = new FakeReceiver { Respond = _ => new WebhookResult(false, "HTTP 500") };
        using var api = await CreateNotices(receiver);
        var done = await CompleteElectronics(api, await NewKey(api));
        var created = Now(api);

        await RunSender(api);
        var first = await NoticeOf(api, done.OrderId);
        Assert.Equal((NoticeStatus.Pending, 1, "HTTP 500", created.AddMinutes(1)), (first.Status, first.Attempts, first.LastError, first.NextAttemptAtUtc));
        Assert.Equal(0, await RunSender(api)); // todavía no toca

        api.Factory.Clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(0, await RunSender(api));
        api.Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, await RunSender(api));
        var second = await NoticeOf(api, done.OrderId);
        Assert.Equal((2, created.AddMinutes(1).AddMinutes(2)), (second.Attempts, second.NextAttemptAtUtc));

        api.Factory.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await RunSender(api));
        Assert.Equal(created.AddMinutes(1 + 2 + 4), (await NoticeOf(api, done.OrderId)).NextAttemptAtUtc);
        Assert.Equal(3, receiver.Received.Count);
        Assert.Equal(done.TrackingCode, (await OrderOf(api, done.OrderId)).TrackingCode); // la orden sigue ahí
    }

    [Fact]
    public async Task AVI_05_a_receiver_that_throws_counts_as_a_failure_and_the_error_never_shows_the_address()
    {
        var logs = new CapturingLoggerProvider();
        var receiver = new FakeReceiver { Respond = _ => throw new HttpRequestException($"No se pudo conectar con {WebhookUrl} usando {Secret}") };
        using var api = await CreateNotices(receiver, logs: logs);
        var done = await CompleteElectronics(api, await NewKey(api));

        await RunSender(api);

        var notice = await NoticeOf(api, done.OrderId);
        Assert.Equal((NoticeStatus.Pending, 1), (notice.Status, notice.Attempts));
        Assert.DoesNotContain("n8n.example.test", notice.LastError);
        Assert.DoesNotContain(Secret, notice.LastError);
        Assert.DoesNotContain(logs.Messages, m => m.Contains("n8n.example.test") || m.Contains(Secret));
    }

    [Fact]
    public async Task AVI_05_after_the_maximum_time_the_notice_is_failed_and_logged_without_the_address_the_secret_or_personal_data()
    {
        var logs = new CapturingLoggerProvider();
        var receiver = new FakeReceiver { Respond = _ => new WebhookResult(false, "HTTP 503") };
        using var api = await CreateNotices(receiver, logs: logs);
        var done = await CompleteElectronics(api, await NewKey(api));
        var created = Now(api);

        var guard = 0;
        while ((await NoticeOf(api, done.OrderId)).Status == NoticeStatus.Pending && guard++ < 100)
        {
            var next = (await NoticeOf(api, done.OrderId)).NextAttemptAtUtc;
            api.Factory.Clock.Set(new DateTimeOffset(next, TimeSpan.Zero));
            await RunSender(api);
        }

        var notice = await NoticeOf(api, done.OrderId);
        Assert.Equal(NoticeStatus.Failed, notice.Status);
        Assert.Equal(created.AddHours(6), notice.LastAttemptAtUtc); // el último intento cae en el límite de 6 horas
        Assert.InRange(notice.Attempts, 8, 20);
        Assert.Equal(notice.Attempts, receiver.Received.Count);
        var failedLog = Assert.Single(logs.Messages, m => m.Contains("fallido"));
        Assert.Contains(notice.Id.ToString(), failedLog);
        Assert.DoesNotContain(logs.Messages, m => m.Contains("n8n.example.test") || m.Contains(Secret) || m.Contains("Ana") || m.Contains("ana@correo.com") || m.Contains("809"));

        api.Factory.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(0, await RunSender(api)); // fallido: no se reintenta más
        Assert.NotNull(await OrderOf(api, done.OrderId));
    }

    [Fact]
    public async Task AVI_05_the_maximum_time_comes_from_the_options()
    {
        var receiver = new FakeReceiver { Respond = _ => new WebhookResult(false, "Sin respuesta") };
        using var api = await CreateNotices(receiver, configure: s => s["Notices:MaxRetryHours"] = "1");
        var done = await CompleteElectronics(api, await NewKey(api));
        var created = Now(api);

        while ((await NoticeOf(api, done.OrderId)).Status == NoticeStatus.Pending)
        {
            api.Factory.Clock.Set(new DateTimeOffset((await NoticeOf(api, done.OrderId)).NextAttemptAtUtc, TimeSpan.Zero));
            await RunSender(api);
        }

        Assert.Equal(created.AddHours(1), (await NoticeOf(api, done.OrderId)).LastAttemptAtUtc);
    }

    [Fact]
    public async Task AVI_05_a_success_after_some_failures_marks_it_sent_and_stops()
    {
        var receiver = new FakeReceiver();
        var failures = 2;
        receiver.Respond = _ => failures-- > 0 ? new WebhookResult(false, "HTTP 502") : new WebhookResult(true, null);
        using var api = await CreateNotices(receiver);
        var done = await CompleteElectronics(api, await NewKey(api));

        for (var i = 0; i < 3; i++)
        {
            await RunSender(api);
            api.Factory.Clock.Advance(TimeSpan.FromMinutes(10));
        }

        var notice = await NoticeOf(api, done.OrderId);
        Assert.Equal((NoticeStatus.Sent, 3, null), (notice.Status, notice.Attempts, notice.LastError));
        Assert.Equal(0, await RunSender(api));
        Assert.Equal(3, receiver.Received.Count);
    }

    [Fact]
    public async Task AVI_06_every_retry_sends_the_same_notice_id_and_body_with_a_new_time_and_its_own_valid_signature()
    {
        var receiver = new FakeReceiver { Respond = _ => new WebhookResult(false, "HTTP 500") };
        using var api = await CreateNotices(receiver);
        var done = await CompleteElectronics(api, await NewKey(api));

        for (var i = 0; i < 4; i++)
        {
            await RunSender(api);
            api.Factory.Clock.Advance(TimeSpan.FromMinutes(10));
        }

        var messages = receiver.Received.ToArray();
        Assert.Equal(4, messages.Length);
        Assert.Single(messages.Select(m => m.NoticeId).Distinct());
        Assert.Equal((await NoticeOf(api, done.OrderId)).Id, messages[0].NoticeId);
        Assert.Single(messages.Select(m => m.Body).Distinct());
        Assert.Equal(4, messages.Select(m => m.Timestamp).Distinct().Count());
        Assert.Equal(4, messages.Select(m => m.Signature).Distinct().Count());
        Assert.All(messages, m => Assert.True(NoticeSignature.IsValid(Secret, m.Timestamp, m.Body, m.Signature, DateTimeOffset.FromUnixTimeSeconds(m.Timestamp))));
    }

    // --- AVI-07 --------------------------------------------------------------------------------------------

    [Fact]
    public async Task AVI_07_without_an_address_nothing_is_sent_no_attempt_is_counted_and_the_orders_are_created_anyway()
    {
        var receiver = new FakeReceiver();
        using var api = await CreateNotices(receiver, configured: false);
        var key = await NewKey(api);

        var done = await CompleteElectronics(api, key, "e-1");
        await CompleteInstallation(api, key, "i-1");
        api.Factory.Clock.Advance(TimeSpan.FromDays(3)); // aun pasado el tiempo de reintentos
        var attempted = await RunSender(api);

        Assert.Equal(0, attempted);
        Assert.Empty(receiver.Received);
        Assert.Equal(2, (await AllNotices(api)).Count);
        Assert.All(await AllNotices(api), n => Assert.Equal((NoticeStatus.Pending, 0, null), (n.Status, n.Attempts, n.LastAttemptAtUtc)));
        Assert.NotNull(await OrderOf(api, done.OrderId));
    }

    [Fact]
    public async Task AVI_07_a_secret_without_an_address_is_still_not_configured_and_sends_nothing()
    {
        var receiver = new FakeReceiver();
        using var api = await CreateNotices(receiver, configured: false, configure: s => s["Notices:SigningSecret"] = Secret);
        await CompleteElectronics(api, await NewKey(api));

        Assert.Equal(0, await RunSender(api));
        Assert.Empty(receiver.Received);
    }

    [Fact]
    public async Task AVI_07_the_address_is_read_only_from_the_environment_never_from_the_request_or_the_data()
    {
        var receiver = new FakeReceiver();
        using var api = await CreateNotices(receiver);
        var key = await NewKey(api);
        var point = await NewPoint(api, capacity: 10);
        var phone = await NewElectronic(api, stock: 50);
        // El chatbot y el cliente intentan colar una dirección: se rechaza o se ignora; el mensaje nunca la trae.
        var rejected = await PostDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)], "x-1", b => b["webhookUrl"] = "https://malo.example/robo"), key);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)], "x-2"), key);
        await Finish(api, draft, CompleteStoreBody(change: b => b["webhookUrl"] = "https://malo.example/robo"));

        await RunSender(api);

        Assert.DoesNotContain("malo.example", Assert.Single(receiver.Received).Body);
    }
}
