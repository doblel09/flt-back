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

    Task<Order?> FindOrderForUpdateAsync(Guid id, CancellationToken cancellationToken);

    Task<Order?> FindOrderByTrackingCodeForUpdateAsync(string trackingCode, CancellationToken cancellationToken);

    Task<Appointment?> FindAppointmentForUpdateAsync(Guid orderId, CancellationToken cancellationToken);

    Task<IReadOnlyList<OrderListRow>> ListOrdersAsync(OrderStatus? status, CancellationToken cancellationToken);

    void AddNote(OrderNote note);

    Task<IReadOnlyList<OrderNote>> ListNotesAsync(Guid orderId, CancellationToken cancellationToken);

    void AddPayment(Payment payment);

    Task<IReadOnlyList<Payment>> ListPaymentsAsync(Guid orderId, CancellationToken cancellationToken);

    Task<Order?> FindOrderAsync(Guid id, CancellationToken cancellationToken);

    Task<Customer?> FindCustomerAsync(Guid id, CancellationToken cancellationToken);

    Task<RepairRequest?> FindRepairRequestAsync(Guid orderId, CancellationToken cancellationToken);

    Task<Appointment?> FindAppointmentAsync(Guid orderId, CancellationToken cancellationToken);

    // ---- 016: borrado de datos ----

    /// <summary>Todas las órdenes de ese cliente, para modificarlas.</summary>
    Task<IReadOnlyList<Order>> ListOrdersByCustomerForUpdateAsync(Guid customerId, CancellationToken cancellationToken);

    /// <summary>Las órdenes Closed o Cancelled con datos, cerradas en esa fecha o antes (SEG-08).</summary>
    Task<IReadOnlyList<Order>> ListClosedBeforeForUpdateAsync(DateTime closedBeforeUtc, CancellationToken cancellationToken);

    Task<Customer?> FindCustomerForUpdateAsync(Guid id, CancellationToken cancellationToken);

    Task<RepairRequest?> FindRepairRequestForUpdateAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Borra las notas internas de la orden.</summary>
    Task RemoveNotesAsync(Guid orderId, CancellationToken cancellationToken);


    Task SaveAsync(CancellationToken cancellationToken);
}

public sealed record OrderListRow(Order Order, Customer Customer, Appointment? Appointment);

public interface IOrderManagementService
{
    Task<IReadOnlyList<OrderListItemDto>> ListAsync(string? status, CancellationToken cancellationToken);

    Task<OrderDetailDto> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>CIT-07: aprueba la cita pendiente y avisa al cliente.</summary>
    Task<OrderDetailDto> ApproveAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>CIT-07: rechaza con motivo; la hora queda libre y el cliente recibe un correo.</summary>
    Task<OrderDetailDto> RejectAsync(Guid id, RejectAppointmentRequest request, CancellationToken cancellationToken);

    /// <summary>CIT-07, CIT-08: propone otra hora, apartada 24 horas.</summary>
    Task<OrderDetailDto> ProposeAsync(Guid id, ProposeAppointmentRequest request, CancellationToken cancellationToken);

    Task<OrderDetailDto> AddNoteAsync(Guid id, AddNoteRequest request, CancellationToken cancellationToken);

    /// <summary>REP-04: la visita se hizo; con notas internas y sin pedir un precio de reparación.</summary>
    Task<OrderDetailDto> EvaluateAsync(Guid id, EvaluateVisitRequest request, CancellationToken cancellationToken);

    /// <summary>REP-05: registra el pago recibido.</summary>
    Task<OrderDetailDto> RegisterPaymentAsync(Guid id, RegisterPaymentRequest request, CancellationToken cancellationToken);

    /// <summary>REP-05: cierra la orden si ya tiene su pago.</summary>
    Task<OrderDetailDto> CloseAsync(Guid id, CancellationToken cancellationToken);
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

    /// <summary>CIT-08: el cliente acepta o rechaza la hora propuesta.</summary>
    Task<TrackingDto> RespondAsync(string trackingCode, ProposalResponseRequest request, CancellationToken cancellationToken);

    /// <summary>CIT-09: el cliente cancela hasta 6 horas antes; después, WhatsApp.</summary>
    Task<TrackingDto> CancelAppointmentAsync(string trackingCode, CancellationToken cancellationToken);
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

public interface IPrivacyService
{
    /// <summary>SEG-07: borra los datos del cliente de esta orden y de todas sus órdenes. Si alguna está abierta, no borra nada. Repetirlo no cambia nada.</summary>
    Task<DataErasedDto> EraseCustomerDataAsync(Guid orderId, EraseCustomerDataRequest request, CancellationToken cancellationToken);

    /// <summary>SEG-08: borra los datos de las órdenes cerradas o canceladas hace 60 días o más. Devuelve cuántas.</summary>
    Task<int> EraseExpiredAsync(CancellationToken cancellationToken);
}
