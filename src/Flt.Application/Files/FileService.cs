using Flt.Application.Common;
using Flt.Domain;
using Flt.Domain.Files;
using System.Net;

namespace Flt.Application.Files;

public sealed class FileService(IFileStore store, IFileStorage storage, IImageSanitizer sanitizer, IClock clock, StorageOptions options) : IFileService
{
    private const int HeadBytes = 16;

    public async Task<UploadedFileDto> UploadAsync(FilePurpose purpose, Stream content, string? fileName, CancellationToken cancellationToken, ChatbotUploadOrigin? origin = null, string? visitor = null)
    {
        if (origin is null)
        {
            // 028.9 (END-08): como mucho 12 fotos sin reclamar por visitante anónimo. Se cuenta antes de leer el archivo.
            if (visitor is not null
                && await store.CountUnclaimedVisitorPhotosAsync(visitor, clock.UtcNow.UtcDateTime - FileRules.OrphanLifetime, cancellationToken) >= FileRules.MaxUnclaimedVisitorPhotos)
                throw new ApiException(HttpStatusCode.TooManyRequests, ErrorCodes.UnclaimedPhotosLimitReached,
                    $"Ya tienes {FileRules.MaxUnclaimedVisitorPhotos} fotos sin usar. Termina tu solicitud o intenta más tarde.");

            return await UploadCoreAsync(purpose, content, fileName, null, visitor, cancellationToken);
        }

        // 028.5 (BOR-08): como mucho 3 fotos sin reclamar por clave y conversación; el turno cubre desde contar hasta guardar.
        await using var scope = await store.BeginChatbotUploadAsync(origin.ApiKeyId, origin.ConversationId, cancellationToken);
        var unclaimed = await store.CountUnclaimedChatbotPhotosAsync(origin.ApiKeyId, origin.ConversationId, clock.UtcNow.UtcDateTime - FileRules.OrphanLifetime, cancellationToken);
        if (unclaimed >= FileRules.MaxUnclaimedChatbotPhotos)
            throw new ApiException(HttpStatusCode.TooManyRequests, ErrorCodes.UnclaimedPhotosLimitReached,
                $"Ya hay {FileRules.MaxUnclaimedChatbotPhotos} fotos sin usar en esta conversación. Crea el borrador con ellas o espera a que venzan.");

        var uploaded = await UploadCoreAsync(purpose, content, fileName, origin, null, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return uploaded;
    }

    private async Task<UploadedFileDto> UploadCoreAsync(FilePurpose purpose, Stream content, string? fileName, ChatbotUploadOrigin? origin, string? visitor, CancellationToken cancellationToken)
    {
        var isProof = purpose == FilePurpose.PaymentProof;
        var original = await ReadLimitedAsync(content, isProof, cancellationToken);

        var head = original.AsSpan(0, Math.Min(HeadBytes, original.Length));
        StoredFile file;
        byte[] stored;
        // 026: solo el comprobante admite PDF, y se reconoce por su contenido; no se abre ni se vuelve a crear.
        if (isProof && PdfSniffer.IsPdf(head, original.AsSpan(Math.Max(0, original.Length - PdfSniffer.TailBytes))))
        {
            if (PdfSniffer.HasActiveContent(original))
                throw Invalid("Ese PDF trae contenido activo (scripts o acciones) y no se acepta. Descarga el comprobante de nuevo desde tu banco o sube una captura.");
            stored = original;
            file = StoredFile.CreatePdf(purpose, fileName ?? "", stored.Length, clock.UtcNow.UtcDateTime);
        }
        else
        {
            if (ImageFormatSniffer.IsHeic(head))
                throw Invalid("Las fotos HEIC todavía no se aceptan. Conviértela a JPG o PNG e inténtalo de nuevo.");
            var format = ImageFormatSniffer.Detect(head)
                         ?? throw Invalid(isProof ? "Ese archivo no es un comprobante válido. Usa una imagen JPG, PNG o WebP, o un PDF." : "Ese archivo no es una foto. Usa una imagen JPG, PNG o WebP.");

            SanitizedImage clean;
            try
            {
                clean = sanitizer.Sanitize(original, format);
            }
            catch (InvalidImageException e)
            {
                throw Invalid(e.Problem == ImageProblem.TooManyPixels
                    ? "La foto es demasiado grande en píxeles (más de 50 megapíxeles). Usa una más pequeña."
                    : "No se pudo abrir la foto. Prueba con otra.");
            }

            stored = clean.Content;
            file = StoredFile.Create(purpose, fileName ?? "", clean.Format, stored.Length, clock.UtcNow.UtcDateTime);
        }

        try
        {
            using var stream = new MemoryStream(stored);
            await storage.PutAsync(file.Key, stream, file.ContentType, cancellationToken);
        }
        catch (StorageUnavailableException)
        {
            throw new ApiException(HttpStatusCode.ServiceUnavailable, ErrorCodes.StorageUnavailable,
                isProof
                    ? "No pudimos guardar el comprobante en este momento. Inténtalo de nuevo."
                    : "No pudimos guardar la foto en este momento. Inténtalo de nuevo; lo demás que escribiste no se pierde.");
        }

        if (origin is not null) file.MarkUploadedByChatbot(origin.ApiKeyId, origin.ConversationId);
        if (visitor is not null) file.MarkUploadedByVisitor(visitor);

        // Primero el objeto, después la fila: si la fila falla queda un objeto sin dueño que nadie pide y la próxima limpieza ignora.
        store.Add(file);
        try
        {
            await store.SaveAsync(cancellationToken);
        }
        catch
        {
            try { await storage.DeleteAsync(file.Key, CancellationToken.None); } catch (StorageUnavailableException) { /* ya falló la base; se informa ese error */ }
            throw;
        }

        return new UploadedFileDto(file.Id, file.FileName, file.ContentType, file.Size, file.Purpose.ToString());
    }

    public async Task<string> GetReadUrlAsync(Guid id, FileViewer viewer, CancellationToken cancellationToken)
    {
        var file = await store.FindAsync(id, cancellationToken)
                   ?? throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.FileNotFound, "No encontramos ese archivo.");
        // ARC-03: lo privado solo lo ve el panel. 026: el comprobante solo se abre por su propia ruta del panel, que revisa el área de la orden.
        if (file.IsPrivate && !viewer.IsPanelUser || file.Purpose == FilePurpose.PaymentProof)
            throw new ApiException(HttpStatusCode.Forbidden, ErrorCodes.AccessDenied, "No tienes permiso para ver este archivo.");
        return storage.CreateReadUrl(file.Key, TimeSpan.FromSeconds(options.UrlTtlSeconds));
    }

    public async Task<int> DeleteOrphansAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var orphans = await store.ListOrphansAsync(now - FileRules.OrphanLifetime, cancellationToken);
        var deleted = 0;
        foreach (var file in orphans)
        {
            try
            {
                await storage.DeleteAsync(file.Key, cancellationToken);
            }
            catch (StorageUnavailableException)
            {
                continue; // la fila se queda: la próxima vuelta lo intenta otra vez
            }

            store.Remove(file);
            deleted++;
        }

        if (deleted > 0) await store.SaveAsync(cancellationToken);
        return deleted;
    }

    /// <summary>Lee hasta el límite más uno: pasa de 10 MB se corta sin leer el resto (IMG-03).</summary>
    private static async Task<byte[]> ReadLimitedAsync(Stream content, bool isProof, CancellationToken cancellationToken)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await content.ReadAsync(buffer, cancellationToken);
            if (read == 0) break;
            await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            if (memory.Length > FileRules.MaxImageBytes)
                throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.FileTooLarge, isProof ? "El comprobante pesa más de 10 MB. Elige uno más liviano." : "La foto pesa más de 10 MB. Elige una más liviana.");
        }

        return memory.ToArray();
    }

    private static ApiException Invalid(string message) => new(HttpStatusCode.BadRequest, ErrorCodes.InvalidFile, message);
}
