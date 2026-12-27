using System.Net;

namespace Flt.Application.RateLimiting;

/// <summary>LIM-03: la dirección del visitante. La declarada solo vale si la conexión viene del túnel.</summary>
public static class VisitorAddress
{
    public const string Header = "CF-Connecting-IP";
    public const string Unknown = "desconocida";

    public static string Resolve(IPAddress? remote, string? declared, IReadOnlyList<IPNetwork> trusted)
    {
        if (remote is null)
            return Unknown;

        remote = Normalize(remote);
        if (trusted.Any(n => n.Contains(remote)) && IPAddress.TryParse(declared?.Trim(), out var claimed))
            return Normalize(claimed).ToString();

        return remote.ToString();
    }

    /// <summary>
    /// Las redes de confianza tal como llegan de la configuración. Cada valor puede traer varias separadas por coma (así las pasa el compose desde
    /// <c>RATE_LIMIT_TRUSTED_PROXIES</c>); los espacios y los valores vacíos se ignoran.
    /// </summary>
    public static IReadOnlyList<string> SplitEntries(IEnumerable<string>? raw)
        => (raw ?? []).SelectMany(v => (v ?? "").Split(',')).Select(v => v.Trim()).Where(v => v.Length > 0).ToList();

    /// <summary>«10.0.0.0/8» o una dirección sola («10.0.0.1»). Null si no es ninguna de las dos.</summary>
    public static IPNetwork? ParseNetwork(string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;

        if (text.Contains('/'))
            return IPNetwork.TryParse(text, out var network) ? network : null;

        return IPAddress.TryParse(text, out var address)
            ? new IPNetwork(address, address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128)
            : null;
    }

    // Una dirección IPv4 que llega envuelta en IPv6 (::ffff:10.1.2.3) es la misma IPv4.
    private static IPAddress Normalize(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
