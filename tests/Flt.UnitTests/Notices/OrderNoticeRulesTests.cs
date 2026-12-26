using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Flt.Domain.Notices;

namespace Flt.UnitTests.Notices;

/// <summary>028.6: reglas del aviso de orden completada (reintentos, firma y contenido).</summary>
public class OrderNoticeRulesTests
{
    private static readonly DateTime Created = new(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan SixHours = TimeSpan.FromHours(6);

    private static OrderNotice NewNotice() => OrderNotice.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "{}", Created);

    [Fact]
    public void AVI_01_a_new_notice_is_pending_without_attempts_and_due_right_away()
    {
        var notice = NewNotice();

        Assert.Equal((NoticeStatus.Pending, 0, null, null), (notice.Status, notice.Attempts, notice.LastAttemptAtUtc, notice.SentAtUtc));
        Assert.True(notice.IsDueAt(Created));
        Assert.False(notice.IsDueAt(Created.AddSeconds(-1)));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(4, 8)]
    [InlineData(6, 32)]
    [InlineData(7, 60)]
    [InlineData(20, 60)]
    public void AVI_05_the_wait_doubles_each_time_and_stops_growing_at_one_hour(int attempts, int minutes)
        => Assert.Equal(TimeSpan.FromMinutes(minutes), NoticeRetryPolicy.DelayAfter(attempts));

    [Fact]
    public void AVI_05_a_failure_schedules_the_next_attempt_after_the_growing_wait_and_keeps_it_pending()
    {
        var notice = NewNotice();

        var first = notice.RegisterFailure(Created, "HTTP 500", SixHours);
        Assert.Equal((NoticeStatus.Pending, 1, Created.AddMinutes(1), "HTTP 500"), (first, notice.Attempts, notice.NextAttemptAtUtc, notice.LastError));
        Assert.False(notice.IsDueAt(Created.AddSeconds(59)));
        Assert.True(notice.IsDueAt(Created.AddMinutes(1)));

        notice.RegisterFailure(Created.AddMinutes(1), "HTTP 500", SixHours);
        Assert.Equal((2, Created.AddMinutes(3), Created.AddMinutes(1)), (notice.Attempts, notice.NextAttemptAtUtc, notice.LastAttemptAtUtc));
    }

    [Fact]
    public void AVI_05_the_last_attempt_lands_exactly_on_the_limit_and_failing_there_leaves_it_failed()
    {
        var notice = NewNotice();
        var at = Created;
        var guard = 0;
        while (notice.Status == NoticeStatus.Pending && guard++ < 100)
        {
            at = notice.NextAttemptAtUtc;
            notice.RegisterFailure(at, "Sin respuesta", SixHours);
            Assert.True(at <= Created + SixHours);
        }

        Assert.Equal(NoticeStatus.Failed, notice.Status);
        Assert.Equal(Created + SixHours, at);
        Assert.False(notice.IsDueAt(at.AddDays(1))); // fallido: no se reintenta
    }

    [Fact]
    public void AVI_05_a_notice_that_only_gets_its_first_attempt_after_the_limit_fails_after_that_one_attempt()
    {
        var notice = NewNotice();

        var status = notice.RegisterFailure(Created + SixHours + TimeSpan.FromMinutes(1), "HTTP 502", SixHours);

        Assert.Equal((NoticeStatus.Failed, 1), (status, notice.Attempts));
    }

    [Fact]
    public void AVI_05_a_long_error_is_cut_and_the_notice_keeps_the_same_id_after_every_attempt()
    {
        var notice = NewNotice();
        var id = notice.Id;

        notice.RegisterFailure(Created, new string('x', 500), SixHours);
        notice.RegisterFailure(notice.NextAttemptAtUtc, "HTTP 500", SixHours);

        Assert.Equal(id, notice.Id); // AVI-06
        Assert.Equal("HTTP 500", notice.LastError);
        var other = NewNotice();
        other.RegisterFailure(Created, new string('x', 500), SixHours);
        Assert.Equal(OrderNotice.MaxErrorLength, other.LastError!.Length);
    }

    [Fact]
    public void AVI_05_a_success_marks_it_sent_counts_the_attempt_and_it_is_never_due_again()
    {
        var notice = NewNotice();
        notice.RegisterFailure(Created, "HTTP 500", SixHours);

        notice.MarkSent(Created.AddMinutes(1));

        Assert.Equal((NoticeStatus.Sent, 2, Created.AddMinutes(1), Created.AddMinutes(1), null), (notice.Status, notice.Attempts, notice.SentAtUtc, notice.LastAttemptAtUtc, notice.LastError));
        Assert.False(notice.IsDueAt(Created.AddDays(1)));
    }

    // --- firma ---------------------------------------------------------------------------------------------

    private static string Hex(string secret, string text) => "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void AVI_04_the_signature_is_the_hmac_sha256_in_hex_of_timestamp_dot_body()
    {
        var signature = NoticeSignature.Compute("secreto-de-prueba-0123456789", 1773154800, """{"a":1}""");

        Assert.Equal(Hex("secreto-de-prueba-0123456789", """1773154800.{"a":1}"""), signature);
        Assert.StartsWith("sha256=", signature);
        Assert.Equal(7 + 64, signature.Length);
    }

    [Fact]
    public void AVI_04_another_secret_another_time_or_another_body_gives_a_different_signature()
    {
        var baseline = NoticeSignature.Compute("secreto-de-prueba-0123456789", 100, "cuerpo");

        Assert.NotEqual(baseline, NoticeSignature.Compute("otro-secreto-de-prueba-0123", 100, "cuerpo"));
        Assert.NotEqual(baseline, NoticeSignature.Compute("secreto-de-prueba-0123456789", 101, "cuerpo"));
        Assert.NotEqual(baseline, NoticeSignature.Compute("secreto-de-prueba-0123456789", 100, "cuerpo "));
    }

    [Fact]
    public void AVI_04_a_receiver_accepts_a_good_fresh_signature_and_rejects_wrong_secret_body_empty_or_old()
    {
        const string secret = "secreto-de-prueba-0123456789";
        var now = new DateTimeOffset(2026, 3, 10, 15, 0, 0, TimeSpan.Zero);
        var ts = now.ToUnixTimeSeconds();
        var signature = NoticeSignature.Compute(secret, ts, "cuerpo");

        Assert.True(NoticeSignature.IsValid(secret, ts, "cuerpo", signature, now));
        Assert.False(NoticeSignature.IsValid("otro-secreto-de-prueba-0123", ts, "cuerpo", signature, now));
        Assert.False(NoticeSignature.IsValid(secret, ts, "cuerpo!", signature, now));
        Assert.False(NoticeSignature.IsValid(secret, ts, "cuerpo", null, now));
        Assert.False(NoticeSignature.IsValid(secret, ts, "cuerpo", "", now));
        Assert.False(NoticeSignature.IsValid(secret, ts, "cuerpo", signature[7..], now)); // sin el prefijo
        Assert.True(NoticeSignature.IsValid(secret, ts, "cuerpo", signature, now.AddMinutes(5)));
        Assert.False(NoticeSignature.IsValid(secret, ts, "cuerpo", signature, now.AddMinutes(5).AddSeconds(1)));
        Assert.False(NoticeSignature.IsValid(secret, ts, "cuerpo", signature, now.AddMinutes(-6)));
    }

    // --- contenido -----------------------------------------------------------------------------------------

    [Fact]
    public void AVI_03_the_payload_has_only_the_allowed_fields_with_the_appointment_in_santo_domingo_time()
    {
        var noticeId = Guid.NewGuid();
        var draftId = Guid.NewGuid();

        var json = NoticePayload.Build(noticeId, draftId, "0007", "abc123", "Installation", new DateTime(2026, 3, 11, 12, 30, 0, DateTimeKind.Utc), 7550.50m, Created);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal(["noticeId", "event", "draftId", "orderNumber", "trackingCode", "type", "channel", "appointment", "total", "createdAt"], root.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal((noticeId, "order.completed", draftId), (root.GetProperty("noticeId").GetGuid(), root.GetProperty("event").GetString(), root.GetProperty("draftId").GetGuid()));
        Assert.Equal(("0007", "abc123", "Installation", "Chatbot"), (root.GetProperty("orderNumber").GetString(), root.GetProperty("trackingCode").GetString(), root.GetProperty("type").GetString(), root.GetProperty("channel").GetString()));
        Assert.Equal(["date", "time"], root.GetProperty("appointment").EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(("2026-03-11", "08:30"), (root.GetProperty("appointment").GetProperty("date").GetString(), root.GetProperty("appointment").GetProperty("time").GetString()));
        Assert.Equal(7550.50m, root.GetProperty("total").GetDecimal());
        Assert.Equal("2026-03-10T15:00:00Z", root.GetProperty("createdAt").GetString());
    }

    [Fact]
    public void AVI_03_without_an_appointment_or_a_total_those_fields_are_null()
    {
        var json = NoticePayload.Build(Guid.NewGuid(), Guid.NewGuid(), "0001", "x", "Repair", null, null, Created);

        using var document = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("appointment").ValueKind);
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("total").ValueKind);
    }

    [Fact]
    public void AVI_03_an_appointment_late_in_the_evening_utc_is_the_santo_domingo_day_before_midnight_rule()
    {
        // 02:00 UTC del día 12 son las 22:00 del día 11 en Santo Domingo.
        var json = NoticePayload.Build(Guid.NewGuid(), Guid.NewGuid(), "0001", "x", "Repair", new DateTime(2026, 3, 12, 2, 0, 0, DateTimeKind.Utc), 1m, Created);

        using var document = JsonDocument.Parse(json);
        Assert.Equal(("2026-03-11", "22:00"), (document.RootElement.GetProperty("appointment").GetProperty("date").GetString(), document.RootElement.GetProperty("appointment").GetProperty("time").GetString()));
    }
}
