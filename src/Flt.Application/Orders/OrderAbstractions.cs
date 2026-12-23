using Flt.Domain.Agenda;
using Flt.Domain.Orders;

namespace Flt.Application.Orders;

public interface IOrderStore
{
    Task<Customer?> FindCustomerByEmailAsync(string normalizedEmail, CancellationToken cancellationToken);

    void AddCustomer(Customer customer);

    void AddOrder(Order order);

    void AddRepairRequest(RepairRequest repair);

    /// <summary>El siguiente consecutivo. No se repite aunque dos clientes manden a la vez.</summary>
    Task<int> NextNumberAsync(CancellationToken cancellationToken);

    Task<Order?> FindOrderByTrackingCodeAsync(string trackingCode, CancellationToken cancellationToken);

    Task<Order?> FindOrderAsync(Guid id, CancellationToken cancellationToken);

    Task<Customer?> FindCustomerAsync(Guid id, CancellationToken cancellationToken);

    Task<RepairRequest?> FindRepairRequestAsync(Guid orderId, CancellationToken cancellationToken);

    Task<Appointment?> FindAppointmentAsync(Guid orderId, CancellationToken cancellationToken);

    Task SaveAsync(CancellationToken cancellationToken);
}

public interface IRepairService
{
    /// <summary>Crea la orden Pendiente con su cliente, su solicitud, sus fotos y su cita (si hay). Todo o nada.</summary>
    Task<OrderCreatedDto> CreateAsync(CreateRepairRequest request, Flt.Domain.Orders.OrderChannel channel, CancellationToken cancellationToken);
}

public interface ITrackingService
{
    /// <summary>La orden de ese enlace privado. Si el código no existe, no se da ninguna pista (SEG-01).</summary>
    Task<TrackingDto> GetAsync(string trackingCode, CancellationToken cancellationToken);
}

/// <summary>Los textos de una orden que comparten la pantalla y los correos.</summary>
public static class OrderTexts
{
    public const string RepairService = "Evaluación de intercomunicador";

    /// <summary>«Miércoles 23, 11:00 a. m.», en hora de Santo Domingo.</summary>
    public static string AppointmentText(DateTime startUtc)
    {
        string[] days = ["Domingo", "Lunes", "Martes", "Miércoles", "Jueves", "Viernes", "Sábado"];
        var local = Flt.Domain.Agenda.LocalTime.FromUtc(startUtc);
        var date = local.Day;
        var hour = local.Minute / 60;
        var minutes = local.Minute % 60;
        var twelve = hour % 12 == 0 ? 12 : hour % 12;
        return $"{days[(int)date.DayOfWeek]} {date.Day}, {twelve}:{minutes:00} {(hour < 12 ? "a. m." : "p. m.")}";
    }
}
