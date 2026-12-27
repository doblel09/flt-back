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
    public const string InvalidState = "ESTADO_INVALIDO";
    public const string NoProposal = "SIN_PROPUESTA";
    public const string ProposalExpired = "PROPUESTA_VENCIDA";
    public const string TooLateToCancel = "CANCELACION_FUERA_DE_PLAZO";
    public const string PaymentRequired = "PAGO_REQUERIDO";
    public const string NoAppointment = "SIN_CITA";
    public const string OrderNotFound = "ORDEN_NO_ENCONTRADA";
    public const string OutOfZone = "FUERA_DE_COBERTURA";
    public const string NoFile = "ARCHIVO_FALTANTE";
    public const string FileTooLarge = "ARCHIVO_DEMASIADO_GRANDE";
    public const string InvalidFile = "ARCHIVO_INVALIDO";
    public const string FileNotFound = "ARCHIVO_NO_ENCONTRADO";
    public const string StorageUnavailable = "ALMACENAMIENTO_NO_DISPONIBLE";
    public const string SlotUnavailable = "HORA_NO_DISPONIBLE";
    public const string HoldNotFound = "APARTADO_NO_ENCONTRADO";
    public const string InvalidSlot = "HORA_INVALIDA";
    public const string InvalidLocation = "UBICACION_INVALIDA";
    public const string OverlappingBlocks = "BLOQUES_CRUZADOS";
    public const string InvalidEndTime = "HORA_FINAL_INVALIDA";
    public const string InvalidBlock = "BLOQUE_INVALIDO";
    public const string DateOutOfRange = "FECHA_FUERA_DE_RANGO";
    public const string InvalidRange = "RANGO_INVALIDO";
    public const string ConfirmationRequired = "CONFIRMACION_REQUERIDA";
    public const string InvalidRates = "TARIFA_INVALIDA";
    public const string InvalidBrand = "MARCA_INVALIDA";
    public const string ReservedBrand = "MARCA_RESERVADA";
    public const string DuplicateBrand = "MARCA_DUPLICADA";
    public const string BrandNotFound = "MARCA_NO_ENCONTRADA";
    public const string InvalidBusiness = "NEGOCIO_INVALIDO";
    public const string InvalidBankAccount = "CUENTA_INVALIDA";
    public const string BankAccountNotFound = "CUENTA_NO_ENCONTRADA";
    public const string InvalidInvoice = "FACTURA_INVALIDA";
    public const string InvoiceNotFound = "FACTURA_NO_ENCONTRADA";
    public const string InvoiceNotEditable = "FACTURA_NO_EDITABLE";
    public const string InvalidPayment = "PAGO_INVALIDO";
    public const string ReasonRequired = "MOTIVO_REQUERIDO";
    public const string InvalidWarranty = "GARANTIA_INVALIDA";
    public const string ProductNotFound = "PRODUCTO_NO_ENCONTRADO";
    public const string InvalidProduct = "PRODUCTO_INVALIDO";
    public const string InsufficientStock = "EXISTENCIA_INSUFICIENTE";
    public const string OrderOpen = "ORDEN_ABIERTA";
    public const string InitialPaymentRequired = "PAGO_INICIAL_REQUERIDO";
    public const string BalancePending = "SALDO_PENDIENTE";
    public const string ProductWithoutInstallation = "PRODUCTO_SIN_INSTALACION";
    public const string InvalidPickupPoint = "PUNTO_INVALIDO";
    public const string PickupPointNotFound = "PUNTO_NO_ENCONTRADO";
    public const string ProofNotFound = "COMPROBANTE_NO_ENCONTRADO";
    public const string InvalidApiKey = "CLAVE_INVALIDA";
    public const string InvalidApiKeyName = "CLAVE_NOMBRE_INVALIDO";
    public const string ApiKeyLimitReached = "CLAVES_ACTIVAS_MAXIMAS";
    public const string ApiKeyNotFound = "CLAVE_NO_ENCONTRADA";
    public const string ConversationRequired = "CONVERSACION_REQUERIDA";
    public const string DraftFieldNotAllowed = "BORRADOR_CAMPO_NO_PERMITIDO";
    public const string DraftPersonalData = "BORRADOR_DATOS_PERSONALES";
    public const string DraftInvalidDay = "BORRADOR_DIA_INVALIDO";
    public const string DraftInvalidPhotos = "BORRADOR_FOTOS_INVALIDAS";
    public const string DraftLimitReached = "BORRADORES_ABIERTOS_MAXIMOS";
    public const string UnclaimedPhotosLimitReached = "FOTOS_SIN_RECLAMAR_MAXIMAS";
    public const string DraftKeyReused = "BORRADOR_CODIGO_REPETIDO";
    public const string DraftLinkInvalid = "ENLACE_NO_VALIDO";
    public const string DraftNotFound = "BORRADOR_NO_ENCONTRADO";
    public const string NoticeNotFound = "AVISO_NO_ENCONTRADO";

    /// <summary>028.9 (END-07): un visitante ya tiene el máximo de horas apartadas en el área.</summary>
    public const string HoldLimitReached = "APARTADOS_MAXIMOS";

    /// <summary>028.95 (APD-01): una dirección ya tiene el máximo de apartados vigentes en el área.</summary>
    public const string HoldAddressLimitReached = "APARTADOS_DIRECCION_MAXIMOS";

    /// <summary>028.9 (END-08): demasiadas subidas anónimas de fotos en una hora.</summary>
    public const string UploadsTooMany = "SUBIDAS_DEMASIADAS";
}
