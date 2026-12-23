namespace Flt.Domain.Files;

public enum FilePurpose { CustomerPhoto, ProductPhoto }

public enum ImageFormat { Jpeg, Png, WebP }

/// <summary>Las reglas de las imágenes (ARC-04, IMG-02 a IMG-05), sin almacenamiento ni librerías de imágenes.</summary>
public static class FileRules
{
    /// <summary>Una foto pesa hasta 10 MB.</summary>
    public const long MaxImageBytes = 10L * 1024 * 1024;

    /// <summary>El servidor corta todo envío de más de 12 MB sin leerlo completo (IMG-03): muy por debajo de los 100 MB de Cloudflare.</summary>
    public const long MaxRequestBytes = 12L * 1024 * 1024;

    public const long MaxPixels = 50_000_000;

    /// <summary>Una foto que no se asocia a nada se borra a las 24 horas (IMG-05).</summary>
    public static readonly TimeSpan OrphanLifetime = TimeSpan.FromHours(24);

    public const int MaxFileNameLength = 100;

    public static string Extension(ImageFormat format) => format switch { ImageFormat.Jpeg => "jpg", ImageFormat.Png => "png", _ => "webp" };

    public static string ContentType(ImageFormat format) => format switch { ImageFormat.Jpeg => "image/jpeg", ImageFormat.Png => "image/png", _ => "image/webp" };

    /// <summary>Solo el nombre, sin carpetas, recortado: es lo que el cliente dice, nunca se usa para guardar.</summary>
    public static string CleanName(string? name)
    {
        var last = (name ?? "").Replace('\\', '/').Split('/').Last().Trim();
        var clean = new string(last.Where(c => !char.IsControl(c)).ToArray());
        return clean.Length > MaxFileNameLength ? clean[..MaxFileNameLength] : clean;
    }
}

/// <summary>Reconoce el formato por los primeros bytes (IMG-02): ni la extensión ni el tipo que declara el navegador cuentan.</summary>
public static class ImageFormatSniffer
{
    /// <summary>Devuelve el formato, o null si no es JPG, PNG ni WebP.</summary>
    public static ImageFormat? Detect(ReadOnlySpan<byte> head)
    {
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF) return ImageFormat.Jpeg;
        if (head.Length >= 8 && head[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ImageFormat.Png;
        if (head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8)) return ImageFormat.WebP;
        return null;
    }

    /// <summary>HEIC y HEIF empiezan con una caja «ftyp» y una marca conocida. Se reconoce para explicar por qué no se acepta.</summary>
    public static bool IsHeic(ReadOnlySpan<byte> head)
    {
        if (head.Length < 12 || !head[4..8].SequenceEqual("ftyp"u8)) return false;
        var brand = head[8..12];
        return brand.SequenceEqual("heic"u8) || brand.SequenceEqual("heix"u8) || brand.SequenceEqual("hevc"u8) || brand.SequenceEqual("heim"u8)
               || brand.SequenceEqual("heis"u8) || brand.SequenceEqual("mif1"u8) || brand.SequenceEqual("msf1"u8);
    }
}

/// <summary>Un archivo guardado en el almacenamiento de objetos; la base solo guarda su llave y sus datos (ARC-01).</summary>
public sealed class StoredFile
{
    // Para EF Core.
    private StoredFile() { }

    public Guid Id { get; private set; }

    /// <summary>La llave del objeto en el almacenamiento: nunca viene del cliente.</summary>
    public string Key { get; private set; } = "";

    public FilePurpose Purpose { get; private set; }
    public string FileName { get; private set; } = "";
    public string ContentType { get; private set; } = "";
    public long Size { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>A qué pertenece (una orden, un producto…). Vacío mientras nada la reclame: pasadas 24 horas se borra.</summary>
    public string? OwnerKind { get; private set; }
    public Guid? OwnerId { get; private set; }

    /// <summary>El orden entre las fotos de un mismo dueño (la de un producto: 0 es la principal).</summary>
    public int Position { get; private set; }

    public bool IsLinked => OwnerId.HasValue;

    public bool IsPrivate => Purpose == FilePurpose.CustomerPhoto;

    public static StoredFile Create(FilePurpose purpose, string fileName, ImageFormat format, long size, DateTime nowUtc)
    {
        var id = Guid.NewGuid();
        var folder = purpose == FilePurpose.CustomerPhoto ? "customer-photos" : "product-photos";
        return new StoredFile
        {
            Id = id, Key = $"{folder}/{id:N}.{FileRules.Extension(format)}", Purpose = purpose, FileName = FileRules.CleanName(fileName),
            ContentType = FileRules.ContentType(format), Size = size, CreatedAtUtc = nowUtc,
        };
    }

    public void LinkTo(string ownerKind, Guid ownerId, int position = 0)
    {
        OwnerKind = ownerKind;
        OwnerId = ownerId;
        Position = position;
    }

    /// <summary>Suelta el archivo: queda sin dueño y la limpieza lo borra (IMG-05).</summary>
    public void Unlink()
    {
        OwnerKind = null;
        OwnerId = null;
        Position = 0;
    }

    /// <summary>Sin dueño y con más de 24 horas (IMG-05).</summary>
    public bool IsOrphanedAt(DateTime nowUtc) => !IsLinked && nowUtc - CreatedAtUtc >= FileRules.OrphanLifetime;
}
