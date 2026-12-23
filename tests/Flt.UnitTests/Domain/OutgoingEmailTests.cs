using Flt.Domain;

namespace Flt.UnitTests.Domain;

/// <summary>COR-04: reintentos hasta 6 intentos en total; un fallo final queda visible.</summary>
public class OutgoingEmailTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 10, 15, 0, 0, TimeSpan.Zero);

    private static readonly EmailRetryPolicy Policy = new(6, [
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60), TimeSpan.FromMinutes(240)]);

    private static OutgoingEmail NewEmail()
        => OutgoingEmail.Queue(EmailTemplate.CreatePassword, "ana@example.com", EmailReferenceType.User, Guid.NewGuid(), Now);

    [Fact]
    public void A_new_email_is_pending_and_due_right_away()
    {
        var email = NewEmail();

        Assert.Equal(EmailStatus.Pending, email.Status);
        Assert.Equal(0, email.Attempts);
        Assert.Null(email.LastAttemptAt);
        Assert.Null(email.FailureReason);
        Assert.Equal(Now, email.CreatedAt);
        Assert.True(email.IsDueAt(Now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("sin-arroba")]
    public void It_rejects_an_empty_or_malformed_recipient(string recipient)
        => Assert.Throws<ArgumentException>(() =>
            OutgoingEmail.Queue(EmailTemplate.PasswordChanged, recipient, EmailReferenceType.User, Guid.NewGuid(), Now));

    [Fact]
    public void Marking_it_sent_counts_the_attempt_and_stops_it_from_being_due()
    {
        var email = NewEmail();

        email.MarkSent(Now.AddSeconds(5));

        Assert.Equal(EmailStatus.Sent, email.Status);
        Assert.Equal(1, email.Attempts);
        Assert.Equal(Now.AddSeconds(5), email.SentAt);
        Assert.Equal(Now.AddSeconds(5), email.LastAttemptAt);
        Assert.False(email.IsDueAt(Now.AddDays(1)));
    }

    [Fact]
    public void A_failure_schedules_the_next_attempt_after_the_policy_delay()
    {
        var email = NewEmail();

        email.RegisterFailure(EmailFailureReason.ProviderUnavailable, Now, Policy);

        Assert.Equal(EmailStatus.Pending, email.Status);
        Assert.Equal(1, email.Attempts);
        Assert.Equal(EmailFailureReason.ProviderUnavailable, email.FailureReason);
        Assert.Equal(Now.AddMinutes(1), email.NextAttemptAt);
        Assert.False(email.IsDueAt(Now.AddSeconds(59)));
        Assert.True(email.IsDueAt(Now.AddMinutes(1)));
    }

    [Fact]
    public void Delays_grow_with_each_failed_attempt()
    {
        var email = NewEmail();
        var now = Now;
        var waits = new List<TimeSpan>();

        for (var i = 0; i < 5; i++)
        {
            email.RegisterFailure(EmailFailureReason.ProviderUnavailable, now, Policy);
            waits.Add(email.NextAttemptAt - now);
            now = email.NextAttemptAt;
        }

        Assert.Equal([1, 5, 15, 60, 240], waits.Select(w => (int)w.TotalMinutes));
        Assert.Equal(EmailStatus.Pending, email.Status);
    }

    [Fact]
    public void The_sixth_failed_attempt_makes_it_fail_for_good()
    {
        var email = NewEmail();
        var now = Now;
        for (var i = 0; i < 5; i++)
        {
            email.RegisterFailure(EmailFailureReason.ProviderUnavailable, now, Policy);
            now = email.NextAttemptAt;
        }

        email.RegisterFailure(EmailFailureReason.AddressRejected, now, Policy);

        Assert.Equal(EmailStatus.Failed, email.Status);
        Assert.Equal(6, email.Attempts);
        Assert.Equal(EmailFailureReason.AddressRejected, email.FailureReason);
        Assert.Equal(now, email.LastAttemptAt);
        Assert.False(email.IsDueAt(now.AddYears(1)));
    }

    [Fact]
    public void A_permanent_failure_skips_the_retries()
    {
        var email = NewEmail();

        email.FailPermanently(EmailFailureReason.MissingData, Now);

        Assert.Equal(EmailStatus.Failed, email.Status);
        Assert.Equal(1, email.Attempts);
        Assert.Equal(EmailFailureReason.MissingData, email.FailureReason);
        Assert.False(email.IsDueAt(Now.AddDays(1)));
    }

    [Fact]
    public void A_finished_email_cannot_change_again()
    {
        var sent = NewEmail();
        sent.MarkSent(Now);
        var failed = NewEmail();
        failed.FailPermanently(EmailFailureReason.Unknown, Now);

        Assert.Throws<InvalidOperationException>(() => sent.MarkSent(Now));
        Assert.Throws<InvalidOperationException>(() => sent.RegisterFailure(EmailFailureReason.Unknown, Now, Policy));
        Assert.Throws<InvalidOperationException>(() => failed.MarkSent(Now));
        Assert.Throws<InvalidOperationException>(() => failed.FailPermanently(EmailFailureReason.Unknown, Now));
    }
}

public class EmailRetryPolicyTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 5)]
    [InlineData(5, 240)]
    public void It_waits_the_configured_time_after_each_failure(int failedAttempts, int expectedMinutes)
    {
        var policy = new EmailRetryPolicy(6, [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60), TimeSpan.FromMinutes(240)]);

        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), policy.DelayAfter(failedAttempts));
    }

    [Fact]
    public void It_returns_null_when_the_attempts_are_used_up()
        => Assert.Null(new EmailRetryPolicy(3, [TimeSpan.FromMinutes(1)]).DelayAfter(3));

    [Fact]
    public void It_repeats_the_last_delay_if_the_list_is_shorter_than_the_attempts()
        => Assert.Equal(TimeSpan.FromMinutes(2), new EmailRetryPolicy(6, [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2)]).DelayAfter(4));
}
