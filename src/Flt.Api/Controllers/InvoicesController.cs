using Flt.Application.Authorization;
using Flt.Application.Invoices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>Facturas del panel (015). Mismo permiso que las órdenes. Sin reglas: las aplica el servicio.</summary>
[ApiController]
[Route("v1/panel/invoices")]
[Authorize(Policy = AuthorizationPolicies.CanAccessIntercom)]
public sealed class InvoicesController(IInvoiceService invoices) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<InvoiceListDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] string? search, CancellationToken cancellationToken)
        => Ok(await invoices.ListAsync(status, search, cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) => Ok(await invoices.GetAsync(id, cancellationToken));

    [HttpPost]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] CreateInvoiceRequest request, CancellationToken cancellationToken)
    {
        var invoice = await invoices.CreateAsync(request, cancellationToken);
        return Created($"v1/panel/invoices/{invoice.Id}", invoice);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateInvoiceRequest request, CancellationToken cancellationToken)
        => Ok(await invoices.UpdateAsync(id, request, cancellationToken));

    [HttpPost("{id:guid}/issue")]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Issue(Guid id, CancellationToken cancellationToken) => Ok(await invoices.IssueAsync(id, cancellationToken));

    [HttpPost("{id:guid}/payments")]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RegisterPayment(Guid id, [FromBody] RegisterInvoicePaymentRequest request, CancellationToken cancellationToken)
        => Ok(await invoices.RegisterPaymentAsync(id, request, cancellationToken));

    [HttpPost("{id:guid}/void")]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Void(Guid id, [FromBody] VoidInvoiceRequest request, CancellationToken cancellationToken)
        => Ok(await invoices.VoidAsync(id, request, cancellationToken));

    [HttpPost("{id:guid}/send")]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Send(Guid id, CancellationToken cancellationToken) => Ok(await invoices.SendAsync(id, cancellationToken));

    /// <summary>El PDF, con la dirección completa del negocio: solo con sesión del panel y sin guardarse en cachés.</summary>
    [HttpGet("{id:guid}/pdf")]
    [Produces("application/pdf")]
    public async Task<IActionResult> Pdf(Guid id, CancellationToken cancellationToken)
    {
        var file = await invoices.GetPdfAsync(id, cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return File(file.Content, "application/pdf", file.FileName);
    }
}

/// <summary>Garantías por tipo de factura (015), editables desde Ajustes.</summary>
[ApiController]
[Route("v1/panel/warranties")]
[Authorize(Policy = AuthorizationPolicies.CanAccessIntercom)]
public sealed class WarrantiesController(IWarrantyService warranties) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<WarrantyDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) => Ok(await warranties.ListAsync(cancellationToken));

    [HttpPut]
    [ProducesResponseType<IReadOnlyList<WarrantyDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update([FromBody] UpdateWarrantiesRequest request, CancellationToken cancellationToken)
        => Ok(await warranties.UpdateAsync(request, cancellationToken));
}
