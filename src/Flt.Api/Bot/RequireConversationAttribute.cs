using System.Net;
using Flt.Application.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Flt.Api.Bot;

/// <summary>
/// Las rutas del chatbot que escriben exigen <c>X-Conversation-Id</c> válido (LIM-01). Corre después de la autorización:
/// sin clave válida la respuesta es 401, porque la cabecera solo se lee con una clave válida.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class RequireConversationAttribute : ActionFilterAttribute
{
    public const string Message = "Falta el identificador de la conversación (X-Conversation-Id) o no es válido: usa de 1 a 100 letras, números, guion o guion bajo.";

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (context.HttpContext.User.FindFirst(ChatbotKeyDefaults.ConversationClaim) is not null)
            return;

        context.Result = new ObjectResult(new ErrorDto(ErrorCodes.ConversationRequired, Message))
        {
            StatusCode = (int)HttpStatusCode.BadRequest,
        };
    }
}
