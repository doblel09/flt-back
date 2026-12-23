namespace Flt.Domain.Invoices;

/// <summary>Los datos del negocio que la factura congela al emitirse.</summary>
public sealed record BusinessSnapshot(string Name, string? Email, string? Phone, string? Address);

/// <summary>
/// Una factura. Nace borrador, sin número; al emitirse recibe su número y congela datos, precios y garantía (FAC-05).
/// Solo el borrador se edita. Anular conserva el número (FAC-07).
/// </summary>
public sealed class Invoice
{
    public const int MaxReasonLength = 300;

    // Para EF Core.
    private Invoice() { }

    public Guid Id { get; private set; }

    /// <summary>Vacío mientras es borrador.</summary>
    public int? Number { get; private set; }

    public InvoiceType Type { get; private set; }
    public InvoiceStatus Status { get; private set; }

    /// <summary>La orden de la que viene, si viene de una.</summary>
    public Guid? OrderId { get; private set; }

    public Guid? CustomerId { get; private set; }

    // El cliente tal como se vio al facturar: la factura se conserva aunque el cliente se borre a los 60 días.
    public string? CustomerName { get; private set; }
    public string? CustomerEmail { get; private set; }
    public string? CustomerPhone { get; private set; }

    public decimal Subtotal { get; private set; }

    /// <summary>La distancia de la compra de equipos (FAC-03).</summary>
    public decimal TravelFee { get; private set; }
    public decimal Discount { get; private set; }

    /// <summary>La visita de evaluación ya pagada, descontada completa (FAC-04).</summary>
    public decimal EvaluationDiscount { get; private set; }
    public decimal Total { get; private set; }

    /// <summary>Lo cobrado hasta ahora. También cuida que dos pagos a la vez no pasen del saldo.</summary>
    public decimal PaidAmount { get; private set; }

    /// <summary>El usuario quiere la garantía de su tipo (GAR-01).</summary>
    public bool IncludeWarranty { get; private set; }

    // Congelados al emitir (GAR-02, FAC-05).
    public string? WarrantyTitle { get; private set; }
    public string? WarrantyText { get; private set; }
    public string? BusinessName { get; private set; }
    public string? BusinessEmail { get; private set; }
    public string? BusinessPhone { get; private set; }
    public string? BusinessAddress { get; private set; }

    /// <summary>FAC-08: esta factura ya bajó la existencia de sus productos del catálogo. Solo pasa al emitir una factura en blanco; una creada desde una orden no descuenta.</summary>
    public bool InventoryDeducted { get; private set; }

    public string? VoidReason { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? IssuedAtUtc { get; private set; }
    public DateTime? VoidedAtUtc { get; private set; }

    public decimal Balance => Total - PaidAmount;

    public static Invoice CreateDraft(Guid id, InvoiceType type, Guid? orderId, DateTime nowUtc)
        => new() { Id = id, Type = type, Status = InvoiceStatus.Draft, OrderId = orderId, CreatedAtUtc = nowUtc };

    /// <summary>Guarda lo que el usuario escribió y lo que el servidor calculó. Solo el borrador.</summary>
    public void SaveDraft(Guid? customerId, string? customerName, string? customerEmail, string? customerPhone,
        decimal subtotal, decimal travelFee, decimal discount, decimal evaluationDiscount, bool includeWarranty)
    {
        if (Status != InvoiceStatus.Draft) throw new InvalidOperationException("Solo se edita un borrador.");
        CustomerId = customerId;
        CustomerName = customerName;
        CustomerEmail = customerEmail;
        CustomerPhone = customerPhone;
        Subtotal = subtotal;
        TravelFee = travelFee;
        Discount = discount;
        EvaluationDiscount = evaluationDiscount;
        Total = InvoiceMath.Total(subtotal, travelFee, discount, evaluationDiscount);
        IncludeWarranty = includeWarranty;
    }

    /// <summary>FAC-05: asigna el número y congela el cliente, el negocio y la garantía.</summary>
    public void Issue(int number, Guid? customerId, BusinessSnapshot business, string warrantyTitle, string warrantyText, DateTime nowUtc)
    {
        if (Status != InvoiceStatus.Draft) throw new InvalidOperationException("Solo se emite un borrador.");
        Number = number;
        CustomerId = customerId;
        BusinessName = business.Name;
        BusinessEmail = business.Email;
        BusinessPhone = business.Phone;
        BusinessAddress = business.Address;
        WarrantyTitle = warrantyTitle;
        WarrantyText = warrantyText;
        IssuedAtUtc = nowUtc;
        Status = InvoiceMath.StatusFor(Total, PaidAmount);
    }

    /// <summary>FAC-08: marca que la existencia ya bajó. Solo una vez, y solo en una factura emitida.</summary>
    public void MarkInventoryDeducted()
    {
        if (InventoryDeducted) throw new InvalidOperationException("La existencia ya se descontó.");
        InventoryDeducted = true;
    }

    /// <summary>FAC-06: suma un pago y pasa a Pago parcial o Pagada. No puede pasar del saldo.</summary>
    public void ApplyPayment(decimal amount)
    {
        if (Status is not (InvoiceStatus.Issued or InvoiceStatus.PartiallyPaid)) throw new InvalidOperationException("Esta factura no recibe pagos.");
        if (amount <= 0 || amount > Balance) throw new InvalidOperationException("El monto no cabe en el saldo.");
        PaidAmount += amount;
        Status = InvoiceMath.StatusFor(Total, PaidAmount);
    }

    /// <summary>FAC-07: anula con un motivo; el número se conserva.</summary>
    public void Void(string? reason, DateTime nowUtc)
    {
        var clean = reason?.Trim();
        if (string.IsNullOrEmpty(clean) || clean.Length > MaxReasonLength) throw new ArgumentException("Falta el motivo de la anulación.", nameof(reason));
        if (Status == InvoiceStatus.Voided) throw new InvalidOperationException("La factura ya está anulada.");
        VoidReason = clean;
        VoidedAtUtc = nowUtc;
        Status = InvoiceStatus.Voided;
    }
}

/// <summary>Una línea de la factura: en blanco (<see cref="ProductId"/> vacío, nunca toca el inventario) o de un producto del catálogo (020), con su nombre y precio congelados.</summary>
public sealed class InvoiceLine
{
    public const int MaxDescriptionLength = 200;
    public const int MaxQuantity = 9999;
    public const int MaxLines = 50;

    // Para EF Core.
    private InvoiceLine() { }

    public Guid Id { get; private set; }
    public Guid InvoiceId { get; private set; }
    public int Position { get; private set; }
    public string Description { get; private set; } = "";
    public int Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }

    /// <summary>El producto del catálogo, si la línea viene de uno. Nunca se borra un producto: se desactiva.</summary>
    public Guid? ProductId { get; private set; }

    public decimal Total => Quantity * UnitPrice;

    public static bool IsValid(string? description, int? quantity, decimal? unitPrice)
    {
        var text = description?.Trim() ?? "";
        return text.Length is > 0 and <= MaxDescriptionLength
            && quantity is >= 1 and <= MaxQuantity
            && unitPrice is { } price && InvoiceMath.IsMoney(price);
    }

    public static InvoiceLine Create(Guid invoiceId, int position, string description, int quantity, decimal unitPrice)
        => new() { Id = Guid.NewGuid(), InvoiceId = invoiceId, Position = position, Description = description.Trim(), Quantity = quantity, UnitPrice = unitPrice };

    /// <summary>Una línea del catálogo: el nombre y el precio son los del producto en este momento.</summary>
    public static InvoiceLine CreateFromProduct(Guid invoiceId, int position, Guid productId, string name, int quantity, decimal unitPrice)
    {
        var line = Create(invoiceId, position, name, quantity, unitPrice);
        line.ProductId = productId;
        return line;
    }
}
