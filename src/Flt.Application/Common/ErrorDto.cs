using System.Text.Json.Serialization;

namespace Flt.Application.Common;

/// <summary>
/// Error de la API: código fijo y mensaje en español. <paramref name="Data"/> trae datos que ayudan a resolverlo
/// (los segundos para reintentar, otras horas libres) y no sale si es null.
/// </summary>
public sealed record ErrorDto(string Code, string Message, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? Data = null);
