namespace Flt.Domain;

/// <summary>República Dominicana está en UTC-4 todo el año: la hora se guarda en UTC y se muestra con este desfase.</summary>
public static class SantoDomingoTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(-4);
}
