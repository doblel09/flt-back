namespace Flt.Application.Users;

/// <summary>Usuario del panel tal como lo ve la API. Nunca se devuelve la entidad.</summary>
public sealed record UserDto(Guid Id, string Name, string Email, string Role, bool IsActive);
