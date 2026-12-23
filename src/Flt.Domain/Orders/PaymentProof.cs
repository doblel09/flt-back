namespace Flt.Domain.Orders;

/// <summary>PendingReview: esperando al equipo. Approved: el equipo lo verificó. Rejected: no sirvió y trae el motivo.</summary>
public enum ProofStatus { PendingReview, Approved, Rejected }

/// <summary>
/// El comprobante de transferencia que sube el cliente (TIE-03, 026). Una orden tiene a lo sumo uno pendiente y uno aprobado; los rechazados quedan
/// como historial. El archivo es un <c>StoredFile</c> privado de tipo PaymentProof; es un dato del cliente y se borra con sus datos (SEG-07, SEG-08).
/// </summary>
public sealed class PaymentProof
{
    // Para EF Core.
    private PaymentProof() { }

    public const int MaxReasonLength = 300;

    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public Guid FileId { get; private set; }
    public ProofStatus Status { get; private set; }

    /// <summary>Solo cuando se rechazó: lo que el cliente ve para subir uno mejor.</summary>
    public string? RejectionReason { get; private set; }

    public Guid? VerifiedById { get; private set; }
    public DateTime? VerifiedAtUtc { get; private set; }
    public DateTime UploadedAtUtc { get; private set; }

    /// <summary>El motivo sin espacios sobrantes; null si está en blanco.</summary>
    public static string? CleanReason(string? reason)
    {
        var value = reason?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    public static PaymentProof Create(Guid orderId, Guid fileId, DateTime nowUtc)
        => new() { Id = Guid.NewGuid(), OrderId = orderId, FileId = fileId, Status = ProofStatus.PendingReview, UploadedAtUtc = nowUtc };

    /// <summary>El equipo verificó el comprobante. Solo se verifica uno pendiente, una vez.</summary>
    public void Approve(Guid? userId, DateTime nowUtc)
    {
        if (Status != ProofStatus.PendingReview) throw new InvalidOperationException("Este comprobante ya se verificó.");
        Status = ProofStatus.Approved;
        VerifiedById = userId;
        VerifiedAtUtc = nowUtc;
    }

    /// <summary>Rechazar exige un motivo de hasta 300 letras; sin él, el comprobante sigue por verificar.</summary>
    public void Reject(string? reason, Guid? userId, DateTime nowUtc)
    {
        if (Status != ProofStatus.PendingReview) throw new InvalidOperationException("Este comprobante ya se verificó.");
        var clean = CleanReason(reason);
        if (clean is null || clean.Length > MaxReasonLength) throw new ArgumentException($"El motivo es obligatorio y llega a {MaxReasonLength} letras.", nameof(reason));
        Status = ProofStatus.Rejected;
        RejectionReason = clean;
        VerifiedById = userId;
        VerifiedAtUtc = nowUtc;
    }
}

/// <summary>Las reglas del comprobante y de la entrega (TIE-03, TIE-04), sin base de datos ni reloj.</summary>
public static class PaymentProofRules
{
    /// <summary>
    /// TIE-03: el cliente sube su comprobante solo si la orden se paga por transferencia, sigue abierta y todavía no tiene uno aprobado.
    /// Si hay uno pendiente, el nuevo lo reemplaza; si hay uno rechazado, se sube otro.
    /// </summary>
    public static bool AcceptsUpload(PaymentMethod method, OrderStatus status, bool hasApprovedProof)
        => method == PaymentMethod.Transfer && status is OrderStatus.Pending or OrderStatus.Confirmed or OrderStatus.EnRoute or OrderStatus.Installed or OrderStatus.Evaluated
           && !hasApprovedProof;

    /// <summary>El equipo verifica mientras la orden siga abierta.</summary>
    public static bool CanVerify(OrderStatus status) => status is OrderStatus.Pending or OrderStatus.Confirmed or OrderStatus.EnRoute or OrderStatus.Installed or OrderStatus.Evaluated;

    /// <summary>
    /// TIE-04: una orden de tienda se entrega con el pago confirmado. En efectivo, con lo cobrado completo; por transferencia, además con un
    /// comprobante aprobado. Nunca se cancela por falta de comprobante: solo se espera.
    /// </summary>
    public static bool IsStorePaid(PaymentMethod method, decimal paid, decimal total, bool hasApprovedProof)
        => paid >= total && paid > 0 && (method == PaymentMethod.Cash || hasApprovedProof);
}
