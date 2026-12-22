namespace Flt.Application.Salud;

/// <summary>Comprueba si la base de datos responde.</summary>
public interface IBaseDatosSonda
{
    Task<bool> EstaDisponibleAsync(CancellationToken cancellationToken);
}
