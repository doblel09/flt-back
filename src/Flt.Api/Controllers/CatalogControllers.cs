using Flt.Application.Authorization;
using Flt.Application.Catalog;
using Flt.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>El catálogo que ve el cliente: intercomunicación (EQU-01, EQU-08) y, con <c>area=Electronics</c>, electrónicos (TIE-06). Sin sesión, con el límite general.</summary>
[ApiController]
[AllowAnonymous]
[Route("v1/products")]
public sealed class CatalogController(ICatalogService catalog) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ProductSummaryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Search(
        [FromQuery] string? category, [FromQuery] Guid? brandId, [FromQuery] decimal? minPrice, [FromQuery] decimal? maxPrice,
        [FromQuery] string? propertyType, [FromQuery(Name = "q")] string? query, [FromQuery] string? area, [FromQuery] string? usage, CancellationToken cancellationToken)
        => Ok(await catalog.SearchAsync(new ProductSearch(category, brandId, minPrice, maxPrice, propertyType, query, area, usage), cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<ProductDetailDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) => Ok(await catalog.GetAsync(id, cancellationToken));
}

/// <summary>Administrar productos. Entra quien tenga alguna área; el servicio revisa el área del producto. Sin reglas aquí.</summary>
[ApiController]
[Route("v1/panel/products")]
[Authorize(Policy = AuthorizationPolicies.CanAccessPanel)]
public sealed class ProductsController(IProductService products, IAuthorizationService authorization) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ProductAdminDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] string? area, CancellationToken cancellationToken)
        => Ok(await products.ListAsync(area, await AccessAsync(), cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<ProductAdminDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
        => Ok(await products.GetAsync(id, await AccessAsync(), cancellationToken));

    [HttpPost]
    [ProducesResponseType<ProductAdminDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] SaveProductRequest request, CancellationToken cancellationToken)
    {
        var product = await products.CreateAsync(request, await AccessAsync(), cancellationToken);
        return Created($"v1/panel/products/{product.Id}", product);
    }

    /// <summary>Editar y también activar o desactivar: el cuerpo trae <c>isActive</c>.</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType<ProductAdminDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid id, [FromBody] SaveProductRequest request, CancellationToken cancellationToken)
        => Ok(await products.UpdateAsync(id, request, await AccessAsync(), cancellationToken));

    private async Task<ProductAccess> AccessAsync() => new(
        (await authorization.AuthorizeAsync(User, AuthorizationPolicies.CanAccessIntercom)).Succeeded,
        (await authorization.AuthorizeAsync(User, AuthorizationPolicies.CanAccessElectronics)).Succeeded);
}
