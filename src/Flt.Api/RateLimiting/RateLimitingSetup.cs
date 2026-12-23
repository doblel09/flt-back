using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Flt.Application.Common;
using Flt.Application.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Flt.Api.RateLimiting;

/// <summary>
/// Límites de uso (LIM-01 a LIM-04). Todas las peticiones pasan por un límite general: por cuenta si hay sesión y por
/// visitante si no. Las rutas delicadas (acceso, enlace de contraseña, órdenes, chatbot) suman el suyo.
/// Los valores salen de la configuración, no del código. Cada bloqueo queda en el registro.
/// </summary>
public static class RateLimitingSetup
{
    public const string ChatbotClientHeader = "X-Chatbot-Client";

    private const string KeyAccount = "cuenta";
    private const string KeyVisitor = "visitante";
    private const string KeyClient = "cliente";
    private const string BlockedItem = "flt.ratelimit";

    private sealed record Partition(string Policy, string KeyKind, string Key);

    public static IServiceCollection AddFltRateLimiting(this IServiceCollection services)
    {
        services.AddSingleton<VisitorResolver>();
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<RateLimitOptions, VisitorResolver, ILoggerFactory>((o, limits, visitors, loggers) =>
        {
            var logger = loggers.CreateLogger("Flt.RateLimiting");
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                // El estado del servicio y el permiso previo de CORS no se cuentan: sin ellos nada podría vigilarlos.
                if (HttpMethods.IsOptions(context.Request.Method) || context.Request.Path.StartsWithSegments("/v1/health"))
                    return RateLimitPartition.GetNoLimiter("exempt");

                if (Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var account))
                    return Window(context, RateLimitPolicies.Panel, KeyAccount, account.ToString(), limits.Panel);

                return Window(context, RateLimitPolicies.Public, KeyVisitor, visitors.Resolve(context), limits.Public);
            });

            o.AddPolicy(RateLimitPolicies.AuthAttempts, c => Window(c, RateLimitPolicies.AuthAttempts, KeyVisitor, visitors.Resolve(c), limits.AuthAttempts));
            o.AddPolicy(RateLimitPolicies.PasswordLink, c => Window(c, RateLimitPolicies.PasswordLink, KeyVisitor, visitors.Resolve(c), limits.PasswordLink));
            o.AddPolicy(RateLimitPolicies.Orders, c => Window(c, RateLimitPolicies.Orders, KeyVisitor, visitors.Resolve(c), limits.Orders));
            o.AddPolicy(RateLimitPolicies.Chatbot, c =>
            {
                var client = c.Request.Headers[ChatbotClientHeader].ToString().Trim();
                return client.Length > 0
                    ? Window(c, RateLimitPolicies.Chatbot, KeyClient, client.Length > 100 ? client[..100] : client, limits.Chatbot)
                    : Window(c, RateLimitPolicies.Chatbot, KeyVisitor, visitors.Resolve(c), limits.Chatbot);
            });

            o.OnRejected = async (context, cancellationToken) =>
            {
                var http = context.HttpContext;
                var seconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                    ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                    : 60;

                if (http.Items[BlockedItem] is Partition p)
                    logger.LogWarning("Bloqueo por límite de uso: política {Policy}, {KeyKind} {Key}, ruta {Path}, reintentar en {RetryAfterSeconds} s.",
                        p.Policy, p.KeyKind, p.Key, http.Request.Path.Value, seconds);

                http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                await http.Response.WriteAsJsonAsync(
                    new ErrorDto(ErrorCodes.TooManyRequests, $"Hiciste muchas solicitudes. Espera {Describe(seconds)} e intenta de nuevo.", new { retryAfterSeconds = seconds }),
                    cancellationToken);
            };
        });
        return services;
    }

    // La última partición evaluada es la que rechazó: la cadena se detiene en el primer límite que no deja pasar.
    private static RateLimitPartition<string> Window(HttpContext context, string policy, string keyKind, string key, RateLimitRule rule)
    {
        context.Items[BlockedItem] = new Partition(policy, keyKind, key);
        return RateLimitPartition.GetFixedWindowLimiter($"{policy}:{keyKind}:{key}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rule.PermitLimit,
            Window = rule.Window,
            QueueLimit = 0,
            AutoReplenishment = true,
        });
    }

    private static string Describe(int seconds) => seconds switch
    {
        < 60 => seconds == 1 ? "1 segundo" : $"{seconds} segundos",
        < 3600 => (seconds + 59) / 60 == 1 ? "1 minuto" : $"{(seconds + 59) / 60} minutos",
        _ => (seconds + 3599) / 3600 == 1 ? "1 hora" : $"{(seconds + 3599) / 3600} horas",
    };
}
