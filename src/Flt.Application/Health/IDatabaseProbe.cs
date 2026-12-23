namespace Flt.Application.Health;

/// <summary>Comprueba si la base de datos responde.</summary>
public interface IDatabaseProbe
{
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken);
}
