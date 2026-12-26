namespace Flt.Application.Emails;

/// <summary>Los datos de un correo. Cada plantilla recibe solo los de su modelo (COR-01).</summary>
public interface IEmailModel
{
    /// <summary>Nombres de los datos obligatorios que faltan. Si hay alguno, el correo no se genera.</summary>
    IReadOnlyList<string> MissingFields();
}

/// <summary>«Crea tu contraseña»: el enlace llega ya armado (se genera al enviar y no se guarda).</summary>
public sealed record CreatePasswordModel : IEmailModel
{
    /// <summary>Si no hay nombre, el correo no lleva saludo.</summary>
    public string? Name { get; init; }

    public required string Link { get; init; }

    public required TimeSpan ValidFor { get; init; }

    public IReadOnlyList<string> MissingFields()
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(Link)) missing.Add(nameof(Link));
        if (ValidFor <= TimeSpan.Zero) missing.Add(nameof(ValidFor));
        return missing;
    }
}

/// <summary>«Tu contraseña cambió»: avisa del cambio, con la fecha, y de que se cerraron las sesiones.</summary>
public sealed record PasswordChangedModel : IEmailModel
{
    public string? Name { get; init; }

    public required DateTimeOffset ChangedAt { get; init; }

    public IReadOnlyList<string> MissingFields()
        => ChangedAt == default ? [nameof(ChangedAt)] : [];
}

/// <summary>«Recibimos tu solicitud»: va al cliente al crear la orden (diseño correo-orden-recibida).</summary>
public sealed record OrderReceivedModel : IEmailModel
{
    public string? Name { get; init; }

    public required string OrderNumber { get; init; }

    public required string Service { get; init; }

    /// <summary>«Miércoles 23, 11:00 a. m.». Vacía si la orden quedó sin cita (no se pudo medir la distancia).</summary>
    public string? Appointment { get; init; }

    public required string Address { get; init; }

    /// <summary>«RD$1,420». Vacío si no hubo cobro.</summary>
    public string? Total { get; init; }

    /// <summary>021: una compra de equipos no se paga después de recibir la visita; el pago inicial se acuerda después.</summary>
    public bool IsEquipment { get; init; }

    /// <summary>025: una orden de tienda se recoge en un punto: no lleva dirección ni visita; trae el punto, la hora y la forma de pago.</summary>
    public bool IsStore { get; init; }

    /// <summary>025: «Punto Ficticio, Calle 1 #2».</summary>
    public string? PickupPoint { get; init; }

    /// <summary>025: «Jueves 12, 10:00 a. m.».</summary>
    public string? PickupAt { get; init; }

    /// <summary>025: «Efectivo al recoger» o «Transferencia».</summary>
    public string? Payment { get; init; }

    /// <summary>028.5 (BOR-09): «Chatbot» si la orden nació de un borrador del chatbot, «Web» si la hizo el cliente en la página. Vacío no muestra la fila.</summary>
    public string? Channel { get; init; }

    /// <summary>028.7 (CAP-07): los apartamentos del edificio de una reparación. Vacío no muestra la fila.</summary>
    public int? ApartmentCount { get; init; }

    /// <summary>El enlace para ver la orden (013), armado con el código de seguimiento.</summary>
    public required string OrderLink { get; init; }

    public IReadOnlyList<string> MissingFields()
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(OrderNumber)) missing.Add(nameof(OrderNumber));
        if (string.IsNullOrWhiteSpace(Service)) missing.Add(nameof(Service));
        if (IsStore)
        {
            if (string.IsNullOrWhiteSpace(PickupPoint)) missing.Add(nameof(PickupPoint));
            if (string.IsNullOrWhiteSpace(PickupAt)) missing.Add(nameof(PickupAt));
        }
        else if (string.IsNullOrWhiteSpace(Address))
        {
            missing.Add(nameof(Address));
        }

        if (string.IsNullOrWhiteSpace(OrderLink)) missing.Add(nameof(OrderLink));
        return missing;
    }
}

/// <summary>«Tu cita»: avisa al cliente que el negocio aprobó, rechazó o propuso otra hora (CIT-07).</summary>
public sealed record AppointmentUpdatedModel : IEmailModel
{
    public string? Name { get; init; }

    public required string OrderNumber { get; init; }

    /// <summary>Approved, Rejected o Proposed.</summary>
    public required string Kind { get; init; }

    /// <summary>La hora de la cita (o la propuesta): «Jueves 24, 2:00 p. m.».</summary>
    public required string Appointment { get; init; }

    /// <summary>En una propuesta, la hora que se pidió y no podemos atender.</summary>
    public string? RequestedAppointment { get; init; }

    /// <summary>El motivo, si se rechazó.</summary>
    public string? Reason { get; init; }

    public required string OrderLink { get; init; }

    public IReadOnlyList<string> MissingFields()
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(OrderNumber)) missing.Add(nameof(OrderNumber));
        if (string.IsNullOrWhiteSpace(Kind)) missing.Add(nameof(Kind));
        if (string.IsNullOrWhiteSpace(Appointment)) missing.Add(nameof(Appointment));
        if (string.IsNullOrWhiteSpace(OrderLink)) missing.Add(nameof(OrderLink));
        return missing;
    }
}

/// <summary>«Nueva solicitud»: avisa al técnico para que apruebe la cita o coordine una orden sin cita.</summary>
public sealed record NewOrderModel : IEmailModel
{
    public required string OrderNumber { get; init; }

    public required string CustomerName { get; init; }

    public required string Phone { get; init; }

    public required string Brand { get; init; }

    public required string Symptoms { get; init; }

    /// <summary>021: en una compra de equipos, los equipos pedidos («2 × Videoportero»). Con ello el correo no muestra marca ni síntomas.</summary>
    public string? Equipment { get; init; }

    /// <summary>025: una orden de tienda no lleva dirección: el vendedor ve el punto y la hora de recogida.</summary>
    public bool IsStore { get; init; }

    public string? PickupPoint { get; init; }

    public string? PickupAt { get; init; }

    public string? Payment { get; init; }

    public required string Address { get; init; }

    public string? Appointment { get; init; }

    public string? Total { get; init; }

    /// <summary>028.7 (CAP-07): los apartamentos del edificio de una reparación. Vacío no muestra la fila.</summary>
    public int? ApartmentCount { get; init; }

    public required string PanelLink { get; init; }

    public IReadOnlyList<string> MissingFields()
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(OrderNumber)) missing.Add(nameof(OrderNumber));
        if (string.IsNullOrWhiteSpace(CustomerName)) missing.Add(nameof(CustomerName));
        if (string.IsNullOrWhiteSpace(Phone)) missing.Add(nameof(Phone));
        if (!IsStore && string.IsNullOrWhiteSpace(Address)) missing.Add(nameof(Address));
        if (IsStore && string.IsNullOrWhiteSpace(PickupAt)) missing.Add(nameof(PickupAt));
        if (string.IsNullOrWhiteSpace(PanelLink)) missing.Add(nameof(PanelLink));
        return missing;
    }
}

/// <summary>«Liberamos tu orden»: avisa al cliente que su orden de tienda se canceló porque no la recogió a tiempo (TIE-07).</summary>
public sealed record StoreOrderReleasedModel : IEmailModel
{
    public string? Name { get; init; }

    public required string OrderNumber { get; init; }

    /// <summary>La hora en que debía recoger: «Jueves 12, 10:00 a. m.».</summary>
    public required string PickupAt { get; init; }

    public required string PickupPoint { get; init; }

    /// <summary>Lo que había pedido: «2 × Teléfono de prueba».</summary>
    public required string Products { get; init; }

    public IReadOnlyList<string> MissingFields()
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(OrderNumber)) missing.Add(nameof(OrderNumber));
        if (string.IsNullOrWhiteSpace(PickupAt)) missing.Add(nameof(PickupAt));
        if (string.IsNullOrWhiteSpace(PickupPoint)) missing.Add(nameof(PickupPoint));
        if (string.IsNullOrWhiteSpace(Products)) missing.Add(nameof(Products));
        return missing;
    }
}

/// <summary>Un modelo cuyo correo lleva un archivo adjunto.</summary>
public interface IHasEmailAttachment
{
    EmailAttachment? Attachment { get; }
}

/// <summary>«Tu factura»: va al cliente con el PDF adjunto y los datos del negocio (FAC-09). La dirección completa va solo en el PDF.</summary>
public sealed record InvoiceIssuedModel : IEmailModel, IHasEmailAttachment
{
    public string? Name { get; init; }

    public required string InvoiceNumber { get; init; }

    /// <summary>«RD$3,580».</summary>
    public required string Total { get; init; }

    /// <summary>El saldo pendiente («RD$1,580»); vacío si ya está pagada.</summary>
    public string? Balance { get; init; }

    public required string BusinessName { get; init; }

    public string? BusinessEmail { get; init; }

    public string? BusinessPhone { get; init; }

    public EmailAttachment? Attachment { get; init; }

    public IReadOnlyList<string> MissingFields()
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(InvoiceNumber)) missing.Add(nameof(InvoiceNumber));
        if (string.IsNullOrWhiteSpace(Total)) missing.Add(nameof(Total));
        if (string.IsNullOrWhiteSpace(BusinessName)) missing.Add(nameof(BusinessName));
        if (Attachment is null || Attachment.Content.Length == 0) missing.Add(nameof(Attachment));
        return missing;
    }
}

/// <summary>«Comprobante recibido»: avisa al equipo del área que el cliente subió su comprobante de transferencia para que lo verifique (TIE-03).</summary>
public sealed record ProofReceivedModel : IEmailModel
{
    public required string OrderNumber { get; init; }

    public required string CustomerName { get; init; }

    public required string Service { get; init; }

    /// <summary>«RD$37,000».</summary>
    public string? Total { get; init; }

    public required string PanelLink { get; init; }

    public IReadOnlyList<string> MissingFields()
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(OrderNumber)) missing.Add(nameof(OrderNumber));
        if (string.IsNullOrWhiteSpace(CustomerName)) missing.Add(nameof(CustomerName));
        if (string.IsNullOrWhiteSpace(Service)) missing.Add(nameof(Service));
        if (string.IsNullOrWhiteSpace(PanelLink)) missing.Add(nameof(PanelLink));
        return missing;
    }
}
