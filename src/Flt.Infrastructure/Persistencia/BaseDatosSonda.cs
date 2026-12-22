using Flt.Application.Salud;

namespace Flt.Infrastructure.Persistencia;

public sealed class BaseDatosSonda(FltDbContext db) : IBaseDatosSonda
{
    public async Task<bool> EstaDisponibleAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await db.Database.CanConnectAsync(cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
