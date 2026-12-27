namespace Flt.Domain.Files;

/// <summary>PaymentProof (026): el comprobante de transferencia del cliente. Privado; acepta imagen o PDF.</summary>
public enum FilePurpose { CustomerPhoto, ProductPhoto, PaymentProof }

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

    /// <summary>028.5: las fotos que el chatbot puede tener sin reclamar por conversación; igual que el máximo de fotos de una orden.</summary>
    public const int MaxUnclaimedChatbotPhotos = 3;

    /// <summary>028.9 (END-08): las fotos sin reclamar que un visitante anónimo puede tener a la vez.</summary>
    public const int MaxUnclaimedVisitorPhotos = 12;

    /// <summary>026: un comprobante pesa hasta 10 MB, igual que una foto.</summary>
    public const long MaxProofBytes = MaxImageBytes;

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

/// <summary>026: reconoce un PDF por su contenido: empieza con «%PDF-» y termina con «%%EOF» (se admiten espacios y saltos de línea al final). No lo abre ni lo interpreta.</summary>
public static class PdfSniffer
{
    /// <summary>Cuántos bytes del final se revisan para buscar «%%EOF».</summary>
    public const int TailBytes = 1024;

    public static bool IsPdf(ReadOnlySpan<byte> head, ReadOnlySpan<byte> tail)
    {
        if (head.Length < 8 || !head[..5].SequenceEqual("%PDF-"u8)) return false;
        var end = tail.Length;
        while (end > 0 && tail[end - 1] is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t' or 0) end--;
        return end >= 5 && tail[(end - 5)..end].SequenceEqual("%%EOF"u8);
    }

    private static readonly string[] ActiveNames =
        ["JavaScript", "JS", "OpenAction", "AA", "Launch", "EmbeddedFile", "EmbeddedFiles", "RichMedia", "SubmitForm", "ImportData", "GoToR", "GoToE", "XFA", "Movie", "Sound"];

    /// <summary>
    /// Un comprobante es un recibo, no un programa: se rechaza un PDF con acciones o código activo (JavaScript, abrir al cargar, lanzar archivos, adjuntos).
    /// Busca esos nombres en el texto del archivo, también escritos con «#xx». Un PDF con sus objetos comprimidos no se alcanza a revisar sin abrirlo.
    /// </summary>
    public static bool HasActiveContent(ReadOnlySpan<byte> content)
    {
        Span<byte> name = stackalloc byte[32];
        for (var i = 0; i < content.Length; i++)
        {
            if (content[i] != (byte)'/') continue;
            var length = 0;
            var j = i + 1;
            while (j < content.Length && length < name.Length && !IsDelimiter(content[j]))
            {
                if (content[j] == (byte)'#' && j + 2 < content.Length && HexValue(content[j + 1]) >= 0 && HexValue(content[j + 2]) >= 0)
                {
                    name[length++] = (byte)(HexValue(content[j + 1]) * 16 + HexValue(content[j + 2]));
                    j += 3;
                }
                else
                {
                    name[length++] = content[j++];
                }
            }

            var text = System.Text.Encoding.Latin1.GetString(name[..length]);
            if (Array.IndexOf(ActiveNames, text) >= 0) return true;
        }

        return false;
    }

    private static bool IsDelimiter(byte b) => b is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t' or 0 or (byte)'\f'
        or (byte)'/' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'(' or (byte)')' or (byte)'{' or (byte)'}' or (byte)'%';

    private static int HexValue(byte b) => b switch
    {
        >= (byte)'0' and <= (byte)'9' => b - '0',
        >= (byte)'a' and <= (byte)'f' => b - 'a' + 10,
        >= (byte)'A' and <= (byte)'F' => b - 'A' + 10,
        _ => -1,
    };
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

    /// <summary>028.5: la clave del chatbot y la conversación que subieron la foto. Vacíos en lo que sube la web o el panel.</summary>
    public Guid? UploadedByApiKeyId { get; private set; }
    public string? UploadConversationId { get; private set; }

    /// <summary>028.9 (END-08): la dirección del visitante que subió la foto sin sesión, solo para contar las que no ha usado. Se borra al asociarla a una orden.</summary>
    public string? UploadedByVisitor { get; private set; }

    public bool IsLinked => OwnerId.HasValue;

    /// <summary>028.5: la foto la subió esa clave del chatbot en esa conversación. Solo así entra a un borrador suyo.</summary>
    public bool IsUploadedBy(Guid apiKeyId, string conversationId)
        => UploadedByApiKeyId == apiKeyId && UploadConversationId == conversationId;

    public void MarkUploadedByChatbot(Guid apiKeyId, string conversationId)
    {
        UploadedByApiKeyId = apiKeyId;
        UploadConversationId = conversationId;
    }

    public void MarkUploadedByVisitor(string visitor) => UploadedByVisitor = visitor;

    public bool IsPrivate => Purpose != FilePurpose.ProductPhoto;

    public static StoredFile Create(FilePurpose purpose, string fileName, ImageFormat format, long size, DateTime nowUtc)
    {
        return Build(purpose, fileName, FileRules.Extension(format), FileRules.ContentType(format), size, nowUtc);
    }

    /// <summary>026: un comprobante en PDF. Solo el comprobante lo admite.</summary>
    public static StoredFile CreatePdf(FilePurpose purpose, string fileName, long size, DateTime nowUtc)
    {
        if (purpose != FilePurpose.PaymentProof) throw new ArgumentException("Solo un comprobante puede ser un PDF.", nameof(purpose));
        return Build(purpose, fileName, "pdf", "application/pdf", size, nowUtc);
    }

    private static StoredFile Build(FilePurpose purpose, string fileName, string extension, string contentType, long size, DateTime nowUtc)
    {
        var id = Guid.NewGuid();
        var folder = purpose switch { FilePurpose.CustomerPhoto => "customer-photos", FilePurpose.PaymentProof => "payment-proofs", _ => "product-photos" };
        return new StoredFile
        {
            Id = id, Key = $"{folder}/{id:N}.{extension}", Purpose = purpose, FileName = FileRules.CleanName(fileName),
            ContentType = contentType, Size = size, CreatedAtUtc = nowUtc,
        };
    }

    public void LinkTo(string ownerKind, Guid ownerId, int position = 0)
    {
        OwnerKind = ownerKind;
        OwnerId = ownerId;
        Position = position;
        UploadedByVisitor = null; // ya no hace falta contarla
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
