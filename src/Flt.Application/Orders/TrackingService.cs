using System.Net;
using Flt.Application.Common;
using Flt.Domain.Agenda;

namespace Flt.Application.Orders;

public sealed class TrackingService(IOrderStore orders) : ITrackingService
{
    public async Task<TrackingDto> GetAsync(string trackingCode, CancellationToken cancellationToken)
    {
        var order = string.IsNullOrWhiteSpace(trackingCode) || trackingCode.Length > 64 ? null : await orders.FindOrderByTrackingCodeAsync(trackingCode, cancellationToken);
        if (order is null) throw NotFound();

        var repair = await orders.FindRepairRequestAsync(order.Id, cancellationToken);
        var appointment = await orders.FindAppointmentAsync(order.Id, cancellationToken);
        TrackingAppointmentDto? visit = null;
        if (appointment is not null)
        {
            var (date, minute) = LocalTime.FromUtc(appointment.StartUtc);
            var (_, endMinute) = LocalTime.FromUtc(appointment.EndUtc);
            visit = new TrackingAppointmentDto($"{date:yyyy-MM-dd}", Clock(minute), Clock(endMinute), appointment.Status.ToString());
        }

        return new TrackingDto(
            Flt.Domain.Orders.RepairRequestRules.FormatNumber(order.Number), order.Status.ToString(), OrderTexts.RepairService, repair?.BrandName ?? "",
            order.Address, order.City, order.Total, order.PaymentMethod.ToString(), DateTime.SpecifyKind(order.CreatedAtUtc, DateTimeKind.Utc), visit);
    }

    // Un código que no existe y uno mal escrito responden igual: no se confirma ni se descarta nada.
    private static ApiException NotFound() => new(HttpStatusCode.NotFound, ErrorCodes.OrderNotFound, "No encontramos esa orden. Revisa el enlace que te enviamos por correo.");

    private static string Clock(int minute) => $"{minute / 60:00}:{minute % 60:00}";
}
