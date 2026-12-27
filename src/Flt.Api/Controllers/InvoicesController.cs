using Flt.Application.Authorization;
using Flt.Application.Catalog;
using Flt.Application.Invoices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>
/// Facturas del panel (015). Entra quien tenga alguna área; el servicio revisa el área de cada tipo de factura (020): reparación y
/// equipos nuevos son de intercomunicación, electrónicos es de electrónicos. Sin reglas aquí.
/// </summary>
[ApiController]
[Route("v1/panel/invoices")]
[Authorize(Policy = AuthorizationPolicies.CanAccessPanel)]
public sealed class InvoicesController(IInvoiceService invoices, IAuthorizationService authorization) : ControllerBase
{
    private async Task<ProductAccess> AccessAsync() => new(
        (await authorization.AuthorizeAsync(User, AuthorizationPolicies.CanAccessIntercom)).Succeeded,
        (await authorization.AuthorizeAsync(User, AuthorizationPolicies.CanAccessElectronics)).Succeeded);

    [HttpGet]
    [ProducesResponseType<InvoiceListDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] string? search, CancellationToken cancellationToken)
        => Ok(await invoices.ListAsync(status, search, await AccessAsync(), cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) => Ok(await invoices.GetAsync(id, await AccessAsync(), cancellationToken));

    [HttpPost]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] CreateInvoiceRequest request, CancellationToken cancellationToken)
    {
        var invoice = await invoices.CreateAsync(request, await AccessAsync(), cancellationToken);
        return Created($"v1/panel/invoices/{invoice.Id}", invoice);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateInvoiceRequest request, CancellationToken cancellationToken)
        => Ok(await invoices.UpdateAsync(id, request, await AccessAsync(), cancellationToken));

    /// <summary>FAC-02: agrega un producto del catálogo al borrador; el servidor toma su nombre y su precio.</summary>
    [HttpPost("{id:guid}/products")]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AddProduct(Guid id, [FromBody] AddProductToInvoiceRequest request, CancellationToken cancellationToken)
        => Ok(await invoices.AddProductAsync(id, request, await AccessAsync(), cancellationToken));

    [HttpPost("{id:guid}/issue")]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Issue(Guid id, CancellationToken cancellationToken) => Ok(await invoices.IssueAsync(id, await AccessAsync(), cancellationToken));

    [HttpPost("{id:guid}/payments")]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RegisterPayment(Guid id, [FromBody] RegisterInvoicePaymentRequest request, CancellationToken cancellationToken)
        => Ok(await invoices.RegisterPaymentAsync(id, request, await AccessAsync(), cancellationToken));

    [HttpPost("{id:guid}/void")]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Void(Guid id, [FromBody] VoidInvoiceRequest request, CancellationToken cancellationToken)
        => Ok(await invoices.VoidAsync(id, request, await AccessAsync(), cancellationToken));

    [HttpPost("{id:guid}/send")]
    [ProducesResponseType<InvoiceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Send(Guid id, CancellationToken cancellationToken) => Ok(await invoices.SendAsync(id, await AccessAsync(), cancellationToken));

    /// <summary>El PDF, con la dirección completa del negocio: solo con sesión del panel y sin guardarse en cachés.</summary>
    [HttpGet("{id:guid}/pdf")]
    [Produces("application/pdf")]
    public async Task<IActionResult> Pdf(Guid id, CancellationToken cancellationToken)
    {
        var file = await invoices.GetPdfAsync(id, await AccessAsync(), cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return File(file.Content, "application/pdf", file.FileName);
    }
}

/// <summary>Garantías por tipo de factura (015). Las lee quien factura (también el vendedor, 020); las edita solo intercomunicación, desde Ajustes.</summary>
[ApiController]
[Route("v1/panel/warranties")]
[Authorize(Policy = AuthorizationPolicies.CanAccessPanel)]
public sealed class WarrantiesController(IWarrantyService warranties) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<WarrantyDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) => Ok(await warranties.ListAsync(cancellationToken));

    [HttpPut]
    [Authorize(Policy = AuthorizationPolicies.CanAccessIntercom)]
    [ProducesResponseType<IReadOnlyList<WarrantyDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update([FromBody] UpdateWarrantiesRequest request, CancellationToken cancellationToken)
        => Ok(await warranties.UpdateAsync(request, cancellationToken));
}
