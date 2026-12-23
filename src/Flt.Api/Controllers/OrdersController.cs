using Flt.Application.Authorization;
using Flt.Application.Orders;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>Las órdenes en el panel (014). Hoy solo hay reparaciones, del área de intercomunicación. Sin reglas: las aplica el servicio.</summary>
[ApiController]
[Route("v1/panel/orders")]
[Authorize(Policy = AuthorizationPolicies.CanAccessIntercom)]
public sealed class OrdersController(IOrderManagementService orders, IPrivacyService privacy) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<OrderListItemDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] string? status, CancellationToken cancellationToken) => Ok(await orders.ListAsync(status, cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<OrderDetailDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) => Ok(await orders.GetAsync(id, cancellationToken));

    [HttpPost("{id:guid}/appointment/approve")]
    public async Task<IActionResult> Approve(Guid id, CancellationToken cancellationToken) => Ok(await orders.ApproveAsync(id, cancellationToken));

    [HttpPost("{id:guid}/appointment/reject")]
    public async Task<IActionResult> Reject(Guid id, RejectAppointmentRequest request, CancellationToken cancellationToken) => Ok(await orders.RejectAsync(id, request, cancellationToken));

    [HttpPost("{id:guid}/appointment/propose")]
    public async Task<IActionResult> Propose(Guid id, ProposeAppointmentRequest request, CancellationToken cancellationToken) => Ok(await orders.ProposeAsync(id, request, cancellationToken));

    [HttpPost("{id:guid}/notes")]
    public async Task<IActionResult> AddNote(Guid id, AddNoteRequest request, CancellationToken cancellationToken) => Ok(await orders.AddNoteAsync(id, request, cancellationToken));

    [HttpPost("{id:guid}/evaluate")]
    public async Task<IActionResult> Evaluate(Guid id, EvaluateVisitRequest request, CancellationToken cancellationToken) => Ok(await orders.EvaluateAsync(id, request, cancellationToken));

    [HttpPost("{id:guid}/payments")]
    public async Task<IActionResult> RegisterPayment(Guid id, RegisterPaymentRequest request, CancellationToken cancellationToken) => Ok(await orders.RegisterPaymentAsync(id, request, cancellationToken));

    /// <summary>EQU-06 (022): el pago inicial de una compra de equipos aprobada.</summary>
    [HttpPost("{id:guid}/initial-payment")]
    public async Task<IActionResult> RegisterInitialPayment(Guid id, RegisterInitialPaymentRequest request, CancellationToken cancellationToken) => Ok(await orders.RegisterInitialPaymentAsync(id, request, cancellationToken));

    /// <summary>EQU-06 (022): En camino o Instalada.</summary>
    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> ChangeStatus(Guid id, ChangeOrderStatusRequest request, CancellationToken cancellationToken) => Ok(await orders.ChangeStatusAsync(id, request, cancellationToken));

    [HttpPost("{id:guid}/close")]
    public async Task<IActionResult> Close(Guid id, CancellationToken cancellationToken) => Ok(await orders.CloseAsync(id, cancellationToken));

    /// <summary>SEG-07: solo el administrador borra los datos del cliente.</summary>
    [HttpDelete("{id:guid}/customer-data")]
    [Authorize(Policy = AuthorizationPolicies.RequireAdministrator)]
    [ProducesResponseType<DataErasedDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> EraseCustomerData(Guid id, EraseCustomerDataRequest request, CancellationToken cancellationToken)
        => Ok(await privacy.EraseCustomerDataAsync(id, request, cancellationToken));
}
