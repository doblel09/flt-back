using Flt.Application.Comun;

namespace Flt.Application.Salud;

public interface ISaludService
{
    Task<SaludResultado> ObtenerAsync(CancellationToken cancellationToken);
}

public sealed class SaludService(IBaseDatosSonda sonda, IClock clock) : ISaludService
{
    public async Task<SaludResultado> ObtenerAsync(CancellationToken cancellationToken)
    {
        var disponible = await sonda.EstaDisponibleAsync(cancellationToken);
        return disponible
            ? new SaludResultado(true, new SaludDto("ok", clock.AhoraSantoDomingo))
            : new SaludResultado(false, null);
    }
}
