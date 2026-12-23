using System.ComponentModel.DataAnnotations;

namespace Flt.Application.Passwords;

public sealed record RequestPasswordLinkRequest(string? Email);

public sealed record SetPasswordRequest(string? Token, string? NewPassword, string? ConfirmPassword);

/// <summary>El estado es obligatorio: un cuerpo sin él es un error, no un «desactivar» por omisión.</summary>
public sealed record SetUserStatusRequest([Required] bool? IsActive);

/// <summary>Una fila de la lista de usuarios de Ajustes. <c>IsCurrent</c> marca a quien hace la petición.</summary>
public sealed record UserListItemDto(Guid Id, string Name, string Email, string Role, bool IsActive, bool IsCurrent);
