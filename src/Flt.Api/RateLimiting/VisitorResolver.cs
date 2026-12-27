using System.Net;
using Flt.Application.RateLimiting;

namespace Flt.Api.RateLimiting;

/// <summary>LIM-03: de quién es esta petición. Las redes del túnel salen de <c>RateLimits:TrustedProxies</c>.</summary>
public sealed class VisitorResolver(RateLimitOptions options)
{
    /// <summary>Cuántas redes de confianza hay configuradas (0: los límites por visitante son compartidos tras el túnel).</summary>
    public int TrustedCount => _trusted.Count;

    private readonly IReadOnlyList<IPNetwork> _trusted =
        VisitorAddress.SplitEntries(options.TrustedProxies).Select(VisitorAddress.ParseNetwork).OfType<IPNetwork>().ToList();

    public string Resolve(HttpContext context)
        => VisitorAddress.Resolve(context.Connection.RemoteIpAddress, context.Request.Headers[VisitorAddress.Header].ToString(), _trusted);
}
