namespace Flt.Application.Orders;

/// <summary>
/// 026: lo que el cliente ve de su comprobante en el seguimiento. Solo existe en una orden que se paga por transferencia.
/// <c>CanUpload</c>: puede subir uno (o reemplazar el pendiente). <c>Status</c>: PendingReview, Approved o Rejected; vacío si todavía no subió ninguno.
/// <c>RejectionReason</c> solo viene con Rejected. Nunca lleva el archivo ni su URL.
/// </summary>
public sealed record TrackingProofDto(bool CanUpload, string? Status, string? RejectionReason, DateTime? UploadedAt);

/// <summary>
/// 026: el comprobante más reciente de la orden para el panel. <c>VerifiedBy</c> y <c>VerifiedAt</c> vienen cuando ya se verificó.
/// El archivo se abre con <c>GET /v1/panel/payment-proofs/{id}/file</c> (URL temporal).
/// </summary>
public sealed record PanelProofDto(
    Guid Id, string Status, string? RejectionReason, DateTime UploadedAt, DateTime? VerifiedAt, string? VerifiedBy, string FileName, string ContentType, long Size);

/// <summary>TIE-03: <c>Approve</c> true aprueba; false rechaza y exige <c>Reason</c> (hasta 300 letras).</summary>
public sealed record VerifyProofRequest(bool? Approve, string? Reason);

/// <summary>La URL temporal del archivo del comprobante: vence en <c>ExpiresInSeconds</c>. Solo para quien tiene sesión del área de la orden.</summary>
public sealed record ProofFileDto(string Url, string FileName, string ContentType, int ExpiresInSeconds);

/// <summary>
/// TIE-04: entrega una orden de tienda. <c>CashReceived</c> true confirma que se recibió en efectivo el total de una orden que se paga en efectivo
/// (el pago se registra en el mismo paso). Una orden por transferencia se entrega solo con su comprobante aprobado.
/// </summary>
public sealed record DeliverOrderRequest(bool? CashReceived);
