namespace Flt.Application.Common;

/// <summary>Códigos de error fijos. No se cambian sus valores: los clientes dependen de ellos.</summary>
public static class ErrorCodes
{
    public const string DatabaseUnavailable = "BASE_DATOS_NO_DISPONIBLE";
    public const string NotAuthenticated = "NO_AUTENTICADO";
    public const string AccessDenied = "ACCESO_DENEGADO";
}
