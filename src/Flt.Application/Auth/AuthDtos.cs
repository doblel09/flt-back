using System.Text.Json.Serialization;
using Flt.Application.Users;

namespace Flt.Application.Auth;

public sealed record LoginRequest(string? Email, string? Password);

public sealed record SecondStepRequest(string? Code);

/// <summary>Lo que falta después de una contraseña correcta.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LoginStep
{
    /// <summary>Todavía no tiene app autenticadora: debe darla de alta.</summary>
    EnrollSecondStep,

    /// <summary>Ya la tiene: debe escribir el código.</summary>
    VerifySecondStep,
}

public sealed record LoginResultDto(LoginStep Step);

public sealed record EnrollmentDto(string SecretKey, string AuthenticatorUri);

/// <summary>El usuario de la sesión. Los tokens viajan solo en cookies, nunca aquí.</summary>
public sealed record SessionDto(UserDto User, DateTimeOffset ExpiresAt);
