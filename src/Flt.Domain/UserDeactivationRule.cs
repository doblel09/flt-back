namespace Flt.Domain;

/// <summary>Quién se puede desactivar (USR-03). Hay un solo administrador en toda la aplicación y nunca se desactiva.</summary>
public static class UserDeactivationRule
{
    public static bool CanDeactivate(Role role) => role switch
    {
        Role.Administrator => false,
        Role.Technician or Role.Salesperson => true,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Decide si este rol se puede desactivar."),
    };
}
