using Flt.Domain;
using Microsoft.AspNetCore.Identity;

namespace Flt.Infrastructure.Identity;

/// <summary>Usuario del panel. Vive en Infrastructure porque extiende una clase de ASP.NET Identity.</summary>
public class User : IdentityUser<Guid>
{
    public string Name { get; set; } = "";

    /// <summary>Fuente de verdad del rol: un usuario, un rol. La pertenencia al rol de Identity se mantiene igual.</summary>
    public Role Role { get; set; }

    /// <summary>Con false la cuenta existe pero no puede entrar (lo aplica el inicio de sesión, requerimiento 003).</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Último intervalo TOTP aceptado. Un código solo vale si su intervalo es posterior a este.</summary>
    public long? LastTotpStep { get; set; }
}
