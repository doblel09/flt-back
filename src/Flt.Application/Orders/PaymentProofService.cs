using System.Net;
using Flt.Application.Audit;
using Flt.Application.Catalog;
using Flt.Application.Common;
using Flt.Application.Emails;
using Flt.Application.Files;
using Flt.Application.Passwords;
using Flt.Domain;
using Flt.Domain.Files;
using Flt.Domain.Orders;
using Microsoft.Extensions.Logging;

namespace Flt.Application.Orders;

/// <summary>TIE-03 (026): el cliente sube su comprobante de transferencia y el equipo del área lo aprueba o lo rechaza con un motivo.</summary>
public sealed class PaymentProofService(
    IOrderStore orders, IPaymentProofStore proofs, IFileStore files, IFileService fileService, IFileStorage storage, StorageOptions storageOptions,
    ITrackingService tracking, IOrderManagementService management, IEmailQueue emails, IUserDirectory users, IAuditService audit, ICurrentUser currentUser, IClock clock,
    ILogger<PaymentProofService> logger) : IPaymentProofService
{
    /// <summary>El tipo de dueño de un archivo de comprobante: así no se mezcla con las fotos de la orden.</summary>
    public const string OwnerKind = "PaymentProof";

    public async Task<TrackingDto> UploadAsync(string trackingCode, Stream content, string? fileName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(trackingCode) || trackingCode.Length > 64) throw OrderNotFound();
        var order = await orders.FindOrderByTrackingCodeForUpdateAsync(trackingCode, cancellationToken);
        if (order is not { IsDataErased: false }) throw OrderNotFound();

        var hasApproved = await proofs.HasApprovedAsync(order.Id, cancellationToken);
        if (!PaymentProofRules.AcceptsUpload(order.PaymentMethod, order.Status, hasApproved))
            throw InvalidState(order.PaymentMethod != PaymentMethod.Transfer
                ? "Esta orden se paga en efectivo: no necesita comprobante."
                : hasApproved ? "Tu comprobante ya fue aprobado." : "Esta orden ya no recibe comprobantes.");

        // 400 si no es una imagen ni un PDF de verdad, o pesa más de 10 MB; 503 si el almacén no responde.
        var uploaded = await fileService.UploadAsync(FilePurpose.PaymentProof, content, fileName, cancellationToken);
        var file = await files.FindAsync(uploaded.Id, cancellationToken) ?? throw new InvalidOperationException("El archivo recién subido no existe.");

        var now = clock.UtcNow.UtcDateTime;
        var replaced = await proofs.FindPendingForUpdateAsync(order.Id, cancellationToken);
        var proof = PaymentProof.Create(order.Id, file.Id, now);
        file.LinkTo(OwnerKind, proof.Id);
        proofs.Add(proof);
        StoredFile? oldFile = null;
        if (replaced is not null)
        {
            // El pendiente se reemplaza: su fila se va y su archivo queda sin dueño hasta borrarlo (abajo, o la limpieza de 011 si el almacén falla).
            oldFile = await files.FindAsync(replaced.FileId, cancellationToken);
            oldFile?.Unlink();
            proofs.Remove(replaced);
        }

        audit.Record("PaymentProof", proof.Id.ToString(), "Uploaded", null, ProofStatus.PendingReview.ToString());
        try
        {
            await proofs.SaveAsync(cancellationToken);
        }
        catch (ProofConflictException)
        {
            await TryDeleteObjectAsync(file.Key);
            throw InvalidState("Se estaba subiendo otro comprobante al mismo tiempo. Revisa tu orden e inténtalo de nuevo.");
        }

        if (oldFile is not null) await DeleteReplacedAsync(oldFile, cancellationToken);
        await NotifyAreaAsync(order, cancellationToken);
        return await tracking.GetAsync(trackingCode, cancellationToken);
    }

    public async Task<OrderDetailDto> VerifyAsync(Guid proofId, VerifyProofRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var proof = await proofs.FindForUpdateAsync(proofId, cancellationToken) ?? throw ProofNotFound();
        var order = await orders.FindOrderForUpdateAsync(proof.OrderId, cancellationToken) ?? throw ProofNotFound();
        Require(access, order);

        if (request.Approve is null)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Indica si apruebas o rechazas el comprobante.", new { fields = new[] { "approve" } });
        if (proof.Status != ProofStatus.PendingReview) throw InvalidState("Este comprobante ya se verificó.");
        if (!PaymentProofRules.CanVerify(order.Status)) throw InvalidState("Esta orden ya no está abierta: no se verifica su comprobante.");

        var now = clock.UtcNow.UtcDateTime;
        if (request.Approve == true)
        {
            proof.Approve(currentUser.UserId, now);
            // Una orden de tienda se paga con la transferencia: el pago queda registrado por el total, una sola vez.
            if (order.IsStore && order.Total is { } total && total > 0)
                orders.AddPayment(Payment.CreateFromProof(order.Id, proof.Id, total, currentUser.UserId, now));
            audit.Record("PaymentProof", proof.Id.ToString(), "Approved", ProofStatus.PendingReview.ToString(), ProofStatus.Approved.ToString());
        }
        else
        {
            var reason = PaymentProof.CleanReason(request.Reason)
                         ?? throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.ReasonRequired, "Escribe el motivo del rechazo para que el cliente sepa qué corregir.", new { fields = new[] { "reason" } });
            if (reason.Length > PaymentProof.MaxReasonLength)
                throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, $"El motivo puede tener hasta {PaymentProof.MaxReasonLength} letras.", new { fields = new[] { "reason" } });
            proof.Reject(reason, currentUser.UserId, now);
            audit.Record("PaymentProof", proof.Id.ToString(), "Rejected", ProofStatus.PendingReview.ToString(), reason);
        }

        try
        {
            await proofs.SaveAsync(cancellationToken);
        }
        catch (ProofConflictException)
        {
            throw InvalidState("Este comprobante ya se verificó.");
        }

        return await management.GetAsync(order.Id, access, cancellationToken);
    }

    public async Task<ProofFileDto> GetFileAsync(Guid proofId, ProductAccess access, CancellationToken cancellationToken)
    {
        var proof = await proofs.FindForUpdateAsync(proofId, cancellationToken) ?? throw ProofNotFound();
        var order = await orders.FindOrderAsync(proof.OrderId, cancellationToken) ?? throw ProofNotFound();
        Require(access, order);
        var file = await files.FindAsync(proof.FileId, cancellationToken)
                   ?? throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.FileNotFound, "No encontramos el archivo de ese comprobante.");
        return new ProofFileDto(storage.CreateReadUrl(file.Key, TimeSpan.FromSeconds(storageOptions.UrlTtlSeconds)), file.FileName, file.ContentType, storageOptions.UrlTtlSeconds);
    }

    private async Task DeleteReplacedAsync(StoredFile oldFile, CancellationToken cancellationToken)
    {
        try
        {
            await storage.DeleteAsync(oldFile.Key, cancellationToken);
            files.Remove(oldFile);
            await files.SaveAsync(cancellationToken);
        }
        catch (StorageUnavailableException e)
        {
            // La fila ya está sin dueño: la limpieza de 011 la borra más tarde.
            logger.LogWarning(e, "No se pudo borrar el comprobante reemplazado {FileId}; la limpieza lo intentará.", oldFile.Id);
        }
    }

    private async Task TryDeleteObjectAsync(string key)
    {
        try { await storage.DeleteAsync(key, CancellationToken.None); }
        catch (StorageUnavailableException e) { logger.LogWarning(e, "No se pudo borrar un objeto sin fila."); }
    }

    private async Task NotifyAreaAsync(Order order, CancellationToken cancellationToken)
    {
        // El comprobante ya se guardó: si un correo no entra a la cola, se registra y no se deshace nada.
        try
        {
            var area = OrderAreas.AreaOf(order.Type);
            foreach (var user in (await users.ListAsync(cancellationToken)).Where(u => u.IsActive && AreaAccess.CanAccess(u.Role, area)))
                await emails.EnqueueAsync(EmailTemplate.ProofReceived, user.Email, EmailReferenceType.Order, order.Id, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Se guardó el comprobante de la orden {OrderId}, pero no se pudieron poner sus correos en la cola.", order.Id);
        }
    }

    private static void Require(ProductAccess access, Order order)
    {
        if (!access.Can(OrderAreas.AreaOf(order.Type)))
            throw new ApiException(HttpStatusCode.Forbidden, ErrorCodes.AccessDenied, "No tienes permiso para las órdenes de ese tipo.");
    }

    private static ApiException OrderNotFound() => new(HttpStatusCode.NotFound, ErrorCodes.OrderNotFound, "No encontramos esa orden. Revisa el enlace que te enviamos por correo.");

    private static ApiException ProofNotFound() => new(HttpStatusCode.NotFound, ErrorCodes.ProofNotFound, "No encontramos ese comprobante.");

    private static ApiException InvalidState(string message) => new(HttpStatusCode.Conflict, ErrorCodes.InvalidState, message);
}
