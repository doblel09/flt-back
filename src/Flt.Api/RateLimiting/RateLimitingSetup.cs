using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Flt.Api.Bot;
using Flt.Application.Common;
using Flt.Application.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Flt.Api.RateLimiting;

/// <summary>
/// Límites de uso (LIM-01 a LIM-04). Todas las peticiones pasan por un límite general: por cuenta si hay sesión, por
/// clave si es la del chatbot y por visitante si no. Las rutas delicadas (acceso, enlace de contraseña, órdenes, chatbot) suman el suyo.
/// Los valores salen de la configuración, no del código. Cada bloqueo queda en el registro.
/// </summary>
public static class RateLimitingSetup
{
    private const string KeyAccount = "cuenta";
    private const string KeyVisitor = "visitante";
    private const string KeyConversation = "conversación";
    private const string KeyApiKey = "clave";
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

                // La clave del chatbot válida cuenta aparte, por clave, con todas sus conversaciones. No es una cuenta del panel
                // ni un visitante: una clave inventada sí cuenta como visitante, para que no se pueda adivinar sin tope.
                if (ChatbotKeyDefaults.TryGetApiKeyId(context.User, out var apiKey))
                    return Window(context, RateLimitPolicies.ChatbotKey, KeyApiKey, apiKey.ToString(), limits.ChatbotKey);

                if (Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var account))
                    return Window(context, RateLimitPolicies.Panel, KeyAccount, account.ToString(), limits.Panel);

                return Window(context, RateLimitPolicies.Public, KeyVisitor, visitors.Resolve(context), limits.Public);
            });

            o.AddPolicy(RateLimitPolicies.AuthAttempts, c => Window(c, RateLimitPolicies.AuthAttempts, KeyVisitor, visitors.Resolve(c), limits.AuthAttempts));
            o.AddPolicy(RateLimitPolicies.PasswordLink, c => Window(c, RateLimitPolicies.PasswordLink, KeyVisitor, visitors.Resolve(c), limits.PasswordLink));
            o.AddPolicy(RateLimitPolicies.Orders, c => Window(c, RateLimitPolicies.Orders, KeyVisitor, visitors.Resolve(c), limits.Orders));
            o.AddPolicy(RateLimitPolicies.Uploads, c => Window(c, RateLimitPolicies.Uploads, KeyVisitor, visitors.Resolve(c), limits.Uploads));
            o.AddPolicy(RateLimitPolicies.Holds, c => Window(c, RateLimitPolicies.Holds, KeyVisitor, visitors.Resolve(c), limits.Holds));
            o.AddPolicy(RateLimitPolicies.DraftLinks, c => Window(c, RateLimitPolicies.DraftLinks, KeyVisitor, visitors.Resolve(c), limits.DraftLinks));
            // LIM-01: por clave y conversación, solo con una clave válida. Sin ella, la cabecera X-Conversation-Id no existe
            // para nosotros: la petición es de un visitante.
            o.AddPolicy(RateLimitPolicies.Chatbot, c =>
                ChatbotKeyDefaults.TryGetApiKeyId(c.User, out var apiKey)
                    ? Window(c, RateLimitPolicies.Chatbot, KeyConversation, $"{apiKey}/{c.User.FindFirstValue(ChatbotKeyDefaults.ConversationClaim) ?? "-"}", limits.Chatbot)
                    : Window(c, RateLimitPolicies.Chatbot, KeyVisitor, visitors.Resolve(c), limits.Chatbot));

            // 028.5: crear borradores cuenta por clave y conversación (como el límite del chatbot) y, además, sin una clave válida, por visitante.
            o.AddPolicy(RateLimitPolicies.ChatbotDrafts, c =>
                ChatbotKeyDefaults.TryGetApiKeyId(c.User, out var apiKey)
                    ? Window(c, RateLimitPolicies.ChatbotDrafts, KeyConversation, $"{apiKey}/{c.User.FindFirstValue(ChatbotKeyDefaults.ConversationClaim) ?? "-"}", limits.ChatbotDrafts)
                    : Window(c, RateLimitPolicies.ChatbotDrafts, KeyVisitor, visitors.Resolve(c), limits.ChatbotDrafts));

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
                // 028.9 (END-08): la subida anónima tiene su propio código y texto, aprobados por el dueño.
                var error = http.Items[BlockedItem] is Partition { Policy: RateLimitPolicies.Uploads }
                    ? new ErrorDto(ErrorCodes.UploadsTooMany, "Subiste muchas fotos en poco tiempo. Intenta de nuevo en un rato.", new { retryAfterSeconds = seconds })
                    : new ErrorDto(ErrorCodes.TooManyRequests, $"Hiciste muchas solicitudes. Espera {Describe(seconds)} e intenta de nuevo.", new { retryAfterSeconds = seconds });
                await http.Response.WriteAsJsonAsync(error, cancellationToken);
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
