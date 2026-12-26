namespace Flt.Domain.Orders;

/// <summary>Repair: reparación con visita de evaluación (012). Equipment: compra de equipos con instalación (021). Store: electrónicos que el cliente recoge en un punto (025).</summary>
public enum OrderType { Repair, Equipment, Store }

/// <summary>
/// Reparación: Pending → Confirmed → Evaluated → Closed. Compra de equipos (022): Pending → Confirmed → EnRoute (En camino, con el pago inicial)
/// → Installed (Instalada) → Closed (con saldo cero). Cancelled solo desde Pending o Confirmed.
/// </summary>
public enum OrderStatus { Pending, Confirmed, EnRoute, Installed, Evaluated, Closed, Cancelled }

/// <summary>Por dónde llegó la orden.</summary>
public enum OrderChannel { Web, Chatbot }

public enum PaymentMethod { Cash, Transfer }

public enum PropertyType { House, Apartment, Building }

public enum RepairSymptom { NoRing, NoAudio, DoesNotOpen, NoImage, Other }

/// <summary>Quien pide el servicio. Se reutiliza por correo: una persona con varias órdenes es un solo cliente.</summary>
public sealed class Customer
{
    // Para EF Core.
    private Customer() { }

    public Guid Id { get; private set; }
    public string Name { get; private set; } = "";
    public string Phone { get; private set; } = "";
    public string Email { get; private set; } = "";

    /// <summary>El correo en minúsculas: «Ana@x.com» y «ana@x.com» son la misma persona. Vacío si no dio correo (REP-08).</summary>
    public string NormalizedEmail { get; private set; } = "";

    /// <summary>El celular en solo cifras, para unir al cliente que no dio correo (REP-08). No es único.</summary>
    public string NormalizedPhone { get; private set; } = "";

    public bool HasEmail => Email.Length > 0;

    public static Customer Create(string name, string phone, string email)
    {
        var customer = new Customer { Id = Guid.NewGuid() };
        customer.Update(name, phone, email);
        return customer;
    }

    public void Update(string name, string phone, string email)
    {
        UpdateContact(name, phone);
        Email = email;
        NormalizedEmail = email.ToLowerInvariant();
    }

    /// <summary>Nombre y teléfono; el correo guardado no cambia.</summary>
    public void UpdateContact(string name, string phone)
    {
        Name = name;
        Phone = phone;
        NormalizedPhone = new string(phone.Where(char.IsDigit).ToArray());
    }

    /// <summary>SEG-07, SEG-08: deja de ser una persona identificable. El correo lleva el identificador para no repetirse (es único) y no se puede revertir; el teléfono no queda en ninguna columna.</summary>
    public void Anonymize()
    {
        Name = DataErasure.ErasedName;
        Phone = "";
        NormalizedPhone = "";
        Email = $"borrado-{Id:N}@datos-borrados.invalid";
        NormalizedEmail = Email;
    }
}

/// <summary>La orden: lo que pidió el cliente, dónde, cuánto se cobró y qué aceptó. Los montos se guardan tal cual se calcularon (TAR-05).</summary>
public sealed class Order
{
    // Para EF Core.
    private Order() { }

    public Guid Id { get; private set; }

    /// <summary>Consecutivo visible: 1, 2, 3… se muestra como «0001».</summary>
    public int Number { get; private set; }

    public OrderType Type { get; private set; }
    public OrderStatus Status { get; private set; }
    public OrderChannel Channel { get; private set; }
    public Guid CustomerId { get; private set; }
    public string Address { get; private set; } = "";
    public string City { get; private set; } = "";
    public string? Reference { get; private set; }
    public double Latitude { get; private set; }
    public double Longitude { get; private set; }

    /// <summary>Vacío si no se pudo medir la distancia (TAR-06): la orden queda sin cobro y sin cita.</summary>
    public decimal? DistanceKm { get; private set; }
    public decimal? BaseFee { get; private set; }
    public decimal? DistanceFee { get; private set; }
    public decimal? Total { get; private set; }

    public PaymentMethod PaymentMethod { get; private set; }
    public DateTime TermsAcceptedAtUtc { get; private set; }
    public string TermsVersion { get; private set; } = "";

    /// <summary>Un código al azar para consultar la orden sin cuenta (013). No se puede adivinar.</summary>
    public string TrackingCode { get; private set; } = "";

    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>Cuándo se cerró o se canceló la orden: desde ahí corren los 60 días (SEG-08). Vacío mientras esté abierta.</summary>
    public DateTime? ClosedAtUtc { get; private set; }

    /// <summary>Cuándo se borraron los datos del cliente (SEG-07, SEG-08). Vacío si todavía están.</summary>
    public DateTime? DataErasedAtUtc { get; private set; }

    /// <summary>EQU-05: la existencia de las líneas ya volvió al inventario. Solo vuelve una vez.</summary>
    public bool StockRestored { get; private set; }

    /// <summary>EQU-06: el pago inicial acordado antes de instalar (solo órdenes de equipos). Vacío mientras no se reciba; también evita que dos pagos iniciales a la vez pasen.</summary>
    public decimal? InitialPaymentAmount { get; private set; }

    /// <summary>EQU-07: la factura de la compra, creada al recibir el pago inicial. Sin llave foránea: las facturas se conservan (016).</summary>
    public Guid? InvoiceId { get; private set; }

    /// <summary>TIE-03, TIE-07 (025): el punto donde se recoge una orden de tienda. Vacío en las demás órdenes. Sin llave en el modelo de dominio: el punto solo se desactiva.</summary>
    public Guid? PickupPointId { get; private set; }

    /// <summary>TIE-07: la hora elegida para recoger (UTC). Desde aquí corren las 48 horas; cambiarla reinicia el plazo.</summary>
    public DateTime? PickupAtUtc { get; private set; }

    /// <summary>028.5: el borrador del chatbot del que nació la orden. Vacío en las demás. Único: un borrador da una sola orden. Sin llave: el borrador se borra 5 días después de vencer.</summary>
    public Guid? DraftId { get; private set; }

    /// <summary>028.5: la orden nace de ese borrador (solo antes de guardarla).</summary>
    public void AttachToDraft(Guid draftId) => DraftId = draftId;

    public bool IsEquipment => Type == OrderType.Equipment;

    public bool IsStore => Type == OrderType.Store;

    /// <summary>TIE-07: el momento en que una orden de tienda sin recoger se libera (48 horas después de la hora de recogida).</summary>
    public DateTime? ReleaseAtUtc => PickupAtUtc?.AddHours(StoreOrderRules.ReleaseHours);

    public bool HasInitialPayment => InitialPaymentAmount.HasValue;

    public bool IsOpen => Status is OrderStatus.Pending or OrderStatus.Confirmed or OrderStatus.EnRoute or OrderStatus.Installed or OrderStatus.Evaluated;

    public bool IsDataErased => DataErasedAtUtc.HasValue;

    /// <summary>SEG-07: borra dirección, ciudad, referencia y punto del mapa; la orden conserva número, estado, montos y fechas. Repetir no cambia nada.</summary>
    public void EraseData(DateTime nowUtc)
    {
        if (IsDataErased) return;
        if (IsOpen) throw new InvalidOperationException("No se borran los datos de una orden abierta.");
        Address = "";
        City = "";
        Reference = null;
        Latitude = 0;
        Longitude = 0;
        DataErasedAtUtc = nowUtc;
    }

    /// <summary>La cita se aprobó (o el cliente aceptó otra hora).</summary>
    public void Confirm() => Status = Status == OrderStatus.Pending ? OrderStatus.Confirmed : throw new InvalidOperationException("Solo se confirma una orden pendiente.");

    /// <summary>REP-04: la visita se hizo. No hay cotización en la aplicación.</summary>
    public void Evaluate() => Status = Status == OrderStatus.Confirmed ? OrderStatus.Evaluated : throw new InvalidOperationException("Solo se evalúa una orden confirmada.");

    /// <summary>REP-05: solo se cierra una orden evaluada y con el cobro registrado.</summary>
    public void Close(bool paymentRegistered, DateTime nowUtc)
    {
        if (Status != OrderStatus.Evaluated) throw new InvalidOperationException("Solo se cierra una orden evaluada.");
        if (!paymentRegistered) throw new InvalidOperationException("Falta registrar el pago.");
        Status = OrderStatus.Closed;
        ClosedAtUtc = nowUtc;
    }

    /// <summary>EQU-06: recibe el pago inicial de una compra aprobada, una sola vez. Debe ser mayor que cero y no pasar del total.</summary>
    public void RegisterInitialPayment(decimal amount, Guid invoiceId)
    {
        if (!IsEquipment) throw new InvalidOperationException("Solo una compra de equipos lleva pago inicial.");
        if (Status != OrderStatus.Confirmed) throw new InvalidOperationException("El pago inicial se recibe con la orden aprobada.");
        if (HasInitialPayment) throw new InvalidOperationException("El pago inicial ya se registró.");
        if (Total is not { } total || !EquipmentPaymentRules.IsValidInitialAmount(amount, total)) throw new ArgumentException("El pago inicial debe ser mayor que cero y no pasar del total.", nameof(amount));
        InitialPaymentAmount = amount;
        InvoiceId = invoiceId;
    }

    /// <summary>EQU-06: sin pago inicial, la orden no pasa a En camino.</summary>
    public void MarkEnRoute()
    {
        if (!IsEquipment || Status != OrderStatus.Confirmed) throw new InvalidOperationException("Solo se pone en camino una compra aprobada.");
        if (!HasInitialPayment) throw new InvalidOperationException("Falta el pago inicial.");
        Status = OrderStatus.EnRoute;
    }

    public void MarkInstalled()
    {
        if (!IsEquipment || Status != OrderStatus.EnRoute) throw new InvalidOperationException("Solo se instala una compra que va en camino.");
        Status = OrderStatus.Installed;
    }

    /// <summary>EQU-07: una compra de equipos se cierra instalada y sin saldo.</summary>
    public void CloseEquipment(decimal balance, DateTime nowUtc)
    {
        if (!IsEquipment || Status != OrderStatus.Installed) throw new InvalidOperationException("Solo se cierra una compra instalada.");
        if (balance > 0) throw new InvalidOperationException("Queda saldo por cobrar.");
        Status = OrderStatus.Closed;
        ClosedAtUtc = nowUtc;
    }

    /// <summary>TIE-07: el vendedor cambia el punto o la hora de recogida de una orden de tienda pendiente. El plazo de 48 horas corre desde la hora nueva.</summary>
    public void ChangePickup(Guid pickupPointId, DateTime pickupAtUtc)
    {
        if (!IsStore || Status != OrderStatus.Pending) throw new InvalidOperationException("Solo se cambia la recogida de una orden de tienda pendiente.");
        PickupPointId = pickupPointId;
        PickupAtUtc = pickupAtUtc;
    }

    /// <summary>
    /// TIE-04 (026): el cliente recoge su orden de tienda y se entrega con el pago confirmado. Pasa a Closed (se muestra «Entregada»),
    /// con <see cref="ClosedAtUtc"/>: desde ahí corren los 60 días del borrado y la liberación de las 48 horas ya no la toca.
    /// </summary>
    public void Deliver(bool paymentConfirmed, DateTime nowUtc)
    {
        if (!IsStore || Status != OrderStatus.Pending) throw new InvalidOperationException("Solo se entrega una orden de tienda pendiente.");
        if (!paymentConfirmed) throw new InvalidOperationException("Falta confirmar el pago.");
        Status = OrderStatus.Closed;
        ClosedAtUtc = nowUtc;
    }

    public void Cancel(DateTime nowUtc)
    {
        if (Status is not (OrderStatus.Pending or OrderStatus.Confirmed)) throw new InvalidOperationException("La orden ya no se puede cancelar.");
        Status = OrderStatus.Cancelled;
        ClosedAtUtc = nowUtc;
    }

    /// <summary>021: la orden de equipos no lleva tarifa base (BaseFee 0 si se midió la distancia) y su total es el de las líneas más la distancia.</summary>
    public static Order CreateEquipment(
        Guid id, int number, OrderChannel channel, Guid customerId, string address, string city, string? reference, double latitude, double longitude,
        decimal? distanceKm, decimal? distanceFee, decimal? total, PaymentMethod paymentMethod, string termsVersion, string trackingCode, DateTime nowUtc)
        => new()
        {
            Id = id, Number = number, Type = OrderType.Equipment, Status = OrderStatus.Pending, Channel = channel, CustomerId = customerId,
            Address = address, City = city, Reference = reference, Latitude = latitude, Longitude = longitude,
            DistanceKm = distanceKm, BaseFee = distanceKm is null ? null : 0m, DistanceFee = distanceFee, Total = total, PaymentMethod = paymentMethod,
            TermsAcceptedAtUtc = nowUtc, TermsVersion = termsVersion, TrackingCode = trackingCode, CreatedAtUtc = nowUtc,
        };

    /// <summary>025: la orden de tienda no lleva dirección, ubicación ni distancia: solo el punto y la hora de recogida. Nace Pendiente (esperando la recogida).</summary>
    public static Order CreateStore(
        Guid id, int number, OrderChannel channel, Guid customerId, Guid pickupPointId, DateTime pickupAtUtc, decimal total, PaymentMethod paymentMethod,
        string termsVersion, string trackingCode, DateTime nowUtc)
        => new()
        {
            Id = id, Number = number, Type = OrderType.Store, Status = OrderStatus.Pending, Channel = channel, CustomerId = customerId,
            Address = "", City = "", Total = total, PaymentMethod = paymentMethod, PickupPointId = pickupPointId, PickupAtUtc = pickupAtUtc,
            TermsAcceptedAtUtc = nowUtc, TermsVersion = termsVersion, TrackingCode = trackingCode, CreatedAtUtc = nowUtc,
        };

    public static Order CreateRepair(
        Guid id, int number, OrderChannel channel, Guid customerId, string address, string city, string? reference, double latitude, double longitude,
        decimal? distanceKm, decimal? baseFee, decimal? distanceFee, decimal? total, PaymentMethod paymentMethod, string termsVersion, string trackingCode, DateTime nowUtc)
        => new()
        {
            Id = id, Number = number, Type = OrderType.Repair, Status = OrderStatus.Pending, Channel = channel, CustomerId = customerId,
            Address = address, City = city, Reference = reference, Latitude = latitude, Longitude = longitude,
            DistanceKm = distanceKm, BaseFee = baseFee, DistanceFee = distanceFee, Total = total, PaymentMethod = paymentMethod,
            TermsAcceptedAtUtc = nowUtc, TermsVersion = termsVersion, TrackingCode = trackingCode, CreatedAtUtc = nowUtc,
        };
}

/// <summary>
/// Una línea de la orden de equipos (021): el producto, cuántas unidades, el precio del momento y el nombre tal como se vio.
/// Cambiar el producto después no cambia lo que el cliente ordenó.
/// </summary>
public sealed class OrderLine
{
    // Para EF Core.
    private OrderLine() { }

    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public Guid ProductId { get; private set; }
    public string ProductName { get; private set; } = "";
    public int Quantity { get; private set; }

    /// <summary>En pesos dominicanos, por unidad, al momento de ordenar.</summary>
    public decimal UnitPrice { get; private set; }

    /// <summary>Minutos de instalación por unidad al momento de ordenar.</summary>
    public int InstallMinutes { get; private set; }

    public decimal Subtotal => UnitPrice * Quantity;

    public static OrderLine Create(Guid orderId, Guid productId, string productName, int quantity, decimal unitPrice, int installMinutes)
        => new() { Id = Guid.NewGuid(), OrderId = orderId, ProductId = productId, ProductName = productName, Quantity = quantity, UnitPrice = unitPrice, InstallMinutes = installMinutes };
}

/// <summary>Lo propio de una reparación: marca, modelo, síntomas y tipo de inmueble. Una por orden.</summary>
public sealed class RepairRequest
{
    // Para EF Core.
    private RepairRequest() { }

    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }

    /// <summary>La marca de la lista; vacía si el cliente eligió «Otra».</summary>
    public Guid? BrandId { get; private set; }

    /// <summary>El nombre de la marca tal como se vio al pedir (o lo que escribió el cliente en «Otra»).</summary>
    public string BrandName { get; private set; } = "";

    public string? Model { get; private set; }

    /// <summary>Los síntomas separados por coma, con el nombre de cada <see cref="RepairSymptom"/>.</summary>
    public string Symptoms { get; private set; } = "";

    public string? Description { get; private set; }
    public PropertyType PropertyType { get; private set; }

    /// <summary>CAP-05: los apartamentos del edificio (1 a 999). Solo con tipo Edificio; vacío si el cliente no lo dijo.</summary>
    public int? ApartmentCount { get; private set; }

    public IReadOnlyList<RepairSymptom> SymptomList => Symptoms.Length == 0 ? [] : Symptoms.Split(',').Select(Enum.Parse<RepairSymptom>).ToList();

    /// <summary>SEG-07: el texto libre que escribió el cliente se borra; la marca, el modelo y los síntomas elegidos se conservan.</summary>
    public void EraseFreeText() => Description = null;

    public static RepairRequest Create(Guid orderId, Guid? brandId, string brandName, string? model, IEnumerable<RepairSymptom> symptoms, string? description, PropertyType propertyType, int? apartmentCount = null)
        => new()
        {
            Id = Guid.NewGuid(), OrderId = orderId, BrandId = brandId, BrandName = brandName, Model = model,
            Symptoms = string.Join(',', symptoms), Description = description, PropertyType = propertyType, ApartmentCount = apartmentCount,
        };
}

/// <summary>Una nota del equipo sobre la orden. Interna: nunca sale en el seguimiento del cliente (REP-04).</summary>
public sealed class OrderNote
{
    // Para EF Core.
    private OrderNote() { }

    public const int MaxLength = 1000;

    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public string Text { get; private set; } = "";

    /// <summary>Quién la escribió, con el nombre tal como era entonces.</summary>
    public Guid? AuthorId { get; private set; }
    public string AuthorName { get; private set; } = "";
    public DateTime CreatedAtUtc { get; private set; }

    public static string? Clean(string? text)
    {
        var value = text?.Trim();
        return string.IsNullOrEmpty(value) || value.Length > MaxLength ? null : value;
    }

    public static OrderNote Create(Guid orderId, string text, Guid? authorId, string authorName, DateTime nowUtc)
        => new() { Id = Guid.NewGuid(), OrderId = orderId, Text = text, AuthorId = authorId, AuthorName = authorName, CreatedAtUtc = nowUtc };
}

/// <summary>El cobro de una orden (REP-05). El efectivo se registra al recibirlo; verificar comprobantes llega con 026.</summary>
public sealed class Payment
{
    // Para EF Core.
    private Payment() { }

    public Guid Id { get; private set; }
    /// <summary>La orden cuya visita se cobra. Vacío si es el abono de una factura.</summary>
    public Guid? OrderId { get; private set; }

    /// <summary>La factura a la que se abona (015). Vacío si es el cobro de una orden.</summary>
    public Guid? InvoiceId { get; private set; }

    /// <summary>En pesos dominicanos.</summary>
    public decimal Amount { get; private set; }
    public PaymentMethod Method { get; private set; }
    public Guid? RegisteredById { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>026: el comprobante aprobado que originó este pago por transferencia. Una sola vez por comprobante. Sin llave foránea: el pago se conserva aunque se borre el comprobante (016).</summary>
    public Guid? ProofId { get; private set; }

    /// <summary>TIE-03, TIE-04 (026): el pago por transferencia de una orden de tienda, por el total, al aprobar su comprobante.</summary>
    public static Payment CreateFromProof(Guid orderId, Guid proofId, decimal amount, Guid? registeredById, DateTime nowUtc)
    {
        if (amount <= 0) throw new ArgumentException("El monto debe ser mayor que cero.");
        return new Payment { Id = Guid.NewGuid(), OrderId = orderId, ProofId = proofId, Amount = amount, Method = PaymentMethod.Transfer, RegisteredById = registeredById, CreatedAtUtc = nowUtc };
    }

    /// <summary>EQU-06, EQU-07: un pago de la compra de equipos, que es de la orden y a la vez un abono de su factura.</summary>
    public static Payment CreateForOrderAndInvoice(Guid orderId, Guid invoiceId, decimal amount, PaymentMethod method, Guid? registeredById, DateTime nowUtc)
    {
        if (amount <= 0) throw new ArgumentException("El monto debe ser mayor que cero.");
        return new Payment { Id = Guid.NewGuid(), OrderId = orderId, InvoiceId = invoiceId, Amount = amount, Method = method, RegisteredById = registeredById, CreatedAtUtc = nowUtc };
    }

    public static Payment Create(Guid orderId, decimal amount, PaymentMethod method, Guid? registeredById, DateTime nowUtc)
    {
        if (amount <= 0) throw new ArgumentException("El monto debe ser mayor que cero.");
        return new Payment { Id = Guid.NewGuid(), OrderId = orderId, Amount = amount, Method = method, RegisteredById = registeredById, CreatedAtUtc = nowUtc };
    }

    /// <summary>FAC-06: un abono a una factura.</summary>
    public static Payment CreateForInvoice(Guid invoiceId, decimal amount, PaymentMethod method, Guid? registeredById, DateTime nowUtc)
    {
        if (amount <= 0) throw new ArgumentException("El monto debe ser mayor que cero.");
        return new Payment { Id = Guid.NewGuid(), InvoiceId = invoiceId, Amount = amount, Method = method, RegisteredById = registeredById, CreatedAtUtc = nowUtc };
    }
}

/// <summary>Las reglas del borrado de datos del cliente (SEG-07, SEG-08).</summary>
public static class DataErasure
{
    /// <summary>Los datos de una orden se borran a los 60 días de cerrarla o cancelarla.</summary>
    public const int RetentionDays = 60;

    public const string ErasedName = "Cliente eliminado";

    public static readonly TimeSpan Retention = TimeSpan.FromDays(RetentionDays);

    /// <summary>SEG-08: ya cumplió los 60 días desde que se cerró o canceló y todavía conserva sus datos. A los 59 días, no.</summary>
    public static bool IsDueForAutomaticErasure(OrderStatus status, DateTime? closedAtUtc, DateTime? erasedAtUtc, DateTime nowUtc)
    {
        if (erasedAtUtc is not null) return false;
        if (status is not (OrderStatus.Closed or OrderStatus.Cancelled)) return false;
        return closedAtUtc is { } closed && nowUtc - closed >= Retention;
    }
}

/// <summary>Las cuentas del pago inicial y del saldo de una compra de equipos (EQU-06, EQU-07).</summary>
public static class EquipmentPaymentRules
{
    /// <summary>Mayor que cero, hasta dos decimales y sin pasar del total de la orden.</summary>
    public static bool IsValidInitialAmount(decimal amount, decimal total) => amount > 0 && amount <= total && decimal.Round(amount, 2) == amount;

    /// <summary>El resto: mayor que cero, hasta dos decimales y sin pasar del saldo.</summary>
    public static bool IsValidBalancePayment(decimal amount, decimal balance) => amount > 0 && amount <= balance && decimal.Round(amount, 2) == amount;
}
