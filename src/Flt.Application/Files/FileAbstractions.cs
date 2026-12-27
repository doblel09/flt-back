using Flt.Domain.Files;

namespace Flt.Application.Files;

/// <summary>El almacenamiento de objetos no respondió o rechazó la operación (ARC-05).</summary>
public sealed class StorageUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>El almacenamiento de objetos (Garage hoy, otro mañana). Nada fuera de esta interfaz lo conoce.</summary>
public interface IFileStorage
{
    /// <exception cref="StorageUnavailableException">No se pudo guardar.</exception>
    Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken);

    /// <exception cref="StorageUnavailableException">No se pudo borrar.</exception>
    Task DeleteAsync(string key, CancellationToken cancellationToken);

    /// <summary>Una URL de solo lectura para ese único objeto que deja de funcionar al vencer (ARC-02).</summary>
    string CreateReadUrl(string key, TimeSpan lifetime);
}

public sealed record SanitizedImage(byte[] Content, ImageFormat Format);

public enum ImageProblem { Unreadable, TooManyPixels }

/// <summary>La imagen no se pudo abrir o es demasiado grande en píxeles.</summary>
public sealed class InvalidImageException(ImageProblem problem) : Exception(problem.ToString())
{
    public ImageProblem Problem { get; } = problem;
}

/// <summary>Abre la imagen, la vuelve a crear y le quita los datos ocultos, como el GPS (IMG-04).</summary>
public interface IImageSanitizer
{
    /// <exception cref="InvalidImageException">No se puede abrir, o pasa de 50 megapíxeles.</exception>
    SanitizedImage Sanitize(byte[] original, ImageFormat format);
}

public interface IFileStore
{
    void Add(StoredFile file);

    Task<StoredFile?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Los archivos sin dueño creados antes del límite.</summary>
    Task<IReadOnlyList<StoredFile>> ListOrphansAsync(DateTime createdBeforeUtc, CancellationToken cancellationToken);

    Task<IReadOnlyList<StoredFile>> ListByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<StoredFile>> ListByOwnerAsync(string ownerKind, Guid ownerId, CancellationToken cancellationToken);

    void Remove(StoredFile file);

    Task SaveAsync(CancellationToken cancellationToken);

    /// <summary>028.5: un turno por clave y conversación hasta confirmar, para contar las fotos sin reclamar de una en una.</summary>
    Task<Flt.Application.Agenda.IExclusiveScope> BeginChatbotUploadAsync(Guid apiKeyId, string conversationId, CancellationToken cancellationToken);

    /// <summary>028.5: las fotos del chatbot de esa conversación sin dueño y creadas después del límite.</summary>
    Task<int> CountUnclaimedChatbotPhotosAsync(Guid apiKeyId, string conversationId, DateTime createdAfterUtc, CancellationToken cancellationToken);

    /// <summary>028.9: las fotos que subió ese visitante anónimo, sin dueño y creadas después del límite.</summary>
    Task<int> CountUnclaimedVisitorPhotosAsync(string visitor, DateTime createdAfterUtc, CancellationToken cancellationToken);
}

/// <summary>Quién pide un archivo: lo único que importa es si es del panel (alguna área).</summary>
public sealed record FileViewer(bool IsPanelUser);

public interface IFileService
{
    /// <remarks><paramref name="visitor"/> (028.9): la dirección de quien sube sin sesión; con ella se limitan las fotos sin reclamar. Panel y chatbot no la usan.</remarks>
    Task<UploadedFileDto> UploadAsync(FilePurpose purpose, Stream content, string? fileName, CancellationToken cancellationToken, ChatbotUploadOrigin? origin = null, string? visitor = null);

    /// <summary>La URL temporal del archivo, si el que pide puede verlo (ARC-02, ARC-03).</summary>
    Task<string> GetReadUrlAsync(Guid id, FileViewer viewer, CancellationToken cancellationToken);

    /// <summary>Borra los archivos sin dueño de más de 24 horas (IMG-05). Devuelve cuántos.</summary>
    Task<int> DeleteOrphansAsync(CancellationToken cancellationToken);
}
