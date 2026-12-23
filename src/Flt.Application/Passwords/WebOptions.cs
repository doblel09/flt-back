namespace Flt.Application.Passwords;

/// <summary>Dónde vive la web. Sale del entorno (WEB_BASE_URL): el dominio todavía no está definido.</summary>
public sealed class WebOptions
{
    public const string SectionName = "Web";

    public string? BaseUrl { get; set; }

    /// <summary>La dirección sin la barra final, lista para pegarle una ruta.</summary>
    public string Root => (BaseUrl ?? "").TrimEnd('/');
}
