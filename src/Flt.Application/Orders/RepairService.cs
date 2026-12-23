using System.Net;
using System.Security.Cryptography;
using Flt.Application.Agenda;
using Flt.Application.Common;
using Flt.Application.Emails;
using Flt.Application.Files;
using Flt.Application.Passwords;
using Flt.Application.Settings;
using Flt.Application.Visits;
using Flt.Domain;
using Flt.Domain.Files;
using Flt.Domain.Orders;
using Flt.Domain.Settings;
using Microsoft.Extensions.Logging;

namespace Flt.Application.Orders;

public sealed class RepairService(
    IOrderStore orders, ISettingsStore settings, IFileStore files, IVisitQuoteService quotes, IAgendaService agenda, IEmailQueue emails,
    IUserDirectory users, IClock clock, ILogger<RepairService> logger) : IRepairService
{
    public async Task<OrderCreatedDto> CreateAsync(CreateRepairRequest request, OrderChannel channel, CancellationToken cancellationToken)
    {
        var symptoms = ParseSymptoms(request.Symptoms, out var symptomsOk);
        var property = Enum.TryParse<PropertyType>(request.PropertyType, true, out var parsedProperty) && Enum.IsDefined(parsedProperty) ? parsedProperty : (PropertyType?)null;
        var payment = Enum.TryParse<PaymentMethod>(request.PaymentMethod, true, out var parsedPayment) && Enum.IsDefined(parsedPayment) ? parsedPayment : (PaymentMethod?)null;
        var photoIds = (request.PhotoIds ?? []).Distinct().ToArray();

        var input = new RepairRequestInput(
            request.BrandId is null, request.OtherBrand, symptoms, request.Description, property, request.Address, request.City, request.Latitude, request.Longitude,
            request.Name, request.Phone, request.Email, payment, request.AcceptedTerms, (request.PhotoIds ?? []).Length);
        var invalid = RepairRequestRules.InvalidFields(input).ToList();
        if (!symptomsOk && !invalid.Contains("symptoms")) invalid.Add("symptoms");

        // La marca de la lista debe existir y estar activa.
        Brand? brand = null;
        if (request.BrandId is { } brandId)
        {
            brand = await settings.FindBrandAsync(brandId, cancellationToken);
            if (brand is null || !brand.IsActive) invalid.Add("brand");
        }

        // Las fotos son de quien las subió y no pueden estar ya en otra orden.
        var photos = photoIds.Length == 0 ? [] : await files.ListByIdsAsync(photoIds, cancellationToken);
        if (!invalid.Contains("photos") && (photos.Count != photoIds.Length || photos.Any(p => p.Purpose != FilePurpose.CustomerPhoto || p.IsLinked))) invalid.Add("photos");

        if (invalid.Count > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Revisa los campos marcados.", new { fields = invalid.Distinct().ToArray() });

        // TAR-03 a TAR-06: el cobro se calcula aquí, nunca viene del cliente.
        var quote = await quotes.QuoteAsync(new QuoteVisitRequest(request.Latitude, request.Longitude), cancellationToken);
        if (quote.Status == nameof(Domain.Visits.VisitQuoteStatus.OutOfZone))
            throw new ApiException(HttpStatusCode.UnprocessableEntity, ErrorCodes.OutOfZone,
                $"Esa dirección queda a más de {quote.CoverageKm} km. Escríbenos por WhatsApp para coordinar.", new { whatsApp = quote.WhatsApp, coverageKm = quote.CoverageKm });

        var covered = quote.Status == nameof(Domain.Visits.VisitQuoteStatus.Covered);
        if (covered && request.HoldId is null)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Elige la hora de tu cita.", new { fields = new[] { "holdId" } });

        var now = clock.UtcNow.UtcDateTime;
        var name = RepairRequestRules.Clean(request.Name);
        var phone = RepairRequestRules.NormalizePhone(request.Phone)!;
        var email = (request.Email ?? "").Trim();

        var customer = await orders.FindCustomerByEmailAsync(email.ToLowerInvariant(), cancellationToken);
        if (customer is null)
        {
            customer = Customer.Create(name, phone, email);
            orders.AddCustomer(customer);
        }
        else
        {
            customer.Update(name, phone, email);
        }

        var orderId = Guid.NewGuid();
        var number = await orders.NextNumberAsync(cancellationToken);
        var reference = RepairRequestRules.Clean(request.Reference);
        var order = Order.CreateRepair(
            orderId, number, channel, customer.Id, RepairRequestRules.Clean(request.Address), RepairRequestRules.Clean(request.City),
            reference.Length == 0 ? null : reference, request.Latitude!.Value, request.Longitude!.Value,
            covered ? quote.DistanceKm : null, covered ? quote.BaseFee : null, covered ? quote.DistanceFee : null, covered ? quote.Total : null,
            payment!.Value, RepairRequestRules.TermsVersion, NewTrackingCode(), now);
        orders.AddOrder(order);

        var model = RepairRequestRules.Clean(request.Model);
        var description = RepairRequestRules.Clean(request.Description);
        orders.AddRepairRequest(RepairRequest.Create(
            orderId, brand?.Id, brand?.Name ?? RepairRequestRules.Clean(request.OtherBrand), model.Length == 0 ? null : model, symptoms.Distinct(),
            description.Length == 0 ? null : description, property!.Value));
        foreach (var photo in photos) photo.LinkTo("Order", orderId);

        // Todo o nada: con cita, la confirmación de la hora guarda también la orden dentro de su transacción; si la hora ya no está, no se crea nada.
        AppointmentDto? appointment = null;
        if (covered) appointment = await agenda.ConfirmHoldAsync(request.HoldId!.Value, orderId, cancellationToken);
        else await orders.SaveAsync(cancellationToken);

        await NotifyAsync(orderId, cancellationToken);
        return new OrderCreatedDto(orderId, RepairRequestRules.FormatNumber(number), order.Status.ToString(), order.TrackingCode, order.Total, appointment);
    }

    private async Task NotifyAsync(Guid orderId, CancellationToken cancellationToken)
    {
        // La orden ya existe: si un correo no se puede poner en la cola, se avisa en el registro y no se pierde la solicitud.
        try
        {
            var order = await orders.FindOrderAsync(orderId, cancellationToken);
            var customer = order is null ? null : await orders.FindCustomerAsync(order.CustomerId, cancellationToken);
            if (customer is not null) await emails.EnqueueAsync(EmailTemplate.OrderReceived, customer.Email, EmailReferenceType.Order, orderId, cancellationToken);

            foreach (var technician in (await users.ListAsync(cancellationToken)).Where(u => u.IsActive && u.Role == Role.Technician))
                await emails.EnqueueAsync(EmailTemplate.NewOrder, technician.Email, EmailReferenceType.Order, orderId, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "La orden {OrderId} se creó, pero no se pudieron poner sus correos en la cola.", orderId);
        }
    }

    private static List<RepairSymptom> ParseSymptoms(string[]? names, out bool allValid)
    {
        allValid = true;
        var result = new List<RepairSymptom>();
        foreach (var name in names ?? [])
        {
            if (Enum.TryParse<RepairSymptom>(name, true, out var symptom) && Enum.IsDefined(symptom)) result.Add(symptom);
            else allValid = false;
        }

        return result;
    }

    private static string NewTrackingCode() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
}
