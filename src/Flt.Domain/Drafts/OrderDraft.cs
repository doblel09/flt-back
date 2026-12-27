using System.Security.Cryptography;
using System.Text;

namespace Flt.Domain.Drafts;

/// <summary>Lo que el chatbot prepara: una reparación, una compra con instalación o una orden de electrónicos (028.5).</summary>
public enum DraftType { Repair, Installation, Electronics }

/// <summary>Open: el cliente todavía puede completarlo. Completed: ya nació su orden. Expired: pasaron las 24 horas. Revoked: lo anuló el administrador.</summary>
public enum DraftStatus { Open, Completed, Expired, Revoked }

/// <summary>
/// El borrador de una orden (BOR-01 a BOR-08): lo que el cliente quiere, sin datos personales ni precios. El enlace privado
/// lleva un código de 256 bits del que solo se guarda su huella. Un borrador no aparta horas ni existencia: nada de eso pasa hasta completarlo.
/// </summary>
public sealed class OrderDraft
{
    /// <summary>BOR-06: el enlace vence a las 24 horas.</summary>
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromHours(24);

    /// <summary>BOR-08: un borrador vencido se borra, con sus fotos, 5 días después de su caducidad.</summary>
    public static readonly TimeSpan DefaultPurgeAfter = TimeSpan.FromDays(5);

    /// <summary>BOR-08: borradores abiertos que puede tener una conversación.</summary>
    public const int DefaultMaxOpenPerConversation = 3;

    public const int MaxIdempotencyKeyLength = 100;
    public const int MaxPhotos = 3;
    public const string FileOwnerKind = "OrderDraft";

    // Para EF Core.
    private OrderDraft() { }

    public Guid Id { get; private set; }
    public DraftType Type { get; private set; }

    /// <summary>Lo que pidió el cliente (equipos y cantidades, síntomas…), en JSON. Nunca datos personales ni montos.</summary>
    public string ContentJson { get; private set; } = "";

    /// <summary>La huella SHA-256 (hexadecimal) del código del enlace. El código no se guarda.</summary>
    public string TokenHash { get; private set; } = "";

    /// <summary>BOR-03: el código único de la creación; se repite por clave del chatbot, no por conversación.</summary>
    public string IdempotencyKey { get; private set; } = "";

    public Guid ApiKeyId { get; private set; }
    public string ConversationId { get; private set; } = "";
    public DraftStatus Status { get; private set; }

    /// <summary>BOR-11: el día que el cliente prefirió en el chat. No es una hora ni aparta nada.</summary>
    public DateOnly? RequestedDate { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }

    /// <summary>La única relación con la orden creada. La orden guarda también el borrador del que salió.</summary>
    public Guid? OrderId { get; private set; }

    /// <summary>La huella con la que se guarda y se busca el código (SHA-256, hexadecimal en minúsculas).</summary>
    public static string ComputeHash(string code) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

    /// <summary>
    /// El código del enlace de un borrador: HMAC-SHA256 de su identificador con una clave del servidor, en base64url (256 bits).
    /// Quien no tenga la clave del servidor no lo calcula; así un reintento del chatbot recibe el mismo enlace sin guardar el código (BOR-03, BOR-06).
    /// </summary>
    public static string ComputeCode(byte[] serverKey, Guid id)
    {
        var mac = HMACSHA256.HashData(serverKey, id.ToByteArray());
        return Convert.ToBase64String(mac).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>La clave con la que se calculan los códigos: derivada de una clave secreta del servidor, separada de cualquier otro uso.</summary>
    public static byte[] DeriveCodeKey(string serverSecret) => SHA256.HashData(Encoding.UTF8.GetBytes("flt.order-draft.link.v1|" + serverSecret));

    /// <summary>
    /// BOR-01: lo que se guarda de la conversación en lugar de su identificador. n8n puede armar ese identificador con el teléfono del cliente: así la base,
    /// el panel y las fotos nunca lo tienen. Es un HMAC con una clave del servidor (un hash sin clave se adivina probando teléfonos): 22 caracteres, estable
    /// para contar los borradores abiertos y para saber de qué conversación es una foto.
    /// </summary>
    public static string ConversationRef(byte[] serverKey, string conversationId)
    {
        var mac = HMACSHA256.HashData(serverKey, Encoding.UTF8.GetBytes("conversation|" + conversationId));
        return Convert.ToBase64String(mac)[..22].Replace('+', '-').Replace('/', '_');
    }

    /// <summary>1 a 100 caracteres visibles y sin espacios, para que n8n arme su código de la conversación y el número de borrador.</summary>
    public static bool IsValidIdempotencyKey(string? key)
        => key is { Length: >= 1 and <= MaxIdempotencyKeyLength } && key.All(c => c is > ' ' and < (char)127);

    public static OrderDraft Create(
        Guid id, DraftType type, string contentJson, string code, string idempotencyKey, Guid apiKeyId, string conversationId,
        DateOnly? requestedDate, DateTime nowUtc, TimeSpan? lifetime = null)
    {
        if (!Enum.IsDefined(type)) throw new ArgumentOutOfRangeException(nameof(type));
        if (string.IsNullOrWhiteSpace(code)) throw new ArgumentException("Falta el código del enlace.", nameof(code));
        if (!IsValidIdempotencyKey(idempotencyKey)) throw new ArgumentException("El código de la creación no vale.", nameof(idempotencyKey));
        if (string.IsNullOrWhiteSpace(conversationId)) throw new ArgumentException("Falta la conversación.", nameof(conversationId));

        return new OrderDraft
        {
            Id = id, Type = type, ContentJson = contentJson, TokenHash = ComputeHash(code), IdempotencyKey = idempotencyKey, ApiKeyId = apiKeyId,
            ConversationId = conversationId, Status = DraftStatus.Open, RequestedDate = requestedDate, CreatedAtUtc = nowUtc,
            ExpiresAtUtc = nowUtc + (lifetime ?? DefaultLifetime),
        };
    }

    /// <summary>Su estado a esa hora: un borrador abierto que ya pasó su caducidad está vencido, aunque la tarea de fondo no lo haya marcado.</summary>
    public DraftStatus StatusAt(DateTime nowUtc) => Status == DraftStatus.Open && nowUtc >= ExpiresAtUtc ? DraftStatus.Expired : Status;

    /// <summary>Solo un borrador abierto y dentro de sus 24 horas se abre y se completa (BOR-06).</summary>
    public bool IsUsableAt(DateTime nowUtc) => StatusAt(nowUtc) == DraftStatus.Open;

    /// <summary>BOR-05: nace su orden. Solo un borrador abierto se completa.</summary>
    public void Complete(Guid orderId, DateTime nowUtc)
    {
        if (Status != DraftStatus.Open) throw new InvalidOperationException("Solo se completa un borrador abierto.");
        Status = DraftStatus.Completed;
        OrderId = orderId;
        CompletedAtUtc = nowUtc;
    }

    /// <summary>BOR-12: el administrador lo anula. Anular uno ya anulado, vencido o completado no cambia nada (devuelve false).</summary>
    public bool Revoke(DateTime nowUtc)
    {
        if (!IsUsableAt(nowUtc)) return false;
        Status = DraftStatus.Revoked;
        return true;
    }

    /// <summary>La tarea de fondo marca los vencidos. Devuelve si cambió algo.</summary>
    public bool MarkExpired(DateTime nowUtc)
    {
        if (Status != DraftStatus.Open || nowUtc < ExpiresAtUtc) return false;
        Status = DraftStatus.Expired;
        return true;
    }

    /// <summary>BOR-08: pasó el plazo desde su caducidad y se borra con sus fotos.</summary>
    public bool IsPurgeableAt(DateTime nowUtc, TimeSpan? purgeAfter = null) => nowUtc >= ExpiresAtUtc + (purgeAfter ?? DefaultPurgeAfter);
}

/// <summary>BOR-01: el borrador no lleva datos personales. Estos nombres de campo se rechazan con su nombre señalado.</summary>
public static class DraftPersonalFields
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "name", "firstName", "lastName", "fullName", "customerName", "phone", "phoneNumber", "mobile", "cellphone", "whatsapp", "whatsApp",
        "email", "mail", "address", "city", "reference", "latitude", "longitude", "location", "document", "cedula", "customer",
    };

    public static bool IsPersonal(string field) => Names.Contains(field);

    /// <summary>
    /// Un correo o un teléfono (10 cifras o más seguidas, aunque lleven espacios, guiones, puntos o paréntesis) escritos dentro de un texto libre.
    /// El borrador no los guarda: el cliente los escribe en el enlace.
    /// </summary>
    public static bool LooksLikePersonalData(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (text.Contains('@') && System.Text.RegularExpressions.Regex.IsMatch(text, @"[^@\s]+@[^@\s]+\.[^@\s]{2,}")) return true;

        var run = 0;
        foreach (var c in text)
        {
            if (char.IsDigit(c)) run++;
            else if (c is ' ' or '-' or '.' or '(' or ')' or '+') continue;
            else run = 0;
            if (run >= 10) return true;
        }

        return false;
    }
}
