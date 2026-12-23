namespace Flt.Infrastructure.Visits;

/// <summary>De dónde sale la distancia: <c>Google</c> (carretera, producción) o <c>StraightLine</c> (línea recta, solo desarrollo y pruebas E2E).</summary>
public sealed class TravelOptions
{
    public const string SectionName = "Travel";

    public string Provider { get; set; } = "Google";

    public GoogleTravelOptions Google { get; set; } = new();
}

public sealed class GoogleTravelOptions
{
    /// <summary>Clave de Google Routes. Sale del entorno; nunca del repositorio.</summary>
    public string? ApiKey { get; set; }

    public int TimeoutSeconds { get; set; } = 10;
}
