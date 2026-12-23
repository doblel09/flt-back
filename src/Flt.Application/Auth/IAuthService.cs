namespace Flt.Application.Auth;

public sealed record LoginOutcome(LoginStep Step, IssuedToken PendingToken);

public sealed record SessionTokens(IssuedToken Access, IssuedToken Refresh, SessionDto Session);

public interface IAuthService
{
    Task<AuthResult<LoginOutcome>> LoginAsync(LoginRequest request, CancellationToken cancellationToken);

    Task<AuthResult<EnrollmentDto>> BeginEnrollmentAsync(string? pendingToken, CancellationToken cancellationToken);

    Task<AuthResult<SessionTokens>> ConfirmEnrollmentAsync(string? pendingToken, SecondStepRequest request, CancellationToken cancellationToken);

    Task<AuthResult<SessionTokens>> VerifySecondStepAsync(string? pendingToken, SecondStepRequest request, CancellationToken cancellationToken);

    Task<AuthResult<SessionTokens>> RefreshAsync(string? refreshToken, CancellationToken cancellationToken);

    Task LogoutAsync(Guid sessionId, CancellationToken cancellationToken);

    Task<AuthResult<SessionDto>> GetSessionAsync(Guid userId, DateTimeOffset expiresAt, CancellationToken cancellationToken);
}
