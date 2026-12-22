namespace Flt.Application.Comun;

/// <summary>Hora del sistema. La hora se guarda en UTC y se muestra en la de Santo Domingo.</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }

    /// <summary>La misma hora, expresada en Santo Domingo (UTC-4, sin horario de verano).</summary>
    DateTimeOffset AhoraSantoDomingo { get; }
}
