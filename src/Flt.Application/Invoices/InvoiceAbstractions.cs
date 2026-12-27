using Flt.Application.Catalog;
using Flt.Domain.Catalog;
using Flt.Domain.Invoices;
using Flt.Domain.Orders;

namespace Flt.Application.Invoices;

/// <summary>FAC-08: lo que cambia la existencia de un producto al emitir (negativo) o al anular (positivo).</summary>
public sealed record StockChange(Guid ProductId, int Delta);

/// <summary>Otra persona cambió la factura mientras se guardaba la tuya.</summary>
public sealed class InvoiceConflictException(Exception inner) : Exception("La factura cambió mientras se guardaba.", inner);

public interface IInvoiceStore
{
    void AddInvoice(Invoice invoice);

    void AddLines(IEnumerable<InvoiceLine> lines);

    void RemoveLines(IEnumerable<InvoiceLine> lines);

    void AddPayment(Payment payment);

    Task<Invoice?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<Invoice?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<InvoiceLine>> ListLinesAsync(Guid invoiceId, CancellationToken cancellationToken);

    Task<IReadOnlyList<InvoiceLine>> ListLinesForUpdateAsync(Guid invoiceId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Payment>> ListPaymentsAsync(Guid invoiceId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Invoice>> ListAsync(CancellationToken cancellationToken);

    /// <summary>FAC-04: otra factura no anulada de esa orden ya tiene el descuento de la evaluación.</summary>
    Task<bool> EvaluationDiscountTakenAsync(Guid orderId, Guid exceptInvoiceId, CancellationToken cancellationToken);

    /// <summary>FAC-05: el siguiente número. No se repite aunque dos personas emitan a la vez.</summary>
    Task<int> NextNumberAsync(CancellationToken cancellationToken);

    /// <summary>Los productos del catálogo que piden las líneas, sin seguimiento.</summary>
    Task<IReadOnlyList<Product>> ListProductsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <exception cref="InvoiceConflictException">Otra petición cambió la misma factura antes.</exception>
    Task SaveAsync(CancellationToken cancellationToken);

    /// <summary>
    /// FAC-08: guarda y cambia la existencia en una sola transacción. Cada cambio es atómico (nunca deja existencia negativa,
    /// aunque dos personas lo hagan a la vez). Si a un producto le falta existencia, no se guarda nada y devuelve su id.
    /// </summary>
    /// <exception cref="InvoiceConflictException">Otra petición cambió la misma factura antes.</exception>
    Task<Guid?> SaveWithStockAsync(IReadOnlyList<StockChange> changes, CancellationToken cancellationToken);
}

public interface IWarrantyStore
{
    /// <summary>Las tres garantías; las que falten se crean vacías.</summary>
    Task<IReadOnlyList<Warranty>> ListAsync(CancellationToken cancellationToken);

    Task SaveAsync(CancellationToken cancellationToken);
}

public interface IInvoiceService
{
    /// <summary>El listado con su filtro (Draft, Issued, PartiallyPaid, Paid, Voided o Unpaid = por cobrar), su búsqueda y el resumen del mes.</summary>
    Task<InvoiceListDto> ListAsync(string? status, string? search, ProductAccess access, CancellationToken cancellationToken);

    Task<InvoiceDto> GetAsync(Guid id, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>FAC-01 a FAC-04: guarda el borrador, sin número.</summary>
    Task<InvoiceDto> CreateAsync(CreateInvoiceRequest request, ProductAccess access, CancellationToken cancellationToken);

    Task<InvoiceDto> UpdateAsync(Guid id, UpdateInvoiceRequest request, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>FAC-02: agrega un producto del catálogo al borrador; el servidor toma su nombre y su precio.</summary>
    Task<InvoiceDto> AddProductAsync(Guid id, AddProductToInvoiceRequest request, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>FAC-05: exige cliente y una línea, asigna el número y congela datos, precios y garantía.</summary>
    /// <summary>Una factura en blanco con productos del catálogo baja su existencia aquí (FAC-08); sin existencia, 409 y no cambia nada.</summary>
    Task<InvoiceDto> IssueAsync(Guid id, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>FAC-06.</summary>
    Task<InvoiceDto> RegisterPaymentAsync(Guid id, RegisterInvoicePaymentRequest request, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>EQU-07 (022): crea y emite la factura NewEquipment de una compra de equipos con el pago inicial como primer pago. No guarda: quien llama guarda junto con la orden.</summary>
    Task<Invoice> IssueForEquipmentOrderAsync(Order order, IReadOnlyList<OrderLine> orderLines, decimal initialAmount, PaymentMethod method, CancellationToken cancellationToken);

    /// <summary>FAC-07. Si la factura había descontado existencia, la devuelve (una sola vez).</summary>
    Task<InvoiceDto> VoidAsync(Guid id, VoidInvoiceRequest request, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>FAC-09: el cliente recibe el PDF por correo.</summary>
    Task<InvoiceDto> SendAsync(Guid id, ProductAccess access, CancellationToken cancellationToken);

    Task<InvoiceFile> GetPdfAsync(Guid id, ProductAccess access, CancellationToken cancellationToken);
}

public interface IWarrantyService
{
    Task<IReadOnlyList<WarrantyDto>> ListAsync(CancellationToken cancellationToken);

    /// <summary>GAR-02: solo cambia lo que se emita después; las facturas ya emitidas conservan su texto.</summary>
    Task<IReadOnlyList<WarrantyDto>> UpdateAsync(UpdateWarrantiesRequest request, CancellationToken cancellationToken);
}

/// <summary>Los datos de la factura tal como se imprimen (diseño factura). Todo el dinero ya está calculado.</summary>
public sealed record InvoicePdfLine(string Description, int Quantity, decimal UnitPrice, decimal Total);

public sealed record InvoicePdfPayment(string Method, decimal Amount, string Date);

public sealed record InvoicePdfModel(
    string Number, string StatusText, string IssuedDate,
    string BusinessName, string? BusinessEmail, string? BusinessPhone, string? BusinessAddress,
    string CustomerName, string CustomerEmail, string CustomerPhone, string ServiceText, string? OrderNumber,
    IReadOnlyList<InvoicePdfLine> Lines, decimal Subtotal, decimal TravelFee, decimal Discount, decimal EvaluationDiscount, decimal Total,
    IReadOnlyList<InvoicePdfPayment> Payments, decimal Paid, decimal Balance, string WarrantyTitle, string WarrantyText, string? VoidReason);

/// <summary>Arma el PDF de una factura. Sin librerías de terceros: un escritor mínimo de PDF propio.</summary>
public interface IInvoicePdfGenerator
{
    byte[] Generate(InvoicePdfModel model);
}

public sealed record InvoiceDocument(InvoicePdfModel Model, byte[] Pdf, string FileName);

/// <summary>Carga una factura emitida y arma su documento; lo usan el endpoint del PDF y el correo.</summary>
public interface IInvoiceDocumentBuilder
{
    Task<InvoiceDocument> BuildAsync(Guid invoiceId, CancellationToken cancellationToken);
}
