using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Flt.Application.Auth;
using Flt.Application.Common;
using Flt.Application.Users;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Flt.Infrastructure.Auth;

/// <summary>
/// Token de acceso (JWT corto) y token del paso intermedio (JWT con otro destinatario), firmados con HS256.
/// El refresh token es un valor al azar: solo se guarda su hash.
/// </summary>
public sealed class TokenService(AuthOptions options, IClock clock) : ITokenService
{
    public const string Issuer = "flt-api";
    public const string AccessAudience = "flt-api";
    public const string PendingAudience = "flt-api-second-step";
    public const string SessionIdClaim = "session_id";

    private readonly JsonWebTokenHandler _handler = new();

    public IssuedToken CreateAccessToken(UserDto user, Guid sessionId, DateTimeOffset now)
        => Create(AccessAudience, options.AccessLifetime, now,
        [
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, user.Email),
            new Claim("name", user.Name),
            new Claim("role", user.Role),
            new Claim(SessionIdClaim, sessionId.ToString()),
        ]);

    public IssuedToken CreatePendingToken(Guid userId, DateTimeOffset now)
        => Create(PendingAudience, options.PendingLifetime, now, [new Claim(JwtRegisteredClaimNames.Sub, userId.ToString())]);

    public async Task<Guid?> ReadPendingTokenAsync(string? token, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var result = await _handler.ValidateTokenAsync(token, Parameters(PendingAudience, clock));
        if (!result.IsValid) return null;
        return Guid.TryParse(result.Claims.TryGetValue(JwtRegisteredClaimNames.Sub, out var sub) ? sub as string : null, out var id) ? id : null;
    }

    public RefreshTokenPair NewRefreshToken()
    {
        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        return new RefreshTokenPair(token, HashRefreshToken(token));
    }

    public string HashRefreshToken(string token) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Reglas de validación de un token. El vencimiento se mide con IClock, no con el reloj del sistema.</summary>
    public static TokenValidationParameters Parameters(string audience, IClock clock, AuthOptions options) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = Issuer,
        ValidateAudience = true,
        ValidAudience = audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = Key(options),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        RequireExpirationTime = true,
        RequireSignedTokens = true,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.Zero,
        LifetimeValidator = (notBefore, expires, _, _) =>
            expires is not null && clock.UtcNow < new DateTimeOffset(expires.Value, TimeSpan.Zero)
            && (notBefore is null || clock.UtcNow >= new DateTimeOffset(notBefore.Value, TimeSpan.Zero)),
    };

    private TokenValidationParameters Parameters(string audience, IClock c) => Parameters(audience, c, options);

    private IssuedToken Create(string audience, TimeSpan lifetime, DateTimeOffset now, IEnumerable<Claim> claims)
    {
        var expires = now + lifetime;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(Key(options), SecurityAlgorithms.HmacSha256),
        };
        return new IssuedToken(_handler.CreateToken(descriptor), expires);
    }

    private static SymmetricSecurityKey Key(AuthOptions options) => new(Encoding.UTF8.GetBytes(options.SigningKey!));

    private static string Base64Url(byte[] bytes) => Base64UrlEncoder.Encode(bytes);
}
