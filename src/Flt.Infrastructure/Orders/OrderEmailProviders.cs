using System.Globalization;
using Flt.Application.Passwords;
using Flt.Application.Emails;
using Flt.Application.Orders;
using Flt.Application.Pickup;
using Flt.Domain;
using Flt.Domain.Orders;

namespace Flt.Infrastructure.Orders;

internal static class OrderEmailFacts
{
    public static string Money(decimal amount) => "RD$" + amount.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>028.5 (BOR-09): el canal que ve el cliente en su correo.</summary>
    public static string ChannelOf(Order order) => order.Channel == OrderChannel.Chatbot ? "Chatbot" : "Web";

    /// <summary>El punto («Nombre, dirección») y la hora de recogida («Jueves 12, 10:00 a. m.») de una orden de tienda.</summary>
    public static async Task<(string Point, string PickupAt)> PickupAsync(Order order, IPickupStore pickupStore, CancellationToken cancellationToken)
    {
        var point = order.PickupPointId is { } id ? await pickupStore.FindPointAsync(id, cancellationToken) : null;
        return (point is null ? "" : $"{point.Name}, {point.Address}", order.PickupAtUtc is { } at ? OrderTexts.AppointmentText(at) : "");
    }

    public static string SymptomText(RepairRequest repair)
    {
        string[] names = repair.SymptomList.Select(s => s switch
        {
            RepairSymptom.NoRing => "No suena al tocar el timbre",
            RepairSymptom.NoAudio => "No se escucha o se oye mal",
            RepairSymptom.DoesNotOpen => "No abre la puerta",
            RepairSymptom.NoImage => "No se ve la imagen",
            _ => string.IsNullOrWhiteSpace(repair.Description) ? "Otro problema" : $"Otro problema: {repair.Description}",
        }).ToArray();
        return string.Join("; ", names);
    }
}

/// <summary>«Recibimos tu solicitud»: se arma al enviar, con lo que hay guardado en la orden.</summary>
public sealed class OrderReceivedModelProvider(IOrderStore orders, IPickupStore pickupStore, WebOptions web) : IEmailModelProvider
{
    public EmailTemplate Template => EmailTemplate.OrderReceived;

    public async Task<IEmailModel> BuildAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
    {
        var order = await orders.FindOrderAsync(email.ReferenceId, cancellationToken) ?? throw new InvalidOperationException("La orden ya no existe.");
        var customer = await orders.FindCustomerAsync(order.CustomerId, cancellationToken) ?? throw new InvalidOperationException("El cliente ya no existe.");
        var appointment = await orders.FindAppointmentAsync(order.Id, cancellationToken);

        // 025: una orden de tienda se recoge: lleva el punto y la hora, sin dirección ni cita.
        if (order.IsStore)
        {
            var (point, pickupAt) = await OrderEmailFacts.PickupAsync(order, pickupStore, cancellationToken);
            return new OrderReceivedModel
            {
                Name = customer.Name.Split(' ')[0],
                OrderNumber = RepairRequestRules.FormatNumber(order.Number),
                Service = OrderTexts.ServiceOf(order),
                Address = "",
                Total = order.Total is { } storeTotal ? OrderEmailFacts.Money(storeTotal) : null,
                IsStore = true,
                Channel = OrderEmailFacts.ChannelOf(order),
                PickupPoint = point,
                PickupAt = pickupAt,
                Payment = order.PaymentMethod == PaymentMethod.Transfer ? "Transferencia" : "Efectivo al recoger",
                OrderLink = $"{web.Root}/mi-orden/{order.TrackingCode}",
            };
        }

        var repair = order.IsEquipment ? null : await orders.FindRepairRequestAsync(order.Id, cancellationToken);
        return new OrderReceivedModel
        {
            Name = customer.Name.Split(' ')[0],
            OrderNumber = RepairRequestRules.FormatNumber(order.Number),
            Service = OrderTexts.ServiceOf(order),
            ApartmentCount = repair?.ApartmentCount,
            Appointment = appointment is null ? null : OrderTexts.AppointmentText(appointment.StartUtc),
            Address = $"{order.Address}, {order.City}",
            Total = order.Total is { } total ? OrderEmailFacts.Money(total) : null,
            IsEquipment = order.IsEquipment,
            Channel = OrderEmailFacts.ChannelOf(order),
            OrderLink = $"{web.Root}/mi-orden/{order.TrackingCode}",
        };
    }
}

/// <summary>«Tu cita»: dice lo que pasó con la cita según su estado al enviar (aprobada, rechazada o con otra hora).</summary>
public sealed class AppointmentUpdatedModelProvider(IOrderStore orders, WebOptions web) : IEmailModelProvider
{
    public EmailTemplate Template => EmailTemplate.AppointmentUpdated;

    public async Task<IEmailModel> BuildAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
    {
        var order = await orders.FindOrderAsync(email.ReferenceId, cancellationToken) ?? throw new InvalidOperationException("La orden ya no existe.");
        var customer = await orders.FindCustomerAsync(order.CustomerId, cancellationToken) ?? throw new InvalidOperationException("El cliente ya no existe.");
        var appointment = await orders.FindAppointmentAsync(order.Id, cancellationToken) ?? throw new InvalidOperationException("La orden no tiene cita.");

        var kind = appointment.Status switch
        {
            Flt.Domain.Agenda.AppointmentStatus.Rejected => "Rejected",
            Flt.Domain.Agenda.AppointmentStatus.Proposed => "Proposed",
            _ => "Approved",
        };
        return new AppointmentUpdatedModel
        {
            Name = customer.Name.Split(' ')[0],
            OrderNumber = RepairRequestRules.FormatNumber(order.Number),
            Kind = kind,
            Appointment = OrderTexts.AppointmentText(appointment.StartUtc),
            RequestedAppointment = kind == "Proposed" && appointment.RequestedStartUtc is { } requested ? OrderTexts.AppointmentText(requested) : null,
            Reason = kind == "Rejected" ? appointment.RejectionReason : null,
            OrderLink = $"{web.Root}/mi-orden/{order.TrackingCode}",
        };
    }
}

/// <summary>«Nueva solicitud» para el técnico.</summary>
public sealed class NewOrderModelProvider(IOrderStore orders, IPickupStore pickupStore, WebOptions web) : IEmailModelProvider
{
    public EmailTemplate Template => EmailTemplate.NewOrder;

    public async Task<IEmailModel> BuildAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
    {
        var order = await orders.FindOrderAsync(email.ReferenceId, cancellationToken) ?? throw new InvalidOperationException("La orden ya no existe.");
        var customer = await orders.FindCustomerAsync(order.CustomerId, cancellationToken) ?? throw new InvalidOperationException("El cliente ya no existe.");
        var appointment = await orders.FindAppointmentAsync(order.Id, cancellationToken);

        // 025: la orden de tienda no tiene dirección ni cita: el vendedor ve qué se recoge, dónde y cuándo.
        if (order.IsStore)
        {
            var storeLines = await orders.ListLinesAsync(order.Id, cancellationToken);
            var (point, pickupAt) = await OrderEmailFacts.PickupAsync(order, pickupStore, cancellationToken);
            return new NewOrderModel
            {
                OrderNumber = RepairRequestRules.FormatNumber(order.Number),
                CustomerName = customer.Name,
                Phone = customer.Phone,
                Brand = "",
                Symptoms = "",
                Equipment = string.Join("; ", storeLines.Select(l => $"{l.Quantity} × {l.ProductName}")),
                IsStore = true,
                PickupPoint = point,
                PickupAt = pickupAt,
                Payment = order.PaymentMethod == PaymentMethod.Transfer ? "Transferencia" : "Efectivo al recoger",
                Address = "",
                Total = order.Total is { } storeTotal ? OrderEmailFacts.Money(storeTotal) : null,
                PanelLink = $"{web.Root}/panel",
            };
        }

        // 021: una compra de equipos no tiene marca ni síntomas; el técnico ve los equipos y cuántos son.
        if (order.IsEquipment)
        {
            var lines = await orders.ListLinesAsync(order.Id, cancellationToken);
            return new NewOrderModel
            {
                OrderNumber = RepairRequestRules.FormatNumber(order.Number),
                CustomerName = customer.Name,
                Phone = customer.Phone,
                Brand = "",
                Symptoms = "",
                Equipment = string.Join("; ", lines.Select(l => $"{l.Quantity} × {l.ProductName}")),
                Address = $"{order.Address}, {order.City}",
                Appointment = appointment is null ? null : OrderTexts.AppointmentText(appointment.StartUtc),
                Total = order.Total is { } equipmentTotal ? OrderEmailFacts.Money(equipmentTotal) : null,
                PanelLink = $"{web.Root}/panel",
            };
        }

        var repair = await orders.FindRepairRequestAsync(order.Id, cancellationToken) ?? throw new InvalidOperationException("La solicitud ya no existe.");

        return new NewOrderModel
        {
            OrderNumber = RepairRequestRules.FormatNumber(order.Number),
            CustomerName = customer.Name,
            Phone = customer.Phone,
            Brand = repair.BrandName,
            Symptoms = OrderEmailFacts.SymptomText(repair),
            ApartmentCount = repair.ApartmentCount,
            Address = $"{order.Address}, {order.City}",
            Appointment = appointment is null ? null : OrderTexts.AppointmentText(appointment.StartUtc),
            Total = order.Total is { } total ? OrderEmailFacts.Money(total) : null,
            PanelLink = $"{web.Root}/panel",
        };
    }
}

/// <summary>«Liberamos tu orden» (TIE-07): se arma al enviar, con la orden ya cancelada y el punto y la hora que tenía.</summary>
public sealed class StoreOrderReleasedModelProvider(IOrderStore orders, IPickupStore pickupStore) : IEmailModelProvider
{
    public EmailTemplate Template => EmailTemplate.StoreOrderReleased;

    public async Task<IEmailModel> BuildAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
    {
        var order = await orders.FindOrderAsync(email.ReferenceId, cancellationToken) ?? throw new InvalidOperationException("La orden ya no existe.");
        var customer = await orders.FindCustomerAsync(order.CustomerId, cancellationToken) ?? throw new InvalidOperationException("El cliente ya no existe.");
        var lines = await orders.ListLinesAsync(order.Id, cancellationToken);
        var (point, pickupAt) = await OrderEmailFacts.PickupAsync(order, pickupStore, cancellationToken);

        return new StoreOrderReleasedModel
        {
            Name = customer.Name.Split(' ')[0],
            OrderNumber = RepairRequestRules.FormatNumber(order.Number),
            PickupAt = pickupAt,
            PickupPoint = point,
            Products = string.Join("; ", lines.Select(l => $"{l.Quantity} × {l.ProductName}")),
        };
    }
}

/// <summary>«Comprobante recibido» (TIE-03): se arma al enviar, con la orden y el cliente tal como están.</summary>
public sealed class ProofReceivedModelProvider(IOrderStore orders, WebOptions web) : IEmailModelProvider
{
    public EmailTemplate Template => EmailTemplate.ProofReceived;

    public async Task<IEmailModel> BuildAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
    {
        var order = await orders.FindOrderAsync(email.ReferenceId, cancellationToken) ?? throw new InvalidOperationException("La orden ya no existe.");
        var customer = await orders.FindCustomerAsync(order.CustomerId, cancellationToken) ?? throw new InvalidOperationException("El cliente ya no existe.");
        return new ProofReceivedModel
        {
            OrderNumber = RepairRequestRules.FormatNumber(order.Number),
            CustomerName = customer.Name,
            Service = OrderTexts.ServiceOf(order),
            Total = order.Total is { } total ? OrderEmailFacts.Money(total) : null,
            PanelLink = $"{web.Root}/panel/ordenes/{order.Id}",
        };
    }
}
