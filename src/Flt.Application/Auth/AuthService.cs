using Flt.Application.Common;
using Flt.Domain;

namespace Flt.Application.Auth;

/// <summary>
/// Inicio de sesión en dos pasos: contraseña y código de una app autenticadora. Solo después del segundo
/// paso se abre una sesión (un refresh token que rota y un token de acceso corto).
/// </summary>
public sealed class AuthService(
    IUserAuthenticator users, ISessionStore sessions, ITokenService tokens, IClock clock, AuthOptions options) : IAuthService
{
    public async Task<AuthResult<LoginOutcome>> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
            return AuthResult<LoginOutcome>.Fail(AuthError.InvalidCredentials);

        var check = await users.CheckPasswordAsync(request.Email.Trim(), request.Password, cancellationToken);
        if (check.Status == CredentialStatus.LockedOut) return AuthResult<LoginOutcome>.Fail(AuthError.LockedOut);
        if (check.Status != CredentialStatus.Valid) return AuthResult<LoginOutcome>.Fail(AuthError.InvalidCredentials);

        var pending = tokens.CreatePendingToken(check.UserId, clock.UtcNow);
        var step = check.HasSecondStep ? LoginStep.VerifySecondStep : LoginStep.EnrollSecondStep;
        return AuthResult<LoginOutcome>.Ok(new LoginOutcome(step, pending));
    }

    public async Task<AuthResult<EnrollmentDto>> BeginEnrollmentAsync(string? pendingToken, CancellationToken cancellationToken)
    {
        var pending = await ResolvePendingAsync(pendingToken, cancellationToken);
        if (pending.Error is { } error) return AuthResult<EnrollmentDto>.Fail(error);
        if (pending.Value!.HasSecondStep) return AuthResult<EnrollmentDto>.Fail(AuthError.SecondStepAlreadyActive);

        var enrollment = await users.StartEnrollmentAsync(pending.Value.UserId, cancellationToken);
        return enrollment is null
            ? AuthResult<EnrollmentDto>.Fail(AuthError.InvalidSession)
            : AuthResult<EnrollmentDto>.Ok(enrollment);
    }

    public async Task<AuthResult<SessionTokens>> ConfirmEnrollmentAsync(string? pendingToken, SecondStepRequest request, CancellationToken cancellationToken)
    {
        var pending = await ResolvePendingAsync(pendingToken, cancellationToken);
        if (pending.Error is { } error) return AuthResult<SessionTokens>.Fail(error);
        if (pending.Value!.HasSecondStep) return AuthResult<SessionTokens>.Fail(AuthError.SecondStepAlreadyActive);

        return await CheckCodeAndOpenAsync(pending.Value.UserId, request.Code, enrolling: true, cancellationToken);
    }

    public async Task<AuthResult<SessionTokens>> VerifySecondStepAsync(string? pendingToken, SecondStepRequest request, CancellationToken cancellationToken)
    {
        var pending = await ResolvePendingAsync(pendingToken, cancellationToken);
        if (pending.Error is { } error) return AuthResult<SessionTokens>.Fail(error);
        // Sin segundo paso dado de alta no hay código que verificar: debe empezar de nuevo.
        if (!pending.Value!.HasSecondStep) return AuthResult<SessionTokens>.Fail(AuthError.InvalidSession);

        return await CheckCodeAndOpenAsync(pending.Value.UserId, request.Code, enrolling: false, cancellationToken);
    }

    public async Task<AuthResult<SessionTokens>> RefreshAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return AuthResult<SessionTokens>.Fail(AuthError.InvalidSession);

        var now = clock.UtcNow;
        var hash = tokens.HashRefreshToken(refreshToken);
        var session = await sessions.FindByRefreshHashAsync(hash, cancellationToken);
        if (session is null) return AuthResult<SessionTokens>.Fail(AuthError.InvalidSession);

        if (session.WasReplaced(hash))
        {
            // Alguien presentó un token que ya se había reemplazado: pudo ser robado. Cae toda la sesión.
            session.Revoke(now);
            await sessions.SaveAsync(cancellationToken);
            return AuthResult<SessionTokens>.Fail(AuthError.InvalidSession);
        }

        if (!session.IsValidAt(now)) return AuthResult<SessionTokens>.Fail(AuthError.InvalidSession);

        var user = await users.FindActiveUserAsync(session.UserId, cancellationToken);
        if (user is null)
        {
            session.Revoke(now);
            await sessions.SaveAsync(cancellationToken);
            return AuthResult<SessionTokens>.Fail(AuthError.InvalidSession);
        }

        var next = tokens.NewRefreshToken();
        session.Rotate(next.Hash, now);
        if (!await sessions.SaveAsync(cancellationToken)) return AuthResult<SessionTokens>.Fail(AuthError.InvalidSession);

        return AuthResult<SessionTokens>.Ok(Issue(user, session, next.Token, now));
    }

    public async Task LogoutAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var session = await sessions.FindAsync(sessionId, cancellationToken);
        if (session is null) return;
        session.Revoke(clock.UtcNow);
        await sessions.SaveAsync(cancellationToken);
    }

    public async Task<AuthResult<SessionDto>> GetSessionAsync(Guid userId, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        var user = await users.FindActiveUserAsync(userId, cancellationToken);
        return user is null
            ? AuthResult<SessionDto>.Fail(AuthError.InvalidSession)
            : AuthResult<SessionDto>.Ok(new SessionDto(user, expiresAt));
    }

    // --- internos -----------------------------------------------------------------------------------------

    private sealed record PendingUser(Guid UserId, bool HasSecondStep);

    private async Task<AuthResult<PendingUser>> ResolvePendingAsync(string? pendingToken, CancellationToken cancellationToken)
    {
        var userId = await tokens.ReadPendingTokenAsync(pendingToken, clock.UtcNow);
        if (userId is null) return AuthResult<PendingUser>.Fail(AuthError.InvalidSession);

        var check = await users.CheckPendingUserAsync(userId.Value, cancellationToken);
        return check.Status switch
        {
            CredentialStatus.Valid => AuthResult<PendingUser>.Ok(new PendingUser(userId.Value, check.HasSecondStep)),
            CredentialStatus.LockedOut => AuthResult<PendingUser>.Fail(AuthError.LockedOut),
            _ => AuthResult<PendingUser>.Fail(AuthError.InvalidSession),
        };
    }

    private async Task<AuthResult<SessionTokens>> CheckCodeAndOpenAsync(Guid userId, string? code, bool enrolling, CancellationToken cancellationToken)
    {
        // Un código mal formado cuenta como intento fallido igual que uno equivocado.
        var status = await users.VerifyCodeAsync(userId, code ?? "", enrolling, cancellationToken);
        if (status == CodeStatus.LockedOut) return AuthResult<SessionTokens>.Fail(AuthError.LockedOut);
        if (status != CodeStatus.Valid) return AuthResult<SessionTokens>.Fail(AuthError.InvalidCode);

        var user = await users.FindActiveUserAsync(userId, cancellationToken);
        if (user is null) return AuthResult<SessionTokens>.Fail(AuthError.InvalidSession);

        var now = clock.UtcNow;
        var refresh = tokens.NewRefreshToken();
        var session = Session.Start(userId, refresh.Hash, now, options.RefreshLifetime);
        await sessions.AddAsync(session, cancellationToken);
        await sessions.SaveAsync(cancellationToken);
        return AuthResult<SessionTokens>.Ok(Issue(user, session, refresh.Token, now));
    }

    private SessionTokens Issue(Users.UserDto user, Session session, string refreshToken, DateTimeOffset now)
    {
        var access = tokens.CreateAccessToken(user, session.Id, now);
        return new SessionTokens(access, new IssuedToken(refreshToken, session.RefreshExpiresAt), new SessionDto(user, access.ExpiresAt));
    }
}
