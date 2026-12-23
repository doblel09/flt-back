namespace Flt.Domain.Orders;

/// <summary>Qué área atiende cada tipo de orden (025, como las facturas de 020): reparaciones y compra de equipos son de intercomunicación; la tienda, de electrónicos.</summary>
public static class OrderAreas
{
    public static Area AreaOf(OrderType type) => type == OrderType.Store ? Area.Electronics : Area.Intercom;

    /// <summary>Los tipos de orden que ve quien tiene acceso a esas áreas.</summary>
    public static IReadOnlyList<OrderType> TypesFor(bool intercom, bool electronics)
        => Enum.GetValues<OrderType>().Where(t => AreaOf(t) == Area.Intercom ? intercom : electronics).ToList();
}
