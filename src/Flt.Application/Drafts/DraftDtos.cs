using System.Text.Json;
using System.Text.Json.Serialization;
using Flt.Application.Orders;

namespace Flt.Application.Drafts;

/// <summary>
/// Lo común de lo que manda el chatbot para crear un borrador. Todo campo que no esté declarado cae en <see cref="Extra"/>: el servicio lo rechaza
/// con su nombre (datos personales, precios, estado, cita…). Un borrador solo lleva lo que el cliente pidió (BOR-01, BOR-02).
/// </summary>
public abstract record CreateDraftRequest
{
    /// <summary>BOR-03: el código único de esta creación (n8n lo arma con la conversación y el número de borrador). Repetirlo devuelve el mismo borrador.</summary>
    public string? IdempotencyKey { get; init; }

    /// <summary>BOR-11: el día que el cliente prefirió en el chat, «2026-03-11». Opcional; es un día, nunca una hora.</summary>
    public string? RequestedDate { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

/// <summary>Reparación: la marca de la lista (<c>BrandId</c>) o «Otra» (<c>OtherBrand</c>), el modelo, los síntomas (NoRing, NoAudio, DoesNotOpen, NoImage, Other) y las fotos ya subidas.</summary>
public sealed record CreateRepairDraftRequest : CreateDraftRequest
{
    public Guid? BrandId { get; init; }
    public string? OtherBrand { get; init; }
    public string? Model { get; init; }
    public string[]? Symptoms { get; init; }
    public string? Description { get; init; }

    /// <summary>CAP-05: los apartamentos del edificio (1 a 999), si el cliente lo dijo en el chat. Opcional; el cliente lo revisa en el enlace.</summary>
    public int? ApartmentCount { get; init; }

    /// <summary>028.8: el tipo de inmueble que el cliente dijo en el chat: House, Apartment o Building. Opcional; el cliente lo revisa en el enlace.</summary>
    public string? PropertyType { get; init; }

    /// <summary>Las fotos subidas con <c>POST /v1/bot/files</c> en esta conversación (hasta 3).</summary>
    public Guid[]? FileIds { get; init; }
}

/// <summary>Instalación: equipos de intercomunicación (<c>productId</c> y <c>quantity</c>).</summary>
public sealed record CreateInstallationDraftRequest : CreateDraftRequest
{
    public CartLineDto[]? Items { get; init; }

    /// <summary>028.8: el tipo de inmueble que el cliente dijo en el chat: House, Apartment o Building. Opcional; el cliente lo revisa en el enlace.</summary>
    public string? PropertyType { get; init; }
}

/// <summary>Electrónicos: el punto de recogida y los productos (<c>productId</c> y <c>quantity</c>). La hora la elige el cliente en el enlace.</summary>
public sealed record CreateElectronicsDraftRequest : CreateDraftRequest
{
    public Guid? PickupPointId { get; init; }
    public CartLineDto[]? Items { get; init; }
}

/// <summary>La respuesta de crear: el enlace privado para el cliente y su caducidad (24 horas). El enlace es la única forma de abrir el borrador.</summary>
public sealed record DraftCreatedDto(Guid Id, string Type, string Link, DateTime ExpiresAt, string? RequestedDate);

public sealed record DraftRepairDto(string BrandName, string? Model, IReadOnlyList<string> Symptoms, string? Description, int PhotoCount, int? ApartmentCount = null);

/// <summary>Una línea del borrador con el precio de hoy (solo instalación y electrónicos). Si el producto ya no se vende, <c>Available</c> es false y no lleva precio.</summary>
public sealed record DraftLineDto(Guid ProductId, string Name, int Quantity, decimal? UnitPrice, bool Available);

public sealed record DraftPickupPointDto(Guid Id, string Name, string Address);

/// <summary>BOR-04: el resumen que ve el cliente al abrir su enlace. Sin datos personales y sin el precio de la visita (se calcula con su dirección).</summary>
public sealed record PublicDraftDto(
    string Type, DateTime ExpiresAt, string? RequestedDate, DraftRepairDto? Repair, IReadOnlyList<DraftLineDto>? Lines, DraftPickupPointDto? PickupPoint, string? PropertyType = null);

/// <summary>
/// BOR-04: lo que escribe el cliente en el enlace. Reparación e instalación llevan dirección y la hora apartada (<c>HoldId</c>, como en la web);
/// la reparación, además, el tipo de inmueble. Electrónicos lleva <c>Date</c> y <c>Start</c> de la recogida en el punto del borrador.
/// </summary>
public sealed record CompleteDraftRequest(
    string? Name, string? Phone, string? Email, string? PaymentMethod, bool AcceptedTerms, string? PropertyType,
    string? Address, string? City, string? Reference, double? Latitude, double? Longitude, Guid? HoldId, string? Date, string? Start, int? ApartmentCount = null);

/// <summary>BOR-05: la orden creada (o, si el cliente reenvió, la misma de antes). Con <c>TrackingCode</c> llega a su enlace privado de la orden.</summary>
public sealed record DraftCompletedDto(Guid OrderId, string Number, string Status, string TrackingCode, decimal? Total);

/// <summary>BOR-12: una fila de «Borradores del chatbot» en Ajustes. Sin datos personales (el borrador no los tiene) y sin el código del enlace. <c>Status</c>: Open, Expired o Revoked.</summary>
public sealed record AdminDraftDto(Guid Id, string Type, string Summary, string Conversation, DateTime CreatedAt, DateTime ExpiresAt, string Status, string? RequestedDate);

public sealed record RevokeOpenDraftsDto(int Revoked);

/// <summary>Quién crea: la clave del chatbot y su conversación (de <c>X-Conversation-Id</c>).</summary>
public sealed record DraftCaller(Guid ApiKeyId, string ConversationId);

/// <summary>Lo que se guarda como contenido del borrador. Nunca datos personales ni montos.</summary>
public sealed record DraftContent(
    Guid? BrandId, string? BrandName, string? Model, string[]? Symptoms, string? Description, CartLineDto[]? Items, Guid? PickupPointId, int? ApartmentCount = null, string? PropertyType = null);

/// <summary>Opciones de los borradores (<c>Drafts</c> en la configuración). Los plazos no están en el código: se cambian y se reinicia.</summary>
public sealed class DraftOptions
{
    public const string SectionName = "Drafts";

    /// <summary>BOR-06: cuánto vive el enlace.</summary>
    public int LifetimeHours { get; set; } = 24;

    /// <summary>BOR-08: días después de la caducidad en que se borran el borrador y sus fotos.</summary>
    public int PurgeAfterDays { get; set; } = 5;

    /// <summary>BOR-08: borradores abiertos por conversación.</summary>
    public int MaxOpenPerConversation { get; set; } = 3;

    public int CleanupIntervalMinutes { get; set; } = 15;
    public bool CleanupEnabled { get; set; } = true;

    public TimeSpan Lifetime => TimeSpan.FromHours(Math.Max(1, LifetimeHours));
    public TimeSpan PurgeAfter => TimeSpan.FromDays(Math.Max(0, PurgeAfterDays));
}
