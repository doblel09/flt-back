using Flt.Api.RateLimiting;

namespace Flt.Api;

/// <summary>
/// 028.9 (END-02, END-11): en Production la API arranca aunque falte configuración de publicación, pero lo deja dicho en el registro.
/// Son avisos, no errores: un servidor puede estar probándose antes de tener dominio.
/// </summary>
public static class ProductionAdvisories
{
    public static void Log(ILogger logger, IHostEnvironment environment, VisitorResolver visitors, string? allowedHosts)
    {
        if (!environment.IsProduction()) return;

        if (visitors.TrustedCount == 0)
            logger.LogWarning(
                "RateLimits:TrustedProxies está vacío: la API no conoce la red del túnel y los límites por visitante son compartidos " +
                "(todos cuentan como la dirección del túnel). Define RATE_LIMIT_TRUSTED_PROXIES en .env (ver docs/publicar-seguro.md).");

        if (string.IsNullOrWhiteSpace(allowedHosts) || allowedHosts.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains("*"))
            logger.LogWarning(
                "AllowedHosts es «*»: la API acepta cualquier nombre de host. Fija ALLOWED_HOSTS en .env con el dominio de la API (por ejemplo api.ejemplo.com).");
    }
}
