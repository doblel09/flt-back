using Flt.Application.Catalog;
using Flt.Domain.Agenda;
using Flt.Domain.Catalog;
using Flt.Domain.Orders;

namespace Flt.Application.Orders;

public interface IOrderStore
{
    Task<Customer?> FindCustomerByEmailAsync(string normalizedEmail, CancellationToken cancellationToken);

    /// <summary>REP-08: el cliente sin correo se une por su teléfono (solo cifras).</summary>
    Task<Customer?> FindCustomerByPhoneAsync(string normalizedPhone, CancellationToken cancellationToken);

    void AddCustomer(Customer customer);

    void AddOrder(Order order);

    void AddRepairRequest(RepairRequest repair);

    /// <summary>El siguiente consecutivo. No se repite aunque dos clientes manden a la vez.</summary>
    Task<int> NextNumberAsync(CancellationToken cancellationToken);

    Task<Order?> FindOrderByTrackingCodeAsync(string trackingCode, CancellationToken cancellationToken);

    Task<Order?> FindOrderForUpdateAsync(Guid id, CancellationToken cancellationToken);

    Task<Order?> FindOrderByTrackingCodeForUpdateAsync(string trackingCode, CancellationToken cancellationToken);

    Task<Appointment?> FindAppointmentForUpdateAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Las órdenes, opcionalmente de un estado y solo de los tipos dados (el panel muestra a cada rol los tipos de su área).</summary>
    Task<IReadOnlyList<OrderListRow>> ListOrdersAsync(OrderStatus? status, IReadOnlyCollection<OrderType> types, CancellationToken cancellationToken);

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


    // ---- 021: compra con instalación ----

    void AddLine(OrderLine line);

    Task<IReadOnlyList<OrderLine>> ListLinesAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Los productos sin seguimiento de cambios, para leer su precio, existencia y minutos de instalación.</summary>
    Task<IReadOnlyList<Product>> ListProductsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// EQU-05: baja la existencia con un UPDATE condicionado por producto, dentro de la transacción en curso. Devuelve el primer producto
    /// que no alcanza (sin seguir) o null si todo bajó; quien llama decide deshacer.
    /// </summary>
    Task<Guid?> DeductStockAsync(IReadOnlyList<(Guid ProductId, int Quantity)> lines, CancellationToken cancellationToken);

    /// <summary>Guarda la orden y baja la existencia en una sola transacción (sin cita). Devuelve el producto que no alcanzó, y entonces no guarda nada.</summary>
    Task<Guid?> SaveDeductingStockAsync(IReadOnlyList<(Guid ProductId, int Quantity)> lines, CancellationToken cancellationToken);

    /// <summary>
    /// EQU-05: guarda los cambios de la orden y, si es de equipos y no se había hecho, devuelve su existencia. Una sola vez: la marca se
    /// pone con un UPDATE condicionado en la misma transacción, así dos cancelaciones a la vez no devuelven dos veces.
    /// </summary>
    Task SaveRestoringStockAsync(Order order, CancellationToken cancellationToken);

    /// <summary>
    /// 025: guarda la cancelación de una orden de tienda y, en una sola transacción, devuelve su existencia (una sola vez) y libera su recogida.
    /// Devuelve true solo a quien devolvió la existencia: así, si dos cancelaciones coinciden, solo una avisa al cliente.
    /// </summary>
    Task<bool> SaveCancelledStoreOrderAsync(Order order, CancellationToken cancellationToken);

    /// <summary>
    /// 026: guarda la entrega de una orden de tienda (y el pago en efectivo que se registró con ella) solo si la orden sigue Pendiente en la base de datos,
    /// con un UPDATE condicionado dentro de la transacción. Devuelve false, sin guardar nada, si otra petición la entregó o la canceló antes.
    /// </summary>
    Task<bool> SaveDeliveredStoreOrderAsync(Order order, CancellationToken cancellationToken);

    /// <summary>TIE-07: las órdenes de tienda pendientes cuya hora de recogida es esa o anterior, con seguimiento de cambios.</summary>
    Task<IReadOnlyList<Order>> ListPendingStoreOrdersPickedUpBeforeForUpdateAsync(DateTime pickupAtOrBeforeUtc, CancellationToken cancellationToken);

    Task SaveAsync(CancellationToken cancellationToken);
}

public sealed record OrderListRow(Order Order, Customer Customer, Appointment? Appointment);

public interface IOrderManagementService
{
    Task<IReadOnlyList<OrderListItemDto>> ListAsync(string? status, ProductAccess access, CancellationToken cancellationToken);

    Task<OrderDetailDto> GetAsync(Guid id, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>CIT-07: aprueba la cita pendiente y avisa al cliente.</summary>
    Task<OrderDetailDto> ApproveAsync(Guid id, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>CIT-07: rechaza con motivo; la hora queda libre y el cliente recibe un correo.</summary>
    Task<OrderDetailDto> RejectAsync(Guid id, RejectAppointmentRequest request, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>CIT-07, CIT-08: propone otra hora, apartada 24 horas.</summary>
    Task<OrderDetailDto> ProposeAsync(Guid id, ProposeAppointmentRequest request, ProductAccess access, CancellationToken cancellationToken);

    Task<OrderDetailDto> AddNoteAsync(Guid id, AddNoteRequest request, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>REP-04: la visita se hizo; con notas internas y sin pedir un precio de reparación.</summary>
    Task<OrderDetailDto> EvaluateAsync(Guid id, EvaluateVisitRequest request, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>REP-05: registra el pago recibido.</summary>
    Task<OrderDetailDto> RegisterPaymentAsync(Guid id, RegisterPaymentRequest request, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>EQU-06: recibe el pago inicial de una compra aprobada y emite su factura con ese pago como el primero. Todo o nada.</summary>
    Task<OrderDetailDto> RegisterInitialPaymentAsync(Guid id, RegisterInitialPaymentRequest request, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>EQU-06: pasa una compra de equipos a En camino (con el pago inicial) o a Instalada.</summary>
    Task<OrderDetailDto> ChangeStatusAsync(Guid id, ChangeOrderStatusRequest request, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>REP-05: cierra la orden si ya tiene su pago. EQU-07: una compra de equipos se cierra instalada y sin saldo.</summary>
    Task<OrderDetailDto> CloseAsync(Guid id, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>025: cancela una orden de tienda pendiente: devuelve la existencia y libera la recogida. Vendedor o administrador.</summary>
    Task<OrderDetailDto> CancelAsync(Guid id, CancelOrderRequest request, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>TIE-07: cambia el punto o la hora de recogida de una orden de tienda pendiente; el plazo de 48 horas corre desde la hora nueva.</summary>
    Task<OrderDetailDto> ChangePickupAsync(Guid id, ChangePickupRequest request, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>TIE-04 (026): entrega una orden de tienda pendiente con el pago confirmado (efectivo registrado o comprobante aprobado); la orden pasa a Closed.</summary>
    Task<OrderDetailDto> DeliverAsync(Guid id, DeliverOrderRequest request, ProductAccess access, CancellationToken cancellationToken);
}

public interface IRepairService
{
    /// <summary>Crea la orden Pendiente con su cliente, su solicitud, sus fotos y su cita (si hay). Todo o nada.</summary>
    Task<OrderCreatedDto> CreateAsync(CreateRepairRequest request, Flt.Domain.Orders.OrderChannel channel, CancellationToken cancellationToken, Guid? draftId = null);
}

public interface IEquipmentOrderService
{
    /// <summary>EQU-02 a EQU-05: crea la orden de equipos con su cliente, sus líneas, su cita y la existencia ya reservada. Todo o nada.</summary>
    Task<OrderCreatedDto> CreateAsync(CreateEquipmentOrderRequest request, Flt.Domain.Orders.OrderChannel channel, CancellationToken cancellationToken, Guid? draftId = null);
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

    public const string EquipmentService = "Compra de equipos con instalación";

    public const string StoreService = "Compra de electrónicos";

    public static string ServiceOf(Order order) => order.IsStore ? StoreService : order.IsEquipment ? EquipmentService : RepairService;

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
