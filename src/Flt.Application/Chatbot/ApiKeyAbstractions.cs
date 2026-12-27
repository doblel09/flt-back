using Flt.Application.Agenda;
using Flt.Domain.Chatbot;

namespace Flt.Application.Chatbot;

/// <summary>Acceso a las claves. Lo que se cambia y su línea de historial se guardan juntos con <see cref="SaveAsync"/>.</summary>
public interface IApiKeyStore
{
    Task<IReadOnlyList<ApiKey>> ListAsync(CancellationToken cancellationToken);

    Task<int> CountActiveAsync(CancellationToken cancellationToken);

    Task<ApiKey?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Una búsqueda por la huella (índice único), en cada petición del chatbot: sin caché.</summary>
    Task<ApiKey?> FindByHashAsync(string hash, CancellationToken cancellationToken);

    /// <summary>Un candado hasta el final de la transacción: dos creaciones a la vez se cuentan una detrás de otra (máximo de claves activas).</summary>
    Task<IExclusiveScope> BeginExclusiveAsync(CancellationToken cancellationToken);

    void Add(ApiKey key);

    Task SaveAsync(CancellationToken cancellationToken);
}

public interface IApiKeyService
{
    Task<IReadOnlyList<ApiKeyDto>> ListAsync(CancellationToken cancellationToken);

    Task<ApiKeyCreatedDto> CreateAsync(CreateApiKeyRequest request, Guid userId, CancellationToken cancellationToken);

    /// <summary>Anular es idempotente: repetirlo no falla ni agrega otra línea al historial.</summary>
    Task RevokeAsync(Guid id, Guid userId, CancellationToken cancellationToken);

    /// <summary>La clave que llega en la cabecera, si existe y está activa. Guarda el último uso como máximo una vez por minuto.</summary>
    Task<ValidatedApiKey?> ValidateAsync(string? secret, CancellationToken cancellationToken);
}
