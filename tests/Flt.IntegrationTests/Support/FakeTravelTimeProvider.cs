using Flt.Application.Visits;

namespace Flt.IntegrationTests.Support;

/// <summary>El servicio de rutas de las pruebas: distancia fija y, si se pide, falla. Cuenta las llamadas: nunca se usa Google real.</summary>
public sealed class FakeTravelTimeProvider : ITravelTimeProvider
{
    private int _calls;

    public decimal Meters { get; set; } = 8440;
    public int Seconds { get; set; } = 900;
    public bool Fails { get; set; }

    /// <summary>Espera antes de responder: sirve para probar peticiones a la vez.</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>Responde las primeras N llamadas y falla las siguientes (null: no aplica).</summary>
    public int? FailsAfter { get; set; }
    public int Calls => Volatile.Read(ref _calls);
    public GeoPoint? LastFrom { get; private set; }
    public GeoPoint? LastTo { get; private set; }

    public async Task<TravelRoute> GetRouteAsync(GeoPoint from, GeoPoint to, CancellationToken cancellationToken)
    {
        var call = Interlocked.Increment(ref _calls);
        LastFrom = from;
        LastTo = to;
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
        if (Fails || (FailsAfter is { } n && call > n)) throw new TravelProviderException("El servicio de rutas no responde.");
        return new TravelRoute(Meters, Seconds);
    }
}
