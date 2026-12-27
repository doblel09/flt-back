using System.Security.Claims;
using Flt.Application.Authorization;
using Flt.Domain;
using Microsoft.AspNetCore.Authorization;

namespace Flt.Api.Authorization;

public static class AuthorizationSetup
{
    public static IServiceCollection AddFltAuthorization(this IServiceCollection services)
    {
        services.AddAuthorization(o =>
        {
            o.AddPolicy(AuthorizationPolicies.CanAccessIntercom, p => p.RequireAssertion(c => CanAccess(c.User, Area.Intercom)));
            o.AddPolicy(AuthorizationPolicies.CanAccessElectronics, p => p.RequireAssertion(c => CanAccess(c.User, Area.Electronics)));
            o.AddPolicy(AuthorizationPolicies.CanAccessPanel, p => p.RequireAssertion(c => CanAccess(c.User, Area.Intercom) || CanAccess(c.User, Area.Electronics)));
            o.AddPolicy(AuthorizationPolicies.RequireAdministrator, p => p.RequireAssertion(c => HasRole(c.User, Role.Administrator)));
            // 027: solo la clave del chatbot. No lleva rol: ninguna política del panel la acepta, y esta no acepta una cuenta.
            o.AddPolicy(AuthorizationPolicies.ChatbotOnly, p => p
                .AddAuthenticationSchemes(Flt.Api.Bot.ChatbotKeyDefaults.Scheme)
                .RequireAuthenticatedUser()
                .RequireClaim(Flt.Api.Bot.ChatbotKeyDefaults.ScopeClaim, "Chatbot"));
        });
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, JsonAuthorizationResultHandler>();
        return services;
    }

    private static bool CanAccess(ClaimsPrincipal user, Area area)
        => user.Identity?.IsAuthenticated == true && TryGetRole(user, out var role) && AreaAccess.CanAccess(role, area);

    private static bool HasRole(ClaimsPrincipal user, Role expected)
        => user.Identity?.IsAuthenticated == true && TryGetRole(user, out var role) && role == expected;

    // Solo vale un nombre de rol exacto: "1" o "root" no se convierten.
    private static bool TryGetRole(ClaimsPrincipal user, out Role role)
    {
        role = default;
        var value = user.FindFirstValue(ClaimTypes.Role);
        return value is not null && Enum.GetNames<Role>().Contains(value) && Enum.TryParse(value, out role);
    }
}
