using Flt.Application.Visits;

namespace Flt.IntegrationTests.Support;

/// <summary>El servicio de rutas de las pruebas: distancia fija y, si se pide, falla.</summary>
public sealed class FakeTravelTimeProvider : ITravelTimeProvider
{
    public decimal Meters { get; set; } = 8440;
    public int Seconds { get; set; } = 900;
    public bool Fails { get; set; }

    /// <summary>Responde las primeras N llamadas y falla las siguientes (null: no aplica).</summary>
    public int? FailsAfter { get; set; }
    public int Calls { get; private set; }
    public GeoPoint? LastFrom { get; private set; }
    public GeoPoint? LastTo { get; private set; }

    public Task<TravelRoute> GetRouteAsync(GeoPoint from, GeoPoint to, CancellationToken cancellationToken)
    {
        Calls++;
        LastFrom = from;
        LastTo = to;
        if (Fails || (FailsAfter is { } n && Calls > n)) throw new TravelProviderException("El servicio de rutas no responde.");
        return Task.FromResult(new TravelRoute(Meters, Seconds));
    }
}
