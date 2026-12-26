using Flt.Application.Agenda;
using Flt.Domain.Drafts;
using Flt.Domain.Orders;

namespace Flt.Application.Drafts;

/// <summary>Acceso a los borradores. Lo que se cambia y su línea de historial se guardan juntos con <see cref="SaveAsync"/>.</summary>
public interface IOrderDraftStore
{
    /// <summary>
    /// Abre una transacción y, en PostgreSQL, un candado por clave y conversación hasta que termine: dos creaciones a la vez de una misma conversación
    /// se cuentan una detrás de otra (máximo de borradores abiertos) y un reintento ve el borrador que acaba de crear el primero.
    /// </summary>
    Task<IExclusiveScope> BeginExclusiveAsync(Guid apiKeyId, string conversationId, CancellationToken cancellationToken);

    /// <summary>
    /// BOR-05: un candado por borrador, hasta soltarlo. Quien completa lo toma antes de crear la orden: dos envíos a la vez se turnan y el segundo
    /// ve la orden del primero. No abre una transacción propia: las de las órdenes (hora, existencia) van por dentro.
    /// </summary>
    Task<IAsyncDisposable> LockCompletionAsync(Guid draftId, CancellationToken cancellationToken);

    void Add(OrderDraft draft);

    void Remove(OrderDraft draft);

    /// <summary>Sin seguimiento de cambios: sirve para abrir el enlace.</summary>
    Task<OrderDraft?> FindByHashAsync(string tokenHash, CancellationToken cancellationToken);

    Task<OrderDraft?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken);

    Task<OrderDraft?> FindByIdempotencyAsync(Guid apiKeyId, string idempotencyKey, CancellationToken cancellationToken);

    /// <summary>Los borradores abiertos de esa conversación que todavía no vencen.</summary>
    Task<int> CountOpenAsync(Guid apiKeyId, string conversationId, DateTime nowUtc, CancellationToken cancellationToken);

    /// <summary>BOR-12: todos menos los completados (la orden ya existe), los más nuevos primero.</summary>
    Task<IReadOnlyList<OrderDraft>> ListForPanelAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<OrderDraft>> ListOpenForUpdateAsync(DateTime nowUtc, CancellationToken cancellationToken);

    /// <summary>Abiertos que ya pasaron su caducidad, para marcarlos vencidos.</summary>
    Task<IReadOnlyList<OrderDraft>> ListExpiredOpenForUpdateAsync(DateTime nowUtc, CancellationToken cancellationToken);

    /// <summary>Los que caducaron en esa fecha o antes (cualquiera sea su estado).</summary>
    Task<IReadOnlyList<OrderDraft>> ListExpiredBeforeForUpdateAsync(DateTime expiredAtOrBeforeUtc, CancellationToken cancellationToken);

    /// <summary>028.6: el aviso de «orden completada» nace en el mismo guardado que marca el borrador.</summary>
    void AddNotice(Flt.Domain.Notices.OrderNotice notice);

    Task<bool> HasNoticeAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>La orden que nació de ese borrador, sin seguimiento de cambios.</summary>
    Task<Order?> FindOrderByDraftAsync(Guid draftId, CancellationToken cancellationToken);

    /// <summary>
    /// <exception cref="Flt.Application.Settings.DuplicateRecordException">Otra petición guardó antes el mismo código de creación.</exception>
    /// </summary>
    Task SaveAsync(CancellationToken cancellationToken);
}

public interface IOrderDraftService
{
    /// <summary>BOR-01: la referencia de la conversación que se guarda en vez de su identificador (puede ser un teléfono). Siempre la misma para la misma conversación.</summary>
    string ConversationRef(string conversationId);

    Task<DraftCreatedDto> CreateRepairAsync(DraftCaller caller, CreateRepairDraftRequest request, CancellationToken cancellationToken);

    Task<DraftCreatedDto> CreateInstallationAsync(DraftCaller caller, CreateInstallationDraftRequest request, CancellationToken cancellationToken);

    Task<DraftCreatedDto> CreateElectronicsAsync(DraftCaller caller, CreateElectronicsDraftRequest request, CancellationToken cancellationToken);

    /// <summary>BOR-04, BOR-06: el resumen del borrador. Caducado, usado, anulado, inexistente o alterado dan el mismo 404 <c>ENLACE_NO_VALIDO</c>.</summary>
    Task<PublicDraftDto> GetPublicAsync(string code, CancellationToken cancellationToken);

    /// <summary>BOR-05: crea la orden con los servicios de 012, 021 y 025 (canal Chatbot). Un segundo envío devuelve la misma orden.</summary>
    Task<DraftCompletedDto> CompleteAsync(string code, CompleteDraftRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<AdminDraftDto>> ListAsync(CancellationToken cancellationToken);

    /// <summary>BOR-12: anula un borrador. Repetirlo no falla ni agrega otra línea al historial. Inexistente: 404.</summary>
    Task RevokeAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>BOR-06: anula todos los borradores abiertos. Devuelve cuántos.</summary>
    Task<RevokeOpenDraftsDto> RevokeOpenAsync(CancellationToken cancellationToken);

    /// <summary>BOR-08: marca los vencidos y borra, con sus fotos, los que caducaron hace 5 días o más. Devuelve cuántos borró.</summary>
    Task<int> ExpireAndPurgeAsync(CancellationToken cancellationToken);
}
