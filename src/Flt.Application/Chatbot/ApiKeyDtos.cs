namespace Flt.Application.Chatbot;

/// <summary>Una clave en la lista del administrador. Nunca lleva la clave ni su huella: solo el inicio.</summary>
public sealed record ApiKeyDto(
    Guid Id, string Name, string Prefix, bool IsActive, DateTimeOffset CreatedAtUtc, DateTimeOffset? LastUsedAtUtc, DateTimeOffset? RevokedAtUtc);

public sealed record CreateApiKeyRequest(string? Name);

/// <summary>La respuesta de crear: la única vez que se ve la clave completa.</summary>
public sealed record ApiKeyCreatedDto(
    Guid Id, string Name, string Prefix, bool IsActive, DateTimeOffset CreatedAtUtc, DateTimeOffset? LastUsedAtUtc, DateTimeOffset? RevokedAtUtc, string Secret);

/// <summary>Lo que el esquema de autenticación sabe de una clave válida.</summary>
public sealed record ValidatedApiKey(Guid Id, string Name);

/// <summary>Respuesta de <c>GET /v1/bot/ping</c>: sin datos del negocio.</summary>
public sealed record BotPingDto(string Name, DateTimeOffset Time);
