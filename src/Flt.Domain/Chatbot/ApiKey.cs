using System.Security.Cryptography;
using System.Text;

namespace Flt.Domain.Chatbot;

public enum ApiKeyScope { Chatbot }

public enum ApiKeyNameProblem { None, Empty, TooLong }

/// <summary>
/// La clave del chatbot (BOT-02, BOT-10). Solo se guarda su huella SHA-256 y las primeras letras para reconocerla:
/// la clave completa se ve una sola vez, al crearla. Anularla es definitivo.
/// </summary>
public sealed class ApiKey
{
    public const int MaxNameLength = 50;
    public const int PrefixLength = 12;
    public const int MaxActive = 2;
    public const string SecretPrefix = "flt_bot_";

    /// <summary>El último uso se guarda como máximo una vez por este tiempo.</summary>
    public static readonly TimeSpan UseRecordInterval = TimeSpan.FromMinutes(1);

    // Para EF Core.
    private ApiKey() { }

    public Guid Id { get; private set; }
    public string Name { get; private set; } = "";
    public string Prefix { get; private set; } = "";
    public string KeyHash { get; private set; } = "";
    public ApiKeyScope Scope { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public DateTimeOffset? RevokedAtUtc { get; private set; }
    public Guid? RevokedByUserId { get; private set; }
    public DateTimeOffset? LastUsedAtUtc { get; private set; }

    /// <summary>Sin espacios al inicio ni al final y con un solo espacio entre palabras.</summary>
    public static string CleanName(string? name)
        => string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static ApiKeyNameProblem CheckName(string? name)
    {
        var clean = CleanName(name);
        if (clean.Length == 0) return ApiKeyNameProblem.Empty;
        return clean.Length > MaxNameLength ? ApiKeyNameProblem.TooLong : ApiKeyNameProblem.None;
    }

    /// <summary>Una clave nueva: «flt_bot_» y 256 bits aleatorios, en base64url (sin símbolos que estorben en una cabecera).</summary>
    public static string GenerateSecret()
        => SecretPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>La huella (SHA-256, hexadecimal en minúsculas) con la que se guarda y se busca la clave.</summary>
    public static string ComputeHash(string secret)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    public static ApiKey Create(string name, string secret, Guid createdByUserId, DateTimeOffset now)
    {
        if (CheckName(name) != ApiKeyNameProblem.None)
            throw new ArgumentException("El nombre de la clave no vale.", nameof(name));
        if (!secret.StartsWith(SecretPrefix, StringComparison.Ordinal) || secret.Length < PrefixLength)
            throw new ArgumentException("La clave no tiene el formato esperado.", nameof(secret));

        return new ApiKey
        {
            Id = Guid.NewGuid(),
            Name = CleanName(name),
            Prefix = secret[..PrefixLength],
            KeyHash = ComputeHash(secret),
            Scope = ApiKeyScope.Chatbot,
            IsActive = true,
            CreatedAtUtc = now,
            CreatedByUserId = createdByUserId,
        };
    }

    /// <summary>Solo una clave activa y con esa huella vale. La comparación tarda lo mismo acierte o no.</summary>
    public bool Matches(string hash)
        => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(KeyHash), Encoding.ASCII.GetBytes(hash ?? "")) && IsActive;

    /// <summary>Anula la clave. Repetirlo no cambia nada. Devuelve si cambió algo.</summary>
    public bool Revoke(Guid userId, DateTimeOffset now)
    {
        if (!IsActive) return false;
        IsActive = false;
        RevokedAtUtc = now;
        RevokedByUserId = userId;
        return true;
    }

    public bool ShouldRecordUse(DateTimeOffset now) => LastUsedAtUtc is null || now - LastUsedAtUtc.Value >= UseRecordInterval;

    public void RecordUse(DateTimeOffset now) => LastUsedAtUtc = now;
}
