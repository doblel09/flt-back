namespace Flt.Infrastructure.Visits;

public sealed class TravelOptions
{
    public const string SectionName = "Travel";

    public string Provider { get; set; } = "Google";

    /// <summary>Tope de consultas al servicio de rutas por día (Santo Domingo). Vacío: sin tope propio; manda la cuota de Google.</summary>
    public int? DailyLimit { get; set; }

    public GoogleTravelOptions Google { get; set; } = new();

    public TravelLimitsOptions Limits { get; set; } = new();
}

/// <summary>TAR-09: cuántos puntos distintos puede calcular cada sesión y cada IP dentro de la ventana.</summary>
public sealed class TravelLimitsOptions
{
    public int PerSession { get; set; } = 2;

    public int PerIp { get; set; } = 4;

    public int WindowHours { get; set; } = 24;

    public TimeSpan Window => TimeSpan.FromHours(WindowHours);
}

public sealed class GoogleTravelOptions
{
    /// <summary>Clave de Google Routes. Sale del entorno; nunca del repositorio.</summary>
    public string? ApiKey { get; set; }

    public int TimeoutSeconds { get; set; } = 10;
}
