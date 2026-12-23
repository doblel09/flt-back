using Flt.Application.Catalog;
using Flt.Domain.Orders;

namespace Flt.Application.Orders;

/// <summary>Otra petición cambió o creó el mismo comprobante antes (dos aprobaciones, o dos subidas, a la vez).</summary>
public sealed class ProofConflictException(Exception inner) : Exception("El comprobante cambió mientras se guardaba.", inner);

public interface IPaymentProofStore
{
    void Add(PaymentProof proof);

    void Remove(PaymentProof proof);

    Task<PaymentProof?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>El pendiente de la orden, con seguimiento de cambios, para reemplazarlo.</summary>
    Task<PaymentProof?> FindPendingForUpdateAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>El último comprobante subido a la orden (el pendiente, el aprobado o el último rechazado).</summary>
    Task<PaymentProof?> FindLatestAsync(Guid orderId, CancellationToken cancellationToken);

    Task<bool> HasApprovedAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Todos los comprobantes de la orden con seguimiento de cambios (para borrarlos con los datos del cliente).</summary>
    Task<IReadOnlyList<PaymentProof>> ListByOrderForUpdateAsync(Guid orderId, CancellationToken cancellationToken);

    /// <exception cref="ProofConflictException">Otra petición ganó la carrera.</exception>
    Task SaveAsync(CancellationToken cancellationToken);
}

public interface IPaymentProofService
{
    /// <summary>TIE-03: el cliente sube su comprobante (imagen o PDF de hasta 10 MB) con el enlace de su orden. Devuelve el seguimiento al día.</summary>
    Task<TrackingDto> UploadAsync(string trackingCode, Stream content, string? fileName, CancellationToken cancellationToken);

    /// <summary>TIE-03: el equipo del área aprueba o rechaza con motivo. Devuelve el detalle de la orden.</summary>
    Task<OrderDetailDto> VerifyAsync(Guid proofId, VerifyProofRequest request, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>La URL temporal del archivo, solo para quien tiene el área de la orden.</summary>
    Task<ProofFileDto> GetFileAsync(Guid proofId, ProductAccess access, CancellationToken cancellationToken);
}
