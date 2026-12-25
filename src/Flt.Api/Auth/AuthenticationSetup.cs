using Flt.Application.Auth;
using Flt.Application.Common;
using Flt.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using System.Security.Claims;

namespace Flt.Api.Auth;

public static class AuthenticationSetup
{
    /// <summary>
    /// El token de acceso viaja en una cookie HttpOnly. Además de la firma y el vencimiento, en cada petición se
    /// comprueba en la base que la sesión siga abierta y el usuario activo (así se puede cortar una sesión al instante).
    /// </summary>
    public static IServiceCollection AddFltAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer()
            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, Flt.Api.Bot.ChatbotKeyHandler>(Flt.Api.Bot.ChatbotKeyDefaults.Scheme, _ => { }); // 027
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<AuthOptions, IClock>((jwt, auth, clock) =>
            {
                jwt.TokenValidationParameters = TokenService.Parameters(TokenService.AccessAudience, clock, auth);
                jwt.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        context.Token = context.Request.Cookies[AuthCookies.Access];
                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async context =>
                    {
                        var principal = context.Principal!;
                        if (!Guid.TryParse(principal.FindFirstValue(TokenService.SessionIdClaim), out var sessionId)
                            || !Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
                            || principal.FindFirstValue(ClaimTypes.Role) is not { } role)
                        {
                            context.Fail("El token no trae sesión.");
                            return;
                        }

                        var validator = context.HttpContext.RequestServices.GetRequiredService<ISessionValidator>();
                        if (!await validator.IsValidAsync(sessionId, userId, role, context.HttpContext.RequestAborted))
                            context.Fail("La sesión ya no es válida.");
                    },
                };
            });

        services.AddSingleton<AuthCookies>();

        // La tarea que borra sesiones vencidas. Las pruebas (y quien lo necesite) la apagan con Auth:SessionCleanup:Enabled.
        if (configuration.GetValue("Auth:SessionCleanup:Enabled", true))
            services.AddHostedService<SessionCleanupService>();
        return services;
    }
}
