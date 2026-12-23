using Flt.Application.Authorization;
using Flt.Application.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>Punto de partida y tarifas (TAR-01, TAR-02). Técnico y administrador. Sin reglas: las aplica el servicio.</summary>
[ApiController]
[Route("v1/panel/rates")]
[Authorize(Policy = AuthorizationPolicies.CanAccessIntercom)]
public sealed class RatesController(IRatesService rates) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<RatesDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) => Ok(await rates.GetAsync(cancellationToken));

    [HttpPut]
    [ProducesResponseType<RatesDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update([FromBody] UpdateRatesRequest request, CancellationToken cancellationToken)
        => Ok(await rates.UpdateAsync(request, cancellationToken));
}

/// <summary>Marcas para reparación (REP-06): la lista del panel y la lista pública del cliente.</summary>
[ApiController]
public sealed class BrandsController(IBrandService brands) : ControllerBase
{
    /// <summary>Solo los nombres de las marcas activas; «Otra» la agrega el formulario al final.</summary>
    [HttpGet("v1/brands")]
    [AllowAnonymous]
    [ProducesResponseType<IReadOnlyList<PublicBrandDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ListActive(CancellationToken cancellationToken) => Ok(await brands.ListActiveAsync(cancellationToken));

    [HttpGet("v1/panel/brands")]
    [Authorize(Policy = AuthorizationPolicies.CanAccessIntercom)]
    [ProducesResponseType<IReadOnlyList<BrandDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) => Ok(await brands.ListAsync(cancellationToken));

    [HttpPost("v1/panel/brands")]
    [Authorize(Policy = AuthorizationPolicies.CanAccessIntercom)]
    [ProducesResponseType<BrandDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] CreateBrandRequest request, CancellationToken cancellationToken)
    {
        var brand = await brands.CreateAsync(request, cancellationToken);
        return Created($"v1/panel/brands/{brand.Id}", brand);
    }

    [HttpPut("v1/panel/brands/{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.CanAccessIntercom)]
    [ProducesResponseType<BrandDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateBrandRequest request, CancellationToken cancellationToken)
        => Ok(await brands.UpdateAsync(id, request, cancellationToken));
}

/// <summary>Datos públicos del negocio para el sitio (017): nombre, contactos y ciudad. Sin sesión, con el límite general.</summary>
[ApiController]
public sealed class PublicBusinessController(IBusinessService business) : ControllerBase
{
    [HttpGet("v1/negocio")]
    [AllowAnonymous]
    [ProducesResponseType<PublicBusinessDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) => Ok(await business.GetPublicAsync(cancellationToken));
}

/// <summary>Datos del negocio y cuentas bancarias. Solo el administrador.</summary>
[ApiController]
[Route("v1/panel")]
[Authorize(Policy = AuthorizationPolicies.RequireAdministrator)]
public sealed class BusinessController(IBusinessService business) : ControllerBase
{
    [HttpGet("business")]
    [ProducesResponseType<BusinessProfileDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetProfile(CancellationToken cancellationToken) => Ok(await business.GetProfileAsync(cancellationToken));

    [HttpPut("business")]
    [ProducesResponseType<BusinessProfileDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateProfile([FromBody] UpdateBusinessProfileRequest request, CancellationToken cancellationToken)
        => Ok(await business.UpdateProfileAsync(request, cancellationToken));

    [HttpGet("bank-accounts")]
    [ProducesResponseType<IReadOnlyList<BankAccountDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ListAccounts(CancellationToken cancellationToken) => Ok(await business.ListAccountsAsync(cancellationToken));

    [HttpPost("bank-accounts")]
    [ProducesResponseType<BankAccountDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateAccount([FromBody] CreateBankAccountRequest request, CancellationToken cancellationToken)
    {
        var account = await business.CreateAccountAsync(request, cancellationToken);
        return Created($"v1/panel/bank-accounts/{account.Id}", account);
    }

    [HttpPut("bank-accounts/{id:guid}")]
    [ProducesResponseType<BankAccountDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateAccount(Guid id, [FromBody] UpdateBankAccountRequest request, CancellationToken cancellationToken)
        => Ok(await business.UpdateAccountAsync(id, request, cancellationToken));
}
