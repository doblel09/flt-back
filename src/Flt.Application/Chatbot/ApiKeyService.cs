using System.Net;
using Flt.Application.Audit;
using Flt.Application.Common;
using Flt.Application.Settings;
using Flt.Domain.Chatbot;

namespace Flt.Application.Chatbot;

public sealed class ApiKeyService(IApiKeyStore store, IAuditService audit, IClock clock) : IApiKeyService
{
    private const string Entity = "ApiKey";

    public async Task<IReadOnlyList<ApiKeyDto>> ListAsync(CancellationToken cancellationToken)
        => (await store.ListAsync(cancellationToken)).Select(ToDto).ToList();

    public async Task<ApiKeyCreatedDto> CreateAsync(CreateApiKeyRequest request, Guid userId, CancellationToken cancellationToken)
    {
        if (ApiKey.CheckName(request.Name) != ApiKeyNameProblem.None)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidApiKeyName,
                $"Escribe el nombre de la clave, de hasta {ApiKey.MaxNameLength} caracteres.", new { fields = new[] { "name" } });

        await using var scope = await store.BeginExclusiveAsync(cancellationToken);
        if (await store.CountActiveAsync(cancellationToken) >= ApiKey.MaxActive)
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.ApiKeyLimitReached,
                $"Ya hay {ApiKey.MaxActive} claves activas. Anula una para crear otra.");

        var secret = ApiKey.GenerateSecret();
        var key = ApiKey.Create(request.Name!, secret, userId, clock.UtcNow);
        store.Add(key);
        // El historial nunca lleva la clave: solo su nombre y su inicio.
        audit.Record(Entity, key.Id.ToString(), "Created", null, $"{key.Name} ({key.Prefix})");
        try
        {
            await store.SaveAsync(cancellationToken);
        }
        catch (DuplicateRecordException)
        {
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.ApiKeyLimitReached, "No se pudo crear la clave. Intenta de nuevo.");
        }

        await scope.CommitAsync(cancellationToken);

        var dto = ToDto(key);
        return new ApiKeyCreatedDto(dto.Id, dto.Name, dto.Prefix, dto.IsActive, dto.CreatedAtUtc, dto.LastUsedAtUtc, dto.RevokedAtUtc, secret);
    }

    public async Task RevokeAsync(Guid id, Guid userId, CancellationToken cancellationToken)
    {
        var key = await store.FindAsync(id, cancellationToken)
            ?? throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.ApiKeyNotFound, "No se encontró esa clave.");

        if (!key.Revoke(userId, clock.UtcNow))
            return; // ya estaba anulada: nada que cambiar ni que registrar

        audit.Record(Entity, key.Id.ToString(), "Revoked", $"{key.Name} ({key.Prefix})", null);
        await store.SaveAsync(cancellationToken);
    }

    public async Task<ValidatedApiKey?> ValidateAsync(string? secret, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(secret) || secret.Length > 200)
            return null;

        var hash = ApiKey.ComputeHash(secret);
        var key = await store.FindByHashAsync(hash, cancellationToken);
        if (key is null || !key.Matches(hash))
            return null;

        // Sin escribir en cada petición: el último uso se guarda como máximo una vez por minuto.
        var now = clock.UtcNow;
        if (key.ShouldRecordUse(now))
        {
            key.RecordUse(now);
            await store.SaveAsync(cancellationToken);
        }

        return new ValidatedApiKey(key.Id, key.Name);
    }

    private static ApiKeyDto ToDto(ApiKey k) => new(k.Id, k.Name, k.Prefix, k.IsActive, k.CreatedAtUtc, k.LastUsedAtUtc, k.RevokedAtUtc);
}
