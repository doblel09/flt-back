using System.Net;
using Flt.Application.Audit;
using Flt.Application.Catalog;
using Flt.Application.Common;
using Flt.Application.Emails;
using Flt.Application.Orders;
using Flt.Application.Settings;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Invoices;
using Flt.Domain.Orders;

namespace Flt.Application.Invoices;

public sealed partial class InvoiceService(
    IInvoiceStore invoices, IOrderStore orders, ISettingsStore settings, IWarrantyStore warranties, IEmailQueue emails,
    IInvoiceDocumentBuilder documents, IAuditService audit, ICurrentUser currentUser, IClock clock) : IInvoiceService
{
    private const string Entity = "Invoice";

    /// <summary>Lo que el usuario escribió, ya sea al crear, al editar o (guardado) al emitir.</summary>
    private sealed record Input(string? CustomerName, string? CustomerEmail, string? CustomerPhone, IReadOnlyList<InvoiceLineRequest> Lines, decimal? Discount, decimal? TravelFee, bool? IncludeWarranty);

    /// <summary>Lo ya revisado y calculado por el servidor.</summary>
    private sealed record Computed(
        Guid? CustomerId, string? Name, string? Email, string? Phone, IReadOnlyList<(string Description, int Quantity, decimal UnitPrice, Guid? ProductId)> Lines,
        decimal Subtotal, decimal TravelFee, decimal Discount, decimal EvaluationDiscount, bool IncludeWarranty, Warranty Warranty);

    // ---- Listado ----

    public async Task<InvoiceListDto> ListAsync(string? status, string? search, ProductAccess access, CancellationToken cancellationToken)
    {
        var filter = ParseFilter(status);
        // Solo los tipos que el rol puede ver, también en el resumen.
        var all = (await invoices.ListAsync(cancellationToken)).Where(i => access.Can(InvoiceProductRules.AreaOf(i.Type))).ToList();

        var term = search?.Trim().ToLowerInvariant();
        var rows = all
            .Where(i => filter is null || filter.Contains(i.Status))
            .Where(i => string.IsNullOrEmpty(term) || Matches(i, term))
            .OrderByDescending(i => i.IssuedAtUtc ?? i.CreatedAtUtc).ThenByDescending(i => i.Number ?? int.MaxValue)
            .Select(i => new InvoiceListItemDto(i.Id, Number(i), Utc(i.IssuedAtUtc ?? i.CreatedAtUtc), i.CustomerName, i.Type.ToString(), i.Total, i.Total - i.PaidAmount, i.Status.ToString()))
            .ToList();

        return new InvoiceListDto(rows, Summary(all));
    }

    private static InvoiceStatus[]? ParseFilter(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return null;
        if (string.Equals(status.Trim(), "Unpaid", StringComparison.OrdinalIgnoreCase)) return [InvoiceStatus.Issued, InvoiceStatus.PartiallyPaid];
        if (Enum.TryParse<InvoiceStatus>(status.Trim(), true, out var parsed) && Enum.IsDefined(parsed)) return [parsed];
        throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Ese estado no existe.", new { fields = new[] { "status" } });
    }

    private static bool Matches(Invoice invoice, string term)
    {
        var digits = new string(term.Where(char.IsDigit).ToArray());
        return (invoice.Number is { } number && (InvoiceMath.FormatNumber(number).Contains(term) || (digits.Length > 0 && number.ToString() == digits.TrimStart('0'))))
            || (invoice.CustomerName?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
            || (invoice.CustomerEmail?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
            || (digits.Length >= 4 && (invoice.CustomerPhone?.Contains(digits) ?? false));
    }

    /// <summary>FAC-07: las anuladas y los borradores no cuentan. Se calcula con las emitidas en el mes en curso.</summary>
    private InvoiceSummaryDto Summary(IReadOnlyList<Invoice> all)
    {
        var today = LocalTime.FromUtc(clock.UtcNow.UtcDateTime).Day;
        var month = all.Where(i => i.Status is InvoiceStatus.Issued or InvoiceStatus.PartiallyPaid or InvoiceStatus.Paid
            && i.IssuedAtUtc is { } issued && LocalTime.FromUtc(issued).Day is var day && day.Year == today.Year && day.Month == today.Month).ToList();
        var billed = month.Sum(i => i.Total);
        var collected = month.Sum(i => i.PaidAmount);
        return new InvoiceSummaryDto($"{today.Year:0000}-{today.Month:00}", billed, collected, billed - collected);
    }

    public async Task<InvoiceDto> GetAsync(Guid id, ProductAccess access, CancellationToken cancellationToken)
    {
        var invoice = await invoices.FindAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, invoice.Type);
        return await ToDtoAsync(invoice, cancellationToken);
    }

    /// <summary>Permisos por tipo: el técnico factura reparaciones y equipos nuevos; el vendedor, electrónicos; el administrador, todo.</summary>
    private static void Require(ProductAccess access, InvoiceType type)
    {
        if (!access.Can(InvoiceProductRules.AreaOf(type)))
            throw new ApiException(HttpStatusCode.Forbidden, ErrorCodes.AccessDenied, "No tienes permiso para las facturas de ese tipo.");
    }

    // ---- Borrador ----

    public async Task<InvoiceDto> CreateAsync(CreateInvoiceRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        Order? order = null;
        InvoiceType type;
        if (request.OrderId is { } orderId)
        {
            Require(access, InvoiceType.Repair);
            order = await orders.FindOrderAsync(orderId, cancellationToken) ?? throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.OrderNotFound, "No encontramos esa orden.");
            // Una orden es de reparación: otro tipo no se mezcla (FAC-01).
            if (!string.IsNullOrWhiteSpace(request.Type) && !(TryParseType(request.Type, out var asked) && asked == InvoiceType.Repair)) throw Invalid("type");
            type = InvoiceType.Repair;
        }
        else if (!TryParseType(request.Type, out type))
            throw Invalid("type");

        Require(access, type);
        var id = Guid.NewGuid();
        var input = new Input(request.CustomerName, request.CustomerEmail, request.CustomerPhone, request.Lines ?? [], request.Discount, request.TravelFee, request.IncludeWarranty);
        var computed = await ComputeAsync(type, order, id, input, forIssue: false, cancellationToken);

        var invoice = Invoice.CreateDraft(id, type, order?.Id, clock.UtcNow.UtcDateTime);
        Apply(invoice, computed);
        invoices.AddInvoice(invoice);
        invoices.AddLines(NewLines(id, computed));
        audit.Record(Entity, id.ToString(), "Created", null, type.ToString());
        await SaveAsync(cancellationToken);
        return await ToDtoAsync(invoice, cancellationToken);
    }

    public async Task<InvoiceDto> AddProductAsync(Guid id, AddProductToInvoiceRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var invoice = await invoices.FindAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, invoice.Type);
        if (invoice.Status != InvoiceStatus.Draft) throw NotEditable();

        var lines = (await invoices.ListLinesAsync(id, cancellationToken)).Select(l => new InvoiceLineRequest(l.Description, l.Quantity, l.UnitPrice, l.ProductId)).ToList();
        lines.Add(new InvoiceLineRequest(null, request.Quantity, null, request.ProductId ?? Guid.Empty));
        return await UpdateAsync(id, new UpdateInvoiceRequest(invoice.CustomerName, invoice.CustomerEmail, invoice.CustomerPhone, lines, invoice.Discount, invoice.TravelFee, invoice.IncludeWarranty), access, cancellationToken);
    }

    public async Task<InvoiceDto> UpdateAsync(Guid id, UpdateInvoiceRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var invoice = await invoices.FindForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, invoice.Type);
        if (invoice.Status != InvoiceStatus.Draft) throw NotEditable();

        var order = invoice.OrderId is { } orderId ? await orders.FindOrderAsync(orderId, cancellationToken) : null;
        var input = new Input(request.CustomerName, request.CustomerEmail, request.CustomerPhone, request.Lines ?? [], request.Discount, request.TravelFee, request.IncludeWarranty ?? invoice.IncludeWarranty);
        var computed = await ComputeAsync(invoice.Type, order, id, input, forIssue: false, cancellationToken);

        Apply(invoice, computed);
        invoices.RemoveLines(await invoices.ListLinesForUpdateAsync(id, cancellationToken));
        invoices.AddLines(NewLines(id, computed));
        await SaveAsync(cancellationToken);
        return await ToDtoAsync(invoice, cancellationToken);
    }

    // ---- Emitir ----

    public async Task<InvoiceDto> IssueAsync(Guid id, ProductAccess access, CancellationToken cancellationToken)
    {
        var invoice = await invoices.FindForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, invoice.Type);
        if (invoice.Status != InvoiceStatus.Draft) throw NotEditable();

        var order = invoice.OrderId is { } orderId ? await orders.FindOrderAsync(orderId, cancellationToken) : null;
        var stored = await invoices.ListLinesAsync(id, cancellationToken);
        var lines = stored.Select(l => new InvoiceLineRequest(l.Description, l.Quantity, l.UnitPrice, l.ProductId)).ToList();
        var input = new Input(invoice.CustomerName, invoice.CustomerEmail, invoice.CustomerPhone, lines, invoice.Discount, invoice.TravelFee, invoice.IncludeWarranty);
        // Se vuelve a calcular todo: el descuento de la evaluación y la garantía se congelan con lo que hay en este momento.
        var computed = await ComputeAsync(invoice.Type, order, id, input, forIssue: true, cancellationToken);

        var customerId = computed.CustomerId ?? await FindOrCreateCustomerAsync(computed, cancellationToken);
        var profile = await settings.GetBusinessAsync(cancellationToken);
        var now = clock.UtcNow.UtcDateTime;
        var today = LocalTime.FromUtc(now).Day;
        var warrantyText = computed.IncludeWarranty ? computed.Warranty.BuildText(today) : Warranty.NoWarrantyText;

        // FAC-08: una factura en blanco baja la existencia de sus productos al emitirse; la que viene de una orden no (la orden ya lo hizo).
        var deductions = invoice.OrderId is null ? StockChanges(stored, -1) : [];
        var names = stored.Where(l => l.ProductId is not null).GroupBy(l => l.ProductId!.Value).ToDictionary(g => g.Key, g => g.First().Description);
        if (deductions.Count > 0)
        {
            // Aviso temprano para no gastar un número; el descuento atómico de abajo es el que manda.
            var current = (await invoices.ListProductsAsync(deductions.Select(d => d.ProductId).ToList(), cancellationToken)).ToDictionary(p => p.Id);
            var missing = deductions.FirstOrDefault(d => !current.TryGetValue(d.ProductId, out var p) || p.Stock + d.Delta < 0);
            if (missing is not null) throw InsufficientStock(names[missing.ProductId]);
        }

        Apply(invoice, computed with { CustomerId = customerId });
        var number = await invoices.NextNumberAsync(cancellationToken);
        invoice.Issue(number, customerId, new BusinessSnapshot(profile.Name, profile.Email, profile.Phone, profile.InvoiceAddress), computed.Warranty.Title, warrantyText, now);
        if (deductions.Count > 0) invoice.MarkInventoryDeducted();
        audit.Record(Entity, id.ToString(), "Issued", null, InvoiceMath.FormatNumber(number));
        await SaveWithStockAsync(deductions, names, cancellationToken);
        return await ToDtoAsync(invoice, cancellationToken);
    }

    /// <summary>Las líneas del catálogo juntas por producto; <paramref name="sign"/> -1 baja la existencia y +1 la devuelve.</summary>
    private static List<StockChange> StockChanges(IReadOnlyList<InvoiceLine> lines, int sign)
        => lines.Where(l => l.ProductId is not null).GroupBy(l => l.ProductId!.Value).Select(g => new StockChange(g.Key, sign * g.Sum(l => l.Quantity))).ToList();

    private async Task SaveWithStockAsync(IReadOnlyList<StockChange> changes, IReadOnlyDictionary<Guid, string> names, CancellationToken cancellationToken)
    {
        Guid? lacking;
        try
        {
            lacking = await invoices.SaveWithStockAsync(changes, cancellationToken);
        }
        catch (InvoiceConflictException)
        {
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.InvalidState, "La factura cambió mientras la editabas. Ábrela de nuevo.");
        }

        if (lacking is { } id) throw InsufficientStock(names.GetValueOrDefault(id, "un producto"));
    }

    private static ApiException InsufficientStock(string name)
        => new(HttpStatusCode.Conflict, ErrorCodes.InsufficientStock, $"No hay existencia suficiente de {name}. Quita la línea o baja la cantidad.");

    private async Task<Guid> FindOrCreateCustomerAsync(Computed computed, CancellationToken cancellationToken)
    {
        var existing = await orders.FindCustomerByEmailAsync(computed.Email!.ToLowerInvariant(), cancellationToken);
        if (existing is not null) return existing.Id;
        var customer = Customer.Create(computed.Name!, computed.Phone!, computed.Email!);
        orders.AddCustomer(customer);
        return customer.Id;
    }

    // ---- Pagos ----

    public async Task<InvoiceDto> RegisterPaymentAsync(Guid id, RegisterInvoicePaymentRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var invoice = await invoices.FindForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, invoice.Type);
        if (invoice.Status is not (InvoiceStatus.Issued or InvoiceStatus.PartiallyPaid or InvoiceStatus.Paid))
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.InvalidState,
                invoice.Status == InvoiceStatus.Draft ? "Emite la factura antes de registrar pagos." : "Una factura anulada no recibe pagos.");

        // Efectivo o transferencia; no hay tarjeta.
        var method = PaymentMethod.Cash;
        var invalid = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.Method) && !(Enum.TryParse(request.Method.Trim(), true, out method) && Enum.IsDefined(method)))
            invalid.Add("method");
        if (request.Amount is not { } amount || amount <= 0 || amount > invoice.Balance || decimal.Round(amount, 2) != amount)
            invalid.Add("amount");
        if (invalid.Count > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidPayment,
                $"Revisa el pago: el monto debe ser mayor que cero y no pasar del saldo ({InvoiceTexts.Money(invoice.Balance)}), y el método, efectivo o transferencia.", new { fields = invalid });

        var value = request.Amount!.Value;
        invoice.ApplyPayment(value);
        invoices.AddPayment(Payment.CreateForInvoice(id, value, method, currentUser.UserId, clock.UtcNow.UtcDateTime));
        audit.Record(Entity, id.ToString(), "PaymentRegistered", null, value.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
        await SaveAsync(cancellationToken);
        return await ToDtoAsync(invoice, cancellationToken);
    }

    // ---- Anular ----

    public async Task<InvoiceDto> VoidAsync(Guid id, VoidInvoiceRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var invoice = await invoices.FindForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, invoice.Type);
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > Invoice.MaxReasonLength)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.ReasonRequired, $"Escribe el motivo de la anulación, de hasta {Invoice.MaxReasonLength} letras.", new { fields = new[] { "reason" } });
        if (invoice.Status == InvoiceStatus.Voided)
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.InvalidState, "Esta factura ya está anulada.");

        // 022: la factura de una compra de equipos abierta no se anula: la orden quedaría sin factura válida y no podría cerrarse.
        if (invoice.OrderId is { } linkedOrderId && await orders.FindOrderAsync(linkedOrderId, cancellationToken) is { IsEquipment: true, IsOpen: true })
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.InvalidState, "Esta factura es de una compra de equipos que sigue abierta: ciérrala antes de anularla.");

        // FAC-08: si esta factura descontó existencia, la devuelve. Anular solo se puede una vez, así que se devuelve una sola vez.
        var returns = invoice.InventoryDeducted ? StockChanges(await invoices.ListLinesAsync(id, cancellationToken), +1) : [];
        invoice.Void(reason, clock.UtcNow.UtcDateTime);
        audit.Record(Entity, id.ToString(), "Voided", null, reason);
        await SaveWithStockAsync(returns, new Dictionary<Guid, string>(), cancellationToken);
        return await ToDtoAsync(invoice, cancellationToken);
    }

    // ---- Enviar y PDF ----

    public async Task<InvoiceDto> SendAsync(Guid id, ProductAccess access, CancellationToken cancellationToken)
    {
        var invoice = await invoices.FindAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, invoice.Type);
        EnsureIssued(invoice, "Emite la factura antes de enviarla.", "Una factura anulada no se envía.");
        if (string.IsNullOrWhiteSpace(invoice.CustomerEmail))
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.InvalidState, "La factura no tiene correo del cliente.");

        audit.Record(Entity, id.ToString(), "Sent", null, null); // se guarda junto con la fila de la cola
        await emails.EnqueueAsync(EmailTemplate.InvoiceIssued, invoice.CustomerEmail, EmailReferenceType.Invoice, id, cancellationToken);
        return await ToDtoAsync(invoice, cancellationToken);
    }

    public async Task<InvoiceFile> GetPdfAsync(Guid id, ProductAccess access, CancellationToken cancellationToken)
    {
        var invoice = await invoices.FindAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, invoice.Type);
        EnsureIssued(invoice, "Emite la factura para descargar su PDF.", null);
        var document = await documents.BuildAsync(id, cancellationToken);
        return new InvoiceFile(document.Pdf, document.FileName);
    }

    private static void EnsureIssued(Invoice invoice, string draftMessage, string? voidedMessage)
    {
        if (invoice.Status == InvoiceStatus.Draft || invoice.Number is null) throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.InvalidState, draftMessage);
        if (invoice.Status == InvoiceStatus.Voided && voidedMessage is not null) throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.InvalidState, voidedMessage);
    }

    // ---- Cálculo y revisión ----

    private async Task<Computed> ComputeAsync(InvoiceType type, Order? order, Guid invoiceId, Input input, bool forIssue, CancellationToken cancellationToken)
    {
        var invalid = new List<string>();

        // Cliente: lo escrito; si falta y hay orden, el de la orden.
        var orderCustomer = order is null ? null : await orders.FindCustomerAsync(order.CustomerId, cancellationToken);
        var name = Or(RepairRequestRules.Clean(input.CustomerName), orderCustomer?.Name);
        var email = Or(input.CustomerEmail?.Trim(), orderCustomer?.Email);
        var phoneText = Or(input.CustomerPhone?.Trim(), orderCustomer?.Phone);
        string? phone = null;
        if (name is not null && name.Length > RepairRequestRules.MaxNameLength) invalid.Add("customerName");
        if (name is null && forIssue) invalid.Add("customerName");
        // REP-08: el cliente de una orden puede no tener correo; la factura sin orden sigue pidiéndolo.
        if (email is null ? forIssue && order is null :!RepairRequestRules.IsValidEmail(email)) invalid.Add("customerEmail");
        if (phoneText is not null) phone = RepairRequestRules.NormalizePhone(phoneText);
        if (phoneText is null ? forIssue : phone is null) invalid.Add("customerPhone");

        // Líneas (FAC-02): en blanco, o de un producto del catálogo que sea del tipo de la factura. El servidor toma el nombre y el precio
        // del producto; al emitir se conservan los de la línea (quedan congelados) y solo se revisa que el producto siga valiendo.
        var lines = input.Lines;
        var productIds = lines.Where(l => l.ProductId is not null).Select(l => l.ProductId!.Value).Distinct().ToList();
        var products = productIds.Count == 0 ? [] : (await invoices.ListProductsAsync(productIds, cancellationToken)).ToDictionary(p => p.Id);
        var parsed = new List<(string Description, int Quantity, decimal UnitPrice, Guid? ProductId)>();
        var badLine = lines.Count > InvoiceLine.MaxLines || (forIssue && lines.Count == 0);
        foreach (var line in lines)
        {
            if (line.ProductId is { } productId)
            {
                if (line.Quantity is not (>= 1 and <= InvoiceLine.MaxQuantity) || !products.TryGetValue(productId, out var product) || !InvoiceProductRules.Accepts(type, product))
                    badLine = true;
                else if (forIssue && InvoiceLine.IsValid(line.Description, line.Quantity, line.UnitPrice))
                    parsed.Add((line.Description!.Trim(), line.Quantity.Value, line.UnitPrice!.Value, productId));
                else
                    parsed.Add((product.Name, line.Quantity.Value, product.Price, productId));
            }
            else if (!InvoiceLine.IsValid(line.Description, line.Quantity, line.UnitPrice)) badLine = true;
            else parsed.Add((line.Description!.Trim(), line.Quantity!.Value, line.UnitPrice!.Value, null));
        }

        if (badLine) invalid.Add("lines");

        var discount = input.Discount ?? 0m;
        var travelFee = input.TravelFee ?? 0m;
        if (!InvoiceMath.IsMoney(discount)) invalid.Add("discount");
        // Solo la compra de equipos suma la distancia (FAC-03).
        if (!InvoiceMath.IsMoney(travelFee) || (travelFee > 0 && type != InvoiceType.NewEquipment)) invalid.Add("travelFee");

        var warranty = (await warranties.ListAsync(cancellationToken)).Single(w => w.Type == type);
        var include = input.IncludeWarranty ?? warranty.IsConfigured;
        if (include && !warranty.IsConfigured) invalid.Add("includeWarranty");

        if (badLine) parsed.Clear();
        var subtotal = InvoiceMath.Subtotal(parsed.Select(l => (l.Quantity, l.UnitPrice)));
        var amount = InvoiceMath.Amount(subtotal, travelFee);
        if (!invalid.Contains("discount") && !invalid.Contains("lines") && !invalid.Contains("travelFee") && !InvoiceMath.DiscountIsAllowed(amount, discount))
            invalid.Add("discount");

        if (invalid.Count > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidInvoice,
                "Revisa la factura: " + string.Join(", ", invalid.Distinct().Select(Label)) + ".", new { fields = invalid.Distinct().ToList() });

        // FAC-04: la visita pagada se descuenta completa y la orden entrega su descuento a una sola factura.
        var evaluation = 0m;
        if (type == InvoiceType.Repair && order is not null)
        {
            var paid = (await orders.ListPaymentsAsync(order.Id, cancellationToken)).Any(p => p.Amount > 0);
            var taken = paid && await invoices.EvaluationDiscountTakenAsync(order.Id, invoiceId, cancellationToken);
            evaluation = taken ? 0m : InvoiceMath.EvaluationDiscount(amount - discount, (order.BaseFee ?? 0m) + (order.DistanceFee ?? 0m), paid);
        }

        return new Computed(order?.CustomerId, name, email, phone, parsed, subtotal, travelFee, discount, evaluation, include, warranty);
    }

    private static string? Or(string? first, string? second) => string.IsNullOrWhiteSpace(first) ? (string.IsNullOrWhiteSpace(second) ? null : second) : first;

    private static string Label(string field) => field switch
    {
        "type" => "el tipo",
        "customerName" => "el nombre del cliente",
        "customerEmail" => "el correo del cliente",
        "customerPhone" => "el celular del cliente",
        "lines" => "las líneas (al menos una, con descripción, cantidad y precio)",
        "discount" => "el descuento (no puede pasar del monto)",
        "travelFee" => "la distancia (solo en la compra de equipos)",
        "includeWarranty" => "la garantía (configúrala en Ajustes)",
        _ => field,
    };

    private static void Apply(Invoice invoice, Computed c)
        => invoice.SaveDraft(c.CustomerId, c.Name, c.Email, c.Phone, c.Subtotal, c.TravelFee, c.Discount, c.EvaluationDiscount, c.IncludeWarranty);

    private static IEnumerable<InvoiceLine> NewLines(Guid invoiceId, Computed c)
        => c.Lines.Select((l, i) => l.ProductId is { } productId
            ? InvoiceLine.CreateFromProduct(invoiceId, i, productId, l.Description, l.Quantity, l.UnitPrice)
            : InvoiceLine.Create(invoiceId, i, l.Description, l.Quantity, l.UnitPrice));

    // ---- Salida ----

    private async Task<InvoiceDto> ToDtoAsync(Invoice invoice, CancellationToken cancellationToken)
    {
        var lines = (await invoices.ListLinesAsync(invoice.Id, cancellationToken)).OrderBy(l => l.Position)
            .Select(l => new InvoiceLineDto(l.Id, l.Description, l.Quantity, l.UnitPrice, l.Total, l.ProductId)).ToList();
        var payments = (await invoices.ListPaymentsAsync(invoice.Id, cancellationToken))
            .Select(p => new InvoicePaymentDto(p.Id, p.Amount, p.Method.ToString(), Utc(p.CreatedAtUtc))).ToList();
        var order = invoice.OrderId is { } orderId ? await orders.FindOrderAsync(orderId, cancellationToken) : null;
        var warranty = (await warranties.ListAsync(cancellationToken)).Single(w => w.Type == invoice.Type);

        // Borrador: lo que se propone hoy. Emitida: lo congelado (GAR-02).
        var draft = invoice.Status == InvoiceStatus.Draft;
        var included = invoice.IncludeWarranty && (!draft || warranty.IsConfigured);
        var text = draft
            ? (included ? warranty.BuildText(LocalTime.FromUtc(clock.UtcNow.UtcDateTime).Day) : null)
            : invoice.WarrantyText;

        return new InvoiceDto(
            invoice.Id, Number(invoice), invoice.Type.ToString(), invoice.Status.ToString(), invoice.OrderId, order is null ? null : RepairRequestRules.FormatNumber(order.Number),
            invoice.CustomerName, invoice.CustomerEmail, invoice.CustomerPhone, lines,
            invoice.Subtotal, invoice.TravelFee, invoice.Discount, invoice.EvaluationDiscount, invoice.Total, invoice.PaidAmount, invoice.Balance,
            new InvoiceWarrantyDto(included, invoice.WarrantyTitle ?? warranty.Title, text, warranty.IsConfigured), payments,
            invoice.VoidReason, Utc(invoice.CreatedAtUtc), invoice.IssuedAtUtc is { } issued ? Utc(issued) : null, invoice.VoidedAtUtc is { } voided ? Utc(voided) : null);
    }

    private static string? Number(Invoice invoice) => invoice.Number is { } n ? InvoiceMath.FormatNumber(n) : null;

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static bool TryParseType(string? text, out InvoiceType type)
    {
        type = default;
        return !string.IsNullOrWhiteSpace(text) && Enum.TryParse(text.Trim(), true, out type) && Enum.IsDefined(type);
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await invoices.SaveAsync(cancellationToken);
        }
        catch (InvoiceConflictException)
        {
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.InvalidState, "La factura cambió mientras la editabas. Ábrela de nuevo.");
        }
    }

    private static ApiException Invalid(params string[] fields)
        => new(HttpStatusCode.BadRequest, ErrorCodes.InvalidInvoice, "Revisa la factura: " + string.Join(", ", fields.Select(Label)) + ".", new { fields });

    private static ApiException NotFound() => new(HttpStatusCode.NotFound, ErrorCodes.InvoiceNotFound, "No encontramos esa factura.");

    private static ApiException NotEditable() => new(HttpStatusCode.Conflict, ErrorCodes.InvoiceNotEditable, "Esta factura ya se emitió y no se puede editar.");
}
