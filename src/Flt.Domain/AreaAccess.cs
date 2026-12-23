namespace Flt.Domain;

/// <summary>USR-02: qué rol entra a qué área. Lo que no está listado, se niega.</summary>
public static class AreaAccess
{
    public static bool CanAccess(Role role, Area area) => (role, area) switch
    {
        (Role.Administrator, Area.Intercom) => true,
        (Role.Administrator, Area.Electronics) => true,
        (Role.Technician, Area.Intercom) => true,
        (Role.Salesperson, Area.Electronics) => true,
        _ => false,
    };
}
