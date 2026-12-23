using Flt.Api.RateLimiting;
using Flt.Application.Orders;
using Flt.Domain.Orders;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Flt.Api.Controllers;

/// <summary>La orden de electrónicos que se recogen en un punto (TIE-02, TIE-05). Público. Sin reglas: las aplica el servicio.</summary>
[ApiController]
[AllowAnonymous]
public sealed class StoreOrdersController(IStoreOrderService store) : ControllerBase
{
    [HttpPost("v1/orders/store")]
    [EnableRateLimiting(RateLimitPolicies.Orders)]
    [ProducesResponseType<StoreOrderCreatedDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(CreateStoreOrderRequest request, CancellationToken cancellationToken)
    {
        // El chatbot se identifica con su cabecera; toda otra solicitud viene de la web.
        var channel = Request.Headers.ContainsKey(RateLimitingSetup.ChatbotClientHeader) ? OrderChannel.Chatbot : OrderChannel.Web;
        var created = await store.CreateAsync(request, channel, cancellationToken);
        return Created($"/v1/orders/{created.Id}", created);
    }

    /// <summary>TIE-02: las cuentas activas donde transferir. Solo banco, titular y número.</summary>
    [HttpGet("v1/bank-accounts")]
    [ProducesResponseType<TransferAccountsDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> BankAccounts(CancellationToken cancellationToken) => Ok(await store.ListTransferAccountsAsync(cancellationToken));
}
