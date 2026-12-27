using Flt.Api.RateLimiting;
using Flt.Application.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Flt.Api.Bot;

/// <summary>
/// Todo lo que cuelga de <c>/v1/bot</c> parte de aquí: solo abre con la clave del chatbot (esquema <c>ChatbotKey</c>,
/// política «solo chatbot») y cuenta con el límite del chatbot. Ninguna ruta del panel acepta esa clave.
/// </summary>
[ApiController]
[Route("v1/bot")]
[Authorize(AuthenticationSchemes = ChatbotKeyDefaults.Scheme, Policy = AuthorizationPolicies.ChatbotOnly)]
[EnableRateLimiting(RateLimitPolicies.Chatbot)]
public abstract class BotControllerBase : ControllerBase;
