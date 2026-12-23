using System.Security.Cryptography;
using System.Text;

namespace Flt.Domain;

/// <summary>Códigos de un solo uso por tiempo (RFC 6238, SHA-1, 6 dígitos, intervalos de 30 segundos).</summary>
public static class Totp
{
    public const int StepSeconds = 30;
    public const int Digits = 6;

    public static long StepFor(DateTimeOffset time) => time.ToUnixTimeSeconds() / StepSeconds;

    /// <summary>La clave de la app autenticadora (Base32) como bytes.</summary>
    public static byte[] DecodeKey(string base32Key) => Base32.Decode(base32Key);

    public static string ComputeCode(string base32Key, long step) => ComputeCode(Base32.Decode(base32Key), step);

    public static string ComputeCode(byte[] key, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> hash = stackalloc byte[20];
        HMACSHA1.HashData(key, counter, hash);

        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6");
    }

    /// <summary>
    /// Busca el intervalo al que pertenece <paramref name="code"/>, entre <paramref name="windowSteps"/> antes y
    /// después del actual. Solo vale un intervalo posterior a <paramref name="lastUsedStep"/>: un código no se
    /// usa dos veces. Devuelve null si ninguno coincide.
    /// </summary>
    public static long? FindMatchingStep(byte[] key, string code, DateTimeOffset now, int windowSteps, long? lastUsedStep)
    {
        var candidate = Encoding.ASCII.GetBytes(code.Trim());
        var current = StepFor(now);
        long? found = null;

        // Se recorren todos los intervalos, sin cortar en el primero, para no filtrar cuál coincidió por el tiempo.
        for (var step = current - windowSteps; step <= current + windowSteps; step++)
        {
            var expected = Encoding.ASCII.GetBytes(ComputeCode(key, step));
            var matches = CryptographicOperations.FixedTimeEquals(expected, candidate);
            if (matches && (lastUsedStep is null || step > lastUsedStep) && (found is null || step > found))
                found = step;
        }
        return found;
    }
}
