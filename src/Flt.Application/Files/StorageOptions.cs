namespace Flt.Application.Files;

/// <summary>El almacenamiento de objetos (<c>Storage</c> en la configuración). Los secretos salen del entorno.</summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>Dónde llega la API (dentro de la red de los contenedores): <c>http://garage:3900</c>.</summary>
    public string? Endpoint { get; set; }

    /// <summary>El nombre público del almacenamiento: con él se firman las URL que abre el navegador.</summary>
    public string? PublicUrl { get; set; }

    public string Region { get; set; } = "garage";
    public string Bucket { get; set; } = "flt-files";
    public string? AccessKey { get; set; }
    public string? SecretKey { get; set; }

    /// <summary>Cuánto dura una URL temporal.</summary>
    public int UrlTtlSeconds { get; set; } = 600;

    public int OrphanCleanupIntervalMinutes { get; set; } = 60;
    public bool OrphanCleanupEnabled { get; set; } = true;
}
