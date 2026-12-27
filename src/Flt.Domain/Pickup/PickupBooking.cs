namespace Flt.Domain.Pickup;

public enum PickupBookingStatus { Held, Confirmed, Released }

/// <summary>
/// Una recogida que ocupa un lugar en la hora de un punto (TIE-01). Held ocupa mientras no venza su apartado; Confirmed ocupa hasta que se libera;
/// Released y los apartados vencidos ya no ocupan. La orden de tienda (025) las crea, las confirma y las libera.
/// </summary>
public sealed class PickupBooking
{
    // Para EF Core.
    private PickupBooking() { }

    public Guid Id { get; private set; }
    public Guid PickupPointId { get; private set; }

    /// <summary>El inicio de la hora, en UTC.</summary>
    public DateTime StartUtc { get; private set; }

    public PickupBookingStatus Status { get; private set; }

    /// <summary>Hasta cuándo vale un apartado (Held). Vacío en los demás estados.</summary>
    public DateTime? HeldUntilUtc { get; private set; }

    /// <summary>La orden de tienda a la que pertenece; vacía mientras es solo un apartado.</summary>
    public Guid? OrderId { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public static PickupBooking Hold(Guid pickupPointId, DateTime startUtc, DateTime heldUntilUtc, DateTime nowUtc)
        => new() { Id = Guid.NewGuid(), PickupPointId = pickupPointId, StartUtc = startUtc, Status = PickupBookingStatus.Held, HeldUntilUtc = heldUntilUtc, CreatedAtUtc = nowUtc };

    public static PickupBooking Confirmed(Guid pickupPointId, DateTime startUtc, Guid? orderId, DateTime nowUtc)
        => new() { Id = Guid.NewGuid(), PickupPointId = pickupPointId, StartUtc = startUtc, Status = PickupBookingStatus.Confirmed, OrderId = orderId, CreatedAtUtc = nowUtc };

    public void Confirm(Guid? orderId)
    {
        Status = PickupBookingStatus.Confirmed;
        HeldUntilUtc = null;
        OrderId = orderId;
    }

    public void Release()
    {
        Status = PickupBookingStatus.Released;
        HeldUntilUtc = null;
    }

    /// <summary>Ocupa un lugar de la hora en este momento.</summary>
    public bool OccupiesAt(DateTime nowUtc) => Status switch
    {
        PickupBookingStatus.Confirmed => true,
        PickupBookingStatus.Held => HeldUntilUtc > nowUtc,
        _ => false,
    };
}
