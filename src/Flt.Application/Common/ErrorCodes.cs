namespace Flt.Application.Common;

/// <summary>Códigos de error fijos. No se cambian sus valores: los clientes dependen de ellos.</summary>
public static class ErrorCodes
{
    public const string DatabaseUnavailable = "BASE_DATOS_NO_DISPONIBLE";
    public const string NotAuthenticated = "NO_AUTENTICADO";
    public const string AccessDenied = "ACCESO_DENEGADO";
    public const string InvalidCredentials = "CREDENCIALES_INVALIDAS";
    public const string AccountLocked = "CUENTA_BLOQUEADA";
    public const string InvalidCode = "CODIGO_INVALIDO";
    public const string InvalidSession = "SESION_INVALIDA";
    public const string SecondStepAlreadyActive = "SEGUNDO_PASO_YA_ACTIVO";
    public const string InvalidLink = "ENLACE_INVALIDO";
    public const string WeakPassword = "CONTRASENA_DEBIL";
    public const string PasswordsDoNotMatch = "CONTRASENAS_NO_COINCIDEN";
    public const string AdministratorCannotBeDeactivated = "ADMINISTRADOR_NO_DESACTIVABLE";
    public const string UserNotFound = "USUARIO_NO_ENCONTRADO";
    public const string InvalidRequest = "SOLICITUD_INVALIDA";
    public const string TooManyRequests = "DEMASIADAS_SOLICITUDES";
    public const string InternalError = "ERROR_INTERNO";
}
