using Flt.Application.Common;
using Flt.Domain;
using Flt.Domain.Files;
using System.Net;

namespace Flt.Application.Files;

public sealed class FileService(IFileStore store, IFileStorage storage, IImageSanitizer sanitizer, IClock clock, StorageOptions options) : IFileService
{
    private const int HeadBytes = 16;

    public async Task<UploadedFileDto> UploadAsync(FilePurpose purpose, Stream content, string? fileName, CancellationToken cancellationToken)
    {
        var original = await ReadLimitedAsync(content, cancellationToken);

        var head = original.AsSpan(0, Math.Min(HeadBytes, original.Length));
        if (ImageFormatSniffer.IsHeic(head))
            throw Invalid("Las fotos HEIC todavía no se aceptan. Conviértela a JPG o PNG e inténtalo de nuevo.");
        var format = ImageFormatSniffer.Detect(head)
                     ?? throw Invalid("Ese archivo no es una foto. Usa una imagen JPG, PNG o WebP.");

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

        var file = StoredFile.Create(purpose, fileName ?? "", clean.Format, clean.Content.Length, clock.UtcNow.UtcDateTime);
        try
        {
            using var stream = new MemoryStream(clean.Content);
            await storage.PutAsync(file.Key, stream, file.ContentType, cancellationToken);
        }
        catch (StorageUnavailableException)
        {
            throw new ApiException(HttpStatusCode.ServiceUnavailable, ErrorCodes.StorageUnavailable,
                "No pudimos guardar la foto en este momento. Inténtalo de nuevo; lo demás que escribiste no se pierde.");
        }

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
        // ARC-03: lo privado solo lo ve el panel. El enlace de la orden llega con el requerimiento 013.
        if (file.IsPrivate && !viewer.IsPanelUser)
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
    private static async Task<byte[]> ReadLimitedAsync(Stream content, CancellationToken cancellationToken)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await content.ReadAsync(buffer, cancellationToken);
            if (read == 0) break;
            await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            if (memory.Length > FileRules.MaxImageBytes)
                throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.FileTooLarge, "La foto pesa más de 10 MB. Elige una más liviana.");
        }

        return memory.ToArray();
    }

    private static ApiException Invalid(string message) => new(HttpStatusCode.BadRequest, ErrorCodes.InvalidFile, message);
}
