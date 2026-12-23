using Flt.Domain;

namespace Flt.UnitTests.Domain;

/// <summary>USR-01: sesión con refresh token rotativo, revocación y limpieza.</summary>
public class SessionTests
{
    private static readonly DateTimeOffset Start = new(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    private static readonly TimeSpan Retention = TimeSpan.FromDays(1);

    private static Session New() => Session.Start(Guid.NewGuid(), "hash-1", Start, Lifetime);

    [Fact]
    public void A_new_session_is_valid_until_the_refresh_expires()
    {
        var session = New();
        Assert.True(session.IsValidAt(Start));
        Assert.True(session.IsValidAt(Start + Lifetime - TimeSpan.FromSeconds(1)));
        Assert.False(session.IsValidAt(Start + Lifetime));
    }

    [Fact]
    public void Rotating_replaces_the_hash_and_remembers_the_previous_one()
    {
        var session = New();
        session.Rotate("hash-2", Start.AddHours(1));

        Assert.Equal("hash-2", session.RefreshTokenHash);
        Assert.True(session.WasReplaced("hash-1"));
        Assert.False(session.WasReplaced("hash-2"));
        Assert.False(session.WasReplaced("other"));
    }

    [Fact]
    public void A_never_rotated_session_has_no_replaced_token()
        => Assert.False(New().WasReplaced(""));

    [Fact]
    public void Only_the_last_replaced_token_is_remembered()
    {
        var session = New();
        session.Rotate("hash-2", Start);
        session.Rotate("hash-3", Start);

        Assert.True(session.WasReplaced("hash-2"));
        Assert.False(session.WasReplaced("hash-1"));
    }

    [Fact]
    public void Rotating_does_not_extend_the_expiry()
    {
        var session = New();
        var expiry = session.RefreshExpiresAt;
        session.Rotate("hash-2", Start.AddDays(3));
        Assert.Equal(expiry, session.RefreshExpiresAt);
    }

    [Fact]
    public void A_revoked_session_is_not_valid_and_cannot_rotate()
    {
        var session = New();
        session.Revoke(Start.AddMinutes(5));

        Assert.False(session.IsValidAt(Start.AddMinutes(6)));
        Assert.Throws<InvalidOperationException>(() => session.Rotate("hash-2", Start.AddMinutes(6)));
    }

    [Fact]
    public void An_expired_session_cannot_rotate()
        => Assert.Throws<InvalidOperationException>(() => New().Rotate("hash-2", Start + Lifetime));

    [Fact]
    public void Revoking_twice_keeps_the_first_time()
    {
        var session = New();
        session.Revoke(Start.AddMinutes(5));
        session.Revoke(Start.AddMinutes(50));
        Assert.Equal(Start.AddMinutes(5), session.RevokedAt);
    }

    [Fact]
    public void A_valid_session_is_not_purgeable()
        => Assert.False(New().IsPurgeableAt(Start.AddDays(1), Retention));

    [Fact]
    public void An_expired_session_is_purgeable()
        => Assert.True(New().IsPurgeableAt(Start + Lifetime, Retention));

    [Fact]
    public void A_session_revoked_a_long_time_ago_is_purgeable_but_a_recent_one_is_not()
    {
        var session = New();
        session.Revoke(Start);

        Assert.False(session.IsPurgeableAt(Start.AddHours(23), Retention));
        Assert.True(session.IsPurgeableAt(Start.AddDays(1), Retention));
    }
}
