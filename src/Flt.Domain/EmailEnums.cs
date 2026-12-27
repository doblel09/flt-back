namespace Flt.Domain;

/// <summary>Plantillas de correo que existen. Cada una tiene su modelo en Flt.Application.Emails.</summary>
public enum EmailTemplate
{
    CreatePassword,
    PasswordChanged,
    OrderReceived,
    NewOrder,
    AppointmentUpdated,
    InvoiceIssued,
    StoreOrderReleased,
    ProofReceived,
}

public enum EmailStatus
{
    Pending,
    Sent,
    Failed,
}

/// <summary>Por qué no salió un correo. La API lo traduce a una frase para la persona; el detalle técnico va solo al registro del servidor.</summary>
public enum EmailFailureReason
{
    ProviderUnavailable,
    AddressRejected,
    MissingData,
    Unknown,
}

/// <summary>Qué registro originó el correo. Hoy solo un usuario; más adelante, una orden o una factura.</summary>
public enum EmailReferenceType
{
    User,
    Order,
    Invoice,
}
