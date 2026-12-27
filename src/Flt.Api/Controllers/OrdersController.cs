using Flt.Application.Authorization;
using Flt.Application.Catalog;
using Flt.Application.Orders;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>
/// Las órdenes en el panel (014). Entra quien tenga alguna área; el servicio revisa el área de cada tipo de orden (025, como las facturas de 020):
/// reparación y compra de equipos son de intercomunicación; la orden de tienda es de electrónicos. Sin reglas aquí.
/// </summary>
[ApiController]
[Route("v1/panel/orders")]
[Authorize(Policy = AuthorizationPolicies.CanAccessPanel)]
public sealed class OrdersController(IOrderManagementService orders, IPrivacyService privacy, IAuthorizationService authorization) : ControllerBase
{
    private async Task<ProductAccess> AccessAsync() => new(
        (await authorization.AuthorizeAsync(User, AuthorizationPolicies.CanAccessIntercom)).Succeeded,
        (await authorization.AuthorizeAsync(User, AuthorizationPolicies.CanAccessElectronics)).Succeeded);

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<OrderListItemDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] string? status, CancellationToken cancellationToken) => Ok(await orders.ListAsync(status, await AccessAsync(), cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<OrderDetailDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) => Ok(await orders.GetAsync(id, await AccessAsync(), cancellationToken));

    [HttpPost("{id:guid}/appointment/approve")]
    public async Task<IActionResult> Approve(Guid id, CancellationToken cancellationToken) => Ok(await orders.ApproveAsync(id, await AccessAsync(), cancellationToken));

    [HttpPost("{id:guid}/appointment/reject")]
    public async Task<IActionResult> Reject(Guid id, RejectAppointmentRequest request, CancellationToken cancellationToken) => Ok(await orders.RejectAsync(id, request, await AccessAsync(), cancellationToken));

    [HttpPost("{id:guid}/appointment/propose")]
    public async Task<IActionResult> Propose(Guid id, ProposeAppointmentRequest request, CancellationToken cancellationToken) => Ok(await orders.ProposeAsync(id, request, await AccessAsync(), cancellationToken));

    [HttpPost("{id:guid}/notes")]
    public async Task<IActionResult> AddNote(Guid id, AddNoteRequest request, CancellationToken cancellationToken) => Ok(await orders.AddNoteAsync(id, request, await AccessAsync(), cancellationToken));

    [HttpPost("{id:guid}/evaluate")]
    public async Task<IActionResult> Evaluate(Guid id, EvaluateVisitRequest request, CancellationToken cancellationToken) => Ok(await orders.EvaluateAsync(id, request, await AccessAsync(), cancellationToken));

    [HttpPost("{id:guid}/payments")]
    public async Task<IActionResult> RegisterPayment(Guid id, RegisterPaymentRequest request, CancellationToken cancellationToken) => Ok(await orders.RegisterPaymentAsync(id, request, await AccessAsync(), cancellationToken));

    /// <summary>EQU-06 (022): el pago inicial de una compra de equipos aprobada.</summary>
    [HttpPost("{id:guid}/initial-payment")]
    public async Task<IActionResult> RegisterInitialPayment(Guid id, RegisterInitialPaymentRequest request, CancellationToken cancellationToken) => Ok(await orders.RegisterInitialPaymentAsync(id, request, await AccessAsync(), cancellationToken));

    /// <summary>EQU-06 (022): En camino o Instalada.</summary>
    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> ChangeStatus(Guid id, ChangeOrderStatusRequest request, CancellationToken cancellationToken) => Ok(await orders.ChangeStatusAsync(id, request, await AccessAsync(), cancellationToken));

    [HttpPost("{id:guid}/close")]
    public async Task<IActionResult> Close(Guid id, CancellationToken cancellationToken) => Ok(await orders.CloseAsync(id, await AccessAsync(), cancellationToken));

    /// <summary>025: cancela una orden de tienda pendiente; devuelve la existencia y libera la hora de recogida.</summary>
    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancelOrderRequest request, CancellationToken cancellationToken)
        => Ok(await orders.CancelAsync(id, request, await AccessAsync(), cancellationToken));

    /// <summary>TIE-07 (025): cambia el punto o la hora de recogida; el plazo de 48 horas corre desde la hora nueva.</summary>
    [HttpPut("{id:guid}/pickup")]
    public async Task<IActionResult> ChangePickup(Guid id, ChangePickupRequest request, CancellationToken cancellationToken)
        => Ok(await orders.ChangePickupAsync(id, request, await AccessAsync(), cancellationToken));

    /// <summary>TIE-04 (026): entrega una orden de tienda con el pago confirmado (efectivo recibido o comprobante aprobado).</summary>
    [HttpPost("{id:guid}/deliver")]
    public async Task<IActionResult> Deliver(Guid id, DeliverOrderRequest? request, CancellationToken cancellationToken)
        => Ok(await orders.DeliverAsync(id, request ?? new DeliverOrderRequest(null), await AccessAsync(), cancellationToken));

    /// <summary>SEG-07: solo el administrador borra los datos del cliente.</summary>
    [HttpDelete("{id:guid}/customer-data")]
    [Authorize(Policy = AuthorizationPolicies.RequireAdministrator)]
    [ProducesResponseType<DataErasedDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> EraseCustomerData(Guid id, EraseCustomerDataRequest request, CancellationToken cancellationToken)
        => Ok(await privacy.EraseCustomerDataAsync(id, request, cancellationToken));
}
