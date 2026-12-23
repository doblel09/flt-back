namespace Flt.Application.Invoices;

/// <summary>
/// Una línea al crear o editar el borrador. En blanco: descripción, cantidad y precio. Del catálogo (020): <c>ProductId</c> y cantidad;
/// el servidor toma el nombre y el precio del producto y no acepta otros.
/// </summary>
public sealed record InvoiceLineRequest(string? Description, int? Quantity, decimal? UnitPrice, Guid? ProductId = null);

/// <summary>FAC-02: agrega un producto del catálogo al final del borrador, con su nombre y precio actuales.</summary>
public sealed record AddProductToInvoiceRequest(Guid? ProductId, int? Quantity);

/// <summary>
/// FAC-01: una factura en blanco o desde una orden. <c>Type</c> es Repair, NewEquipment o Electronics; con <c>OrderId</c> es siempre Repair.
/// Los datos del cliente, vacíos, se toman de la orden. <c>IncludeWarranty</c> vacío = se propone la garantía del tipo si está configurada (GAR-01).
/// </summary>
public sealed record CreateInvoiceRequest(
    string? Type, Guid? OrderId, string? CustomerName, string? CustomerEmail, string? CustomerPhone,
    IReadOnlyList<InvoiceLineRequest>? Lines, decimal? Discount, decimal? TravelFee, bool? IncludeWarranty);

/// <summary>Cambia el borrador completo. Solo el borrador se edita (FAC-05).</summary>
public sealed record UpdateInvoiceRequest(
    string? CustomerName, string? CustomerEmail, string? CustomerPhone,
    IReadOnlyList<InvoiceLineRequest>? Lines, decimal? Discount, decimal? TravelFee, bool? IncludeWarranty);

/// <summary>FAC-06: el método es Cash o Transfer; vacío = Cash.</summary>
public sealed record RegisterInvoicePaymentRequest(decimal? Amount, string? Method);

/// <summary>FAC-07: el motivo es obligatorio.</summary>
public sealed record VoidInvoiceRequest(string? Reason);

/// <summary><c>ProductId</c> vacío = línea en blanco (nunca toca el inventario).</summary>
public sealed record InvoiceLineDto(Guid Id, string Description, int Quantity, decimal UnitPrice, decimal Total, Guid? ProductId = null);

public sealed record InvoicePaymentDto(Guid Id, decimal Amount, string Method, DateTime CreatedAt);

/// <summary>La garantía de la factura: la que se propone si es borrador, o la congelada si ya se emitió.</summary>
public sealed record InvoiceWarrantyDto(bool Included, string Title, string? Text, bool IsConfigured);

/// <summary>
/// La factura completa (diseños panel-crear-factura y factura). <c>Number</c> es «0001», o vacío mientras es borrador.
/// <c>Status</c>: Draft, Issued, PartiallyPaid, Paid o Voided. <c>Type</c>: Repair, NewEquipment o Electronics.
/// </summary>
public sealed record InvoiceDto(
    Guid Id, string? Number, string Type, string Status, Guid? OrderId, string? OrderNumber,
    string? CustomerName, string? CustomerEmail, string? CustomerPhone,
    IReadOnlyList<InvoiceLineDto> Lines,
    decimal Subtotal, decimal TravelFee, decimal Discount, decimal EvaluationDiscount, decimal Total, decimal Paid, decimal Balance,
    InvoiceWarrantyDto Warranty, IReadOnlyList<InvoicePaymentDto> Payments,
    string? VoidReason, DateTime CreatedAt, DateTime? IssuedAt, DateTime? VoidedAt);

/// <summary>Una fila del listado (diseño panel-facturas). <c>Date</c> es la de emisión, o la de creación si es borrador.</summary>
public sealed record InvoiceListItemDto(
    Guid Id, string? Number, DateTime Date, string? CustomerName, string Type, decimal Total, decimal Balance, string Status);

/// <summary>Facturado, Cobrado y Por cobrar del mes en curso (hora de Santo Domingo), sin borradores ni anuladas (FAC-07).</summary>
public sealed record InvoiceSummaryDto(string Month, decimal Billed, decimal Collected, decimal Pending);

public sealed record InvoiceListDto(IReadOnlyList<InvoiceListItemDto> Items, InvoiceSummaryDto Summary);

public sealed record WarrantyDto(string Type, string Title, int? Days, int? UsedDays, string? Coverage, string? Exclusions, bool IsConfigured);

public sealed record UpdateWarrantyRequest(string? Type, int? Days, int? UsedDays, string? Coverage, string? Exclusions);

public sealed record UpdateWarrantiesRequest(IReadOnlyList<UpdateWarrantyRequest>? Warranties);

/// <summary>El PDF de una factura emitida.</summary>
public sealed record InvoiceFile(byte[] Content, string FileName);
