using Flt.Application.Chatbot;
using Flt.Application.Pickup;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Bot;

/// <summary>
/// 028.5: lo que el chatbot lee para armar un borrador. Solo lectura y datos públicos: no piden <c>X-Conversation-Id</c> (como <c>ping</c>; los límites cuentan
/// por clave y conversación si la manda), no aparten nada y nunca traen clientes, órdenes ni citas. Sin reglas: las aplica <see cref="IBotLookupService"/>.
/// </summary>
public sealed class BotLookupController(IBotLookupService lookup) : BotControllerBase
{
    /// <summary>El catálogo público (equipos de intercomunicación y electrónicos activos con existencia). <c>area</c>: intercom o electronics; vacío, los dos.</summary>
    [HttpGet("catalog")]
    [ProducesResponseType<IReadOnlyList<BotProductDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Catalog([FromQuery] string? area, [FromQuery(Name = "q")] string? query, CancellationToken cancellationToken)
        => Ok(await lookup.SearchCatalogAsync(area, query, cancellationToken));

    /// <summary>Los puntos de recogida activos con horas libres, como en la web.</summary>
    [HttpGet("pickup-points")]
    [ProducesResponseType<IReadOnlyList<PublicPickupPointDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> PickupPoints(CancellationToken cancellationToken) => Ok(await lookup.ListPickupPointsAsync(cancellationToken));

    /// <summary>BOR-11: los días de los próximos 14 con horas publicadas libres. Nunca las horas.</summary>
    [HttpGet("available-days")]
    [ProducesResponseType<BotAvailableDaysDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AvailableDays([FromQuery] string? area, [FromQuery] string? pickupPointId, CancellationToken cancellationToken)
        => Ok(await lookup.GetAvailableDaysAsync(area, pickupPointId, cancellationToken));
}
