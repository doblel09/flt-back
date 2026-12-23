using System.Linq.Expressions;

namespace Flt.Domain;

/// <summary>
/// Sesión de un usuario del panel. Guarda solo el hash del refresh token vigente y el del anterior,
/// para detectar que alguien reutiliza uno ya reemplazado. La caducidad es absoluta: rotar no la extiende.
/// </summary>
public sealed class Session
{
    // Para EF Core.
    private Session() { }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string RefreshTokenHash { get; private set; } = "";
    public string? PreviousRefreshTokenHash { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset RefreshExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    public static Session Start(Guid userId, string refreshTokenHash, DateTimeOffset now, TimeSpan refreshLifetime)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            RefreshTokenHash = refreshTokenHash,
            CreatedAt = now,
            RefreshExpiresAt = now + refreshLifetime,
        };

    public bool IsValidAt(DateTimeOffset now) => RevokedAt is null && now < RefreshExpiresAt;

    /// <summary>True si el hash es el de un refresh token que ya fue reemplazado por la rotación.</summary>
    public bool WasReplaced(string refreshTokenHash)
        => PreviousRefreshTokenHash is not null && PreviousRefreshTokenHash == refreshTokenHash;

    public void Rotate(string newRefreshTokenHash, DateTimeOffset now)
    {
        if (!IsValidAt(now)) throw new InvalidOperationException("La sesión ya no es válida y no se puede rotar.");
        PreviousRefreshTokenHash = RefreshTokenHash;
        RefreshTokenHash = newRefreshTokenHash;
    }

    /// <summary>Idempotente: conserva la primera hora de revocación.</summary>
    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;

    /// <summary>Se puede borrar si el refresh venció, o si la revocaron hace más que <paramref name="revokedRetention"/>.</summary>
    public static Expression<Func<Session, bool>> PurgeablePredicate(DateTimeOffset now, TimeSpan revokedRetention)
    {
        var revokedBefore = now - revokedRetention;
        return s => s.RefreshExpiresAt <= now || (s.RevokedAt != null && s.RevokedAt <= revokedBefore);
    }

    public bool IsPurgeableAt(DateTimeOffset now, TimeSpan revokedRetention)
        => PurgeablePredicate(now, revokedRetention).Compile()(this);
}
